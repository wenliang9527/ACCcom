using ACCcom.Core.Services;
using ACCcom.McpServer.Tests.TestHelpers;
using ACCcom.McpServer.Tools;
using Xunit;

namespace ACCcom.McpServer.Tests;

/// <summary>
/// Multi-port MCP support: a tool called with a non-empty tag routes to its own
/// independent serial service and per-tag buffer; the default single-port
/// session (no tag) behaves exactly as before. Tests that fire the static
/// GuiRequested event live in the GuiTriggerContract collection so they cannot
/// cross-pollute the R114 contract assertions.
/// </summary>
[Collection("GuiTriggerContract")]
public class MultiPortToolsTests
{
    [Fact]
    public async Task OpenPort_WithTag_AndListOpenPorts_ReportIt()
    {
        var (ctx, sp) = ToolContextFactory.Create();
        using (sp)
        {
            var tools = new SerialTools(ctx);
            var result = await tools.OpenPort("COM10", 115200, 8, 1, 0, tag: "a");
            Assert.True(ToolContextFactory.ExtractSuccess(result));

            var list = await tools.ListOpenPorts();
            Assert.Contains("\"tag\":\"a\"", list);
            Assert.Contains("\"port\":\"COM10\"", list);
        }
    }

    [Fact]
    public async Task OpenPort_DefaultAndTagged_Coexist()
    {
        var (ctx, sp) = ToolContextFactory.Create();
        using (sp)
        {
            var tools = new SerialTools(ctx);
            Assert.True(ToolContextFactory.ExtractSuccess(await tools.OpenPort("COM3")));
            Assert.True(ToolContextFactory.ExtractSuccess(await tools.OpenPort("COM10", 9600, 8, 1, 0, tag: "b")));

            var list = await tools.ListOpenPorts();
            Assert.Contains("\"tag\":\"\"", list);  // default session
            Assert.Contains("\"tag\":\"b\"", list);
            Assert.Contains("\"port\":\"COM3\"", list);
            Assert.Contains("\"port\":\"COM10\"", list);
        }
    }

    [Fact]
    public async Task Send_ToTag_RoutesToThatPortsService()
    {
        var (ctx, sp) = ToolContextFactory.Create();
        using (sp)
        {
            var tools = new SerialTools(ctx);
            await tools.OpenPort("COM10", tag: "a");
            var result = await tools.Send("HELLO", tag: "a");
            Assert.True(ToolContextFactory.ExtractSuccess(result));

            var service = (VirtualSerialService)ctx.MultiPort.Ports["a"].Service;
            var sent = service.GetSentData();
            Assert.Single(sent);
            Assert.Equal("HELLO", sent[0].Text);
        }
    }

    [Fact]
    public async Task Send_ToTag_WritesExactlyOneTxTrafficLine_WithPortTag()
    {
        // Multi-port TX must land exactly once in the traffic log, labeled with
        // the real tool and the originating port tag (not a duplicate "rx" row).
        var (ctx, sp) = ToolContextFactory.Create();
        string path = ToolContextFactory.TrafficLogPath(sp);
        try
        {
            var tools = new SerialTools(ctx);
            await tools.OpenPort("COM10", tag: "a");
            var result = await tools.Send("HELLO", tag: "a");
            Assert.True(ToolContextFactory.ExtractSuccess(result));
        }
        finally { sp.Dispose(); }

        var txLines = File.ReadAllLines(path)
            .Where(l => l.Contains("\"direction\":\"TX\"", StringComparison.Ordinal))
            .ToList();
        var line = Assert.Single(txLines);
        Assert.Contains("\"tool\":\"send\"", line);
        Assert.Contains("\"portTag\":\"a\"", line);
    }

    [Fact]
    public async Task OpenPort_AlreadyOpen_TaggedSession_ReportsFullShape()
    {
        // Tagged already-open responses carry the same
        // port/baudRate/dataBits/parity/stopBits shape as a fresh open (plus
        // message+tag), sourced from the config actually applied when the
        // port opened.
        var (ctx, sp) = ToolContextFactory.Create();
        using (sp)
        {
            var tools = new SerialTools(ctx);
            Assert.True(ToolContextFactory.ExtractSuccess(await tools.OpenPort("COM10", 9600, 7, 1, 2, tag: "a")));
            var result = await tools.OpenPort("COM12", 115200, 8, 0, 0, tag: "a");
            Assert.True(ToolContextFactory.ExtractSuccess(result));
            using var doc = System.Text.Json.JsonDocument.Parse(result);
            var data = doc.RootElement.GetProperty("data");
            Assert.Equal("Port already open", data.GetProperty("message").GetString());
            Assert.Equal("COM10", data.GetProperty("port").GetString());
            Assert.Equal(9600, data.GetProperty("baudRate").GetInt32());
            Assert.Equal(7, data.GetProperty("dataBits").GetInt32());
            Assert.Equal(2, data.GetProperty("parity").GetInt32());
            Assert.Equal(1, data.GetProperty("stopBits").GetInt32());
            Assert.Equal("a", data.GetProperty("tag").GetString());
        }
    }

    [Fact]
    public async Task Send_ToUnknownTag_FailsCleanly()
    {
        var (ctx, sp) = ToolContextFactory.Create();
        using (sp)
        {
            var tools = new SerialTools(ctx);
            var result = await tools.Send("HELLO", tag: "ghost");
            Assert.False(ToolContextFactory.ExtractSuccess(result));
            Assert.Contains("ghost", ToolContextFactory.ExtractError(result) ?? "");
        }
    }

    [Fact]
    public async Task Send_NonAsciiUtf8_ReportsFullByteLength()
    {
        // "你好" is 2 chars but 6 UTF-8 bytes. byteLength in the response must
        // reflect the actual bytes the port transmits, not the char count.
        var (ctx, sp) = ToolContextFactory.Create();
        using (sp)
        {
            var tools = new SerialTools(ctx);
            await tools.OpenPort("COM10", tag: "a");
            var result = await tools.Send("你好", tag: "a");
            Assert.True(ToolContextFactory.ExtractSuccess(result));
            using var doc = System.Text.Json.JsonDocument.Parse(result);
            Assert.Equal(6, doc.RootElement.GetProperty("data").GetProperty("byteLength").GetInt32());
        }
    }

    [Theory]
    [InlineData(null, "AA BB CC", 3)]
    [InlineData("a", "AA BB CC", 3)]
    [InlineData(null, "aA\tBB\r\ncc", 3)]
    [InlineData("a", "aA\tBB\r\ncc", 3)]
    [InlineData(null, "\t\r\n", 0)]
    [InlineData("a", "\t\r\n", 0)]
    public async Task Send_Hex_ReportsStrictDecodedByteLength(string? tag, string payload, int expected)
    {
        var (ctx, sp) = ToolContextFactory.Create();
        using (sp)
        {
            var tools = new SerialTools(ctx);
            Assert.True(ToolContextFactory.ExtractSuccess(await tools.OpenPort("COM10", tag: tag)));

            var result = await tools.Send(payload, isHex: true, tag: tag);

            Assert.True(ToolContextFactory.ExtractSuccess(result));
            using var doc = System.Text.Json.JsonDocument.Parse(result);
            Assert.Equal(expected, doc.RootElement.GetProperty("data").GetProperty("byteLength").GetInt32());
        }
    }

    [Fact]
    public async Task ReadData_Tag_IsIsolatedFromDefaultBuffer()
    {
        var (ctx, sp) = ToolContextFactory.Create();
        using (sp)
        {
            var tools = new SerialTools(ctx);
            await tools.OpenPort("COM10", tag: "a");

            // Inject RX on the tagged port only.
            var service = (VirtualSerialService)ctx.MultiPort.Ports["a"].Service;
            service.InjectRxData("41 42"); // "AB"

            var tagged = await tools.ReadData(tag: "a");
            Assert.Contains("\"AB\"", tagged);

            // The default (untagged) buffer must not see the tagged port's data.
            var untagged = await tools.ReadData();
            Assert.DoesNotContain("\"AB\"", untagged);
        }
    }

    [Fact]
    public async Task WaitForResponse_Tag_OnlyMatchesThatPortsData()
    {
        var (ctx, sp) = ToolContextFactory.Create();
        using (sp)
        {
            var tools = new SerialTools(ctx);
            await tools.OpenPort("COM10", tag: "a");

            var service = (VirtualSerialService)ctx.MultiPort.Ports["a"].Service;
            service.InjectRxData("4F 4B"); // "OK"

            var match = await tools.WaitForResponse("OK", tag: "a");
            Assert.Contains("\"matched\":true", match);

            // Default buffer has no data — same pattern must not match there.
            var noMatch = await tools.WaitForResponse("OK", 200);
            Assert.Contains("\"matched\":false", noMatch);
        }
    }

    [Fact]
    public async Task SendAndWait_Tag_SuccessRaisesGuiRequest()
    {
        bool raised = false;
        void Handler() => raised = true;
        SerialTools.GuiRequested += Handler;
        try
        {
            var (ctx, sp) = ToolContextFactory.Create();
            using (sp)
            {
                var tools = new SerialTools(ctx);
                await tools.OpenPort("COM10", tag: "a");
                raised = false; // OpenPort raised; isolate SendAndWait
                var result = await tools.SendAndWait("DATA", "NEVER-MATCHES", tag: "a");
                Assert.True(ToolContextFactory.ExtractSuccess(result));
                Assert.True(raised);
            }
        }
        finally { SerialTools.GuiRequested -= Handler; }
    }

    [Fact]
    public async Task ClearBuffer_Tag_ClearsOnlyThatTag()
    {
        var (ctx, sp) = ToolContextFactory.Create();
        using (sp)
        {
            var tools = new SerialTools(ctx);
            await tools.OpenPort("COM10", tag: "a");
            var service = (VirtualSerialService)ctx.MultiPort.Ports["a"].Service;
            service.InjectRxData("41 42");

            var before = await tools.ReadData(tag: "a");
            Assert.Contains("\"AB\"", before);

            var cleared = await tools.ClearBuffer(target: null, tag: "a");
            Assert.True(ToolContextFactory.ExtractSuccess(cleared));

            var after = await tools.ReadData(tag: "a");
            Assert.DoesNotContain("\"AB\"", after);
        }
    }

    [Fact]
    public void BufferFor_EmptyTag_ReturnsDefaultBuffer()
    {
        var (ctx, sp) = ToolContextFactory.Create();
        using (sp)
        {
            Assert.Same(ctx.Buffer, ctx.BufferFor(""));
            Assert.Same(ctx.Buffer, ctx.BufferFor(null));
        }
    }

    [Fact]
    public void BufferFor_DifferentTags_AreDistinct()
    {
        var (ctx, sp) = ToolContextFactory.Create();
        using (sp)
        {
            var a = ctx.BufferFor("a");
            var b = ctx.BufferFor("b");
            Assert.NotSame(a, b);
            Assert.Same(a, ctx.BufferFor("a")); // cached
        }
    }

    [Fact]
    public async Task ListOpenPorts_Empty_ReturnsZeroCount()
    {
        var (ctx, sp) = ToolContextFactory.Create();
        using (sp)
        {
            var tools = new SerialTools(ctx);
            var list = await tools.ListOpenPorts();
            Assert.Contains("\"count\":0", list);
            Assert.DoesNotContain("\"sensor_a\"", list);
        }
    }

    [Fact]
    public async Task ClosePort_ThenReopenSameTag_DoesNotLeakOldBuffer()
    {
        var (ctx, sp) = ToolContextFactory.Create();
        using (sp)
        {
            var tools = new SerialTools(ctx);

            // First session: open tag "a", receive some RX.
            await tools.OpenPort("COM10", tag: "a");
            var service1 = (VirtualSerialService)ctx.MultiPort.GetPort("a")!.Service;
            service1.InjectRxData("41 42");
            Assert.Contains("\"AB\"", await tools.ReadData(tag: "a"));

            // Close, then reopen the SAME tag.
            Assert.True(ToolContextFactory.ExtractSuccess(await tools.ClosePort(tag: "a")));
            await tools.OpenPort("COM10", tag: "a");

            // The stale "AB" from the first session must NOT be visible.
            var after = await tools.ReadData(tag: "a");
            Assert.DoesNotContain("\"AB\"", after);
        }
    }
}
