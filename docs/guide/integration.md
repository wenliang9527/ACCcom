# 集成指南

ACCCOM 提供多种集成方式：内嵌 HTTP REST API、WebSocket 实时推送、MCP Server（AI 可直接调用）、国际化与主题切换。本文档涵盖所有外部集成接口的详细说明。

## HTTP API

内嵌 EmbedIO HTTP 服务，端口 **8899**。所有接口统一返回 JSON 格式：

```json
{
  "success": true,
  "error": null,
  "data": {}
}
```

- `success`：操作是否成功
- `error`：失败时的错误描述
- `data`：成功时的返回数据

### 安全与鉴权

HTTP 服务默认仅监听 `127.0.0.1`（回环地址），并内置以下防护：

- **Host 校验**：拒绝 Host 头非回环地址的请求，缓解 DNS Rebinding 攻击。
- **Origin/Referer 校验**：拒绝来自非本机网页的跨站请求（CSRF 防护）。
- **路径约束**：解析器脚本与录制文件只能位于专用目录内，拒绝 `..` 等路径穿越。

如需进一步加固（例如本机存在多用户场景），可在 `%LOCALAPPDATA%\ACCcom\settings.json` 中配置访问令牌：

```json
{ "HttpApiToken": "你的随机长令牌" }
```

启用后，所有 `/api` 与 `/ws` 请求必须携带令牌：

```bash
curl -H "X-ACCcom-Token: 你的随机长令牌" http://127.0.0.1:8899/api/status
# 或使用查询参数
curl "http://127.0.0.1:8899/api/status?token=你的随机长令牌"
```

### 串口管理

| 方法 | 路径 | 说明 |
|------|------|------|
| GET | `/api/ports` | 列出可用串口 |
| GET | `/api/status` | 获取连接状态、当前配置、收发计数 |
| POST | `/api/port/open` | 打开串口 |
| POST | `/api/port/close` | 关闭串口 |
| GET | `/api/health` | 健康检查 |
| GET | `/api/metrics` | Prometheus 文本格式指标（uptime、bytes、buffer_usage 等） |

**打开串口：**

```bash
curl -X POST -H "Content-Type: application/json" \
  -d '{"Port":"COM3","BaudRate":115200,"DataBits":8,"StopBits":1,"Parity":0,"Dtr":false,"Rts":false}' \
  http://127.0.0.1:8899/api/port/open
```

> 注意：JSON 属性名采用 PascalCase（首字母大写），与 C# 模型属性名一致。

**获取状态：**

```bash
curl http://127.0.0.1:8899/api/status
# → {"success":true,"data":{"isOpen":true,"currentPort":"COM3","baudRate":115200,"rxCount":42,"txCount":10,"bufferCount":52}}
```

### 数据收发

| 方法 | 路径 | 说明 |
|------|------|------|
| POST | `/api/send` | 发送数据到串口 |
| GET | `/api/data` | 获取收发数据（支持增量拉取、过滤、限制） |
| POST | `/api/wait-for` | 阻塞等待匹配数据（超时返回） |
| POST | `/api/clear` | 清空数据缓冲区 |

**发送 ASCII 数据（JSON）：**

```bash
curl -X POST -H "Content-Type: application/json" \
  -d '{"Data":"AT+GMR","IsHex":false}' \
  http://127.0.0.1:8899/api/send
```

**发送 HEX 数据：**

```bash
curl -X POST -H "Content-Type: application/json" \
  -d '{"Data":"41 54 2B 47 4D 52 0D 0A","IsHex":true}' \
  http://127.0.0.1:8899/api/send
```

**纯文本发送（向后兼容）：**

```bash
# ASCII
curl -X POST -d "AT+GMR" http://127.0.0.1:8899/api/send

# HEX（hex: 前缀）
curl -X POST -d "hex:41542B474D520D0A" http://127.0.0.1:8899/api/send
```

**获取数据（增量拉取 + 过滤）：**

```bash
# 获取 since=0 之后的所有数据，最多 100 条
curl "http://127.0.0.1:8899/api/data?since=0&limit=100"

# 只获取 RX 方向的数据
curl "http://127.0.0.1:8899/api/data?since=0&direction=RX"
```

**等待设备响应（关键功能）：**

```bash
# 等待包含 "OK" 的响应，超时 5 秒
curl -X POST -H "Content-Type: application/json" \
  -d '{"Pattern":"OK","TimeoutMs":5000,"MatchMode":"contains","Direction":"RX"}' \
  http://127.0.0.1:8899/api/wait-for

# 正则匹配
curl -X POST -H "Content-Type: application/json" \
  -d '{"Pattern":"AT\\+\\w+","TimeoutMs":3000,"MatchMode":"regex"}' \
  http://127.0.0.1:8899/api/wait-for
```

`wait-for` 参数说明：

- `pattern`：匹配内容（必填）
- `timeoutMs`：超时毫秒数，默认 5000，范围 100~60000
- `matchMode`：`contains`（默认）、`regex`、`exact`
- `matchHex`：是否在 HEX 数据上匹配（默认 false，即在文本上匹配）
- `direction`：仅匹配指定方向 `RX`/`TX`（默认任意）

**清空缓冲区：**

```bash
curl -X POST -H "Content-Type: application/json" \
  -d '{"Target":"rx"}' http://127.0.0.1:8899/api/clear
# Target: "rx" | "tx" | "all"（默认 all）
```

### 协议解析器

| 方法 | 路径 | 说明 |
|------|------|------|
| GET | `/api/parsers` | 列出可用解析器及当前激活项 |
| GET | `/api/parser/read?name=xxx` | 读取解析器 .csx 源码 |
| POST | `/api/parser/write` | 写入/更新 .csx 解析器脚本 |
| POST | `/api/parser/activate` | 激活/停用指定解析器 |
| POST | `/api/parser/parse-raw` | 离线解析 Hex 数据（无需串口） |

```bash
# 列出解析器
curl http://127.0.0.1:8899/api/parsers

# 读取解析器源码
curl "http://127.0.0.1:8899/api/parser/read?name=sample"

# 写入/更新解析器脚本
curl -X POST -H "Content-Type: application/json" \
  -d '{"Name":"my-protocol","Code":"var result = new List<FieldAnnotation>();\nreturn result;"}' \
  http://127.0.0.1:8899/api/parser/write

# 激活解析器
curl -X POST -H "Content-Type: application/json" \
  -d '{"Name":"my-protocol"}' http://127.0.0.1:8899/api/parser/activate

# 停用
curl -X POST -H "Content-Type: application/json" \
  -d '{"Name":null}' http://127.0.0.1:8899/api/parser/activate

# 离线解析 Hex 数据
curl -X POST -H "Content-Type: application/json" \
  -d '{"Hex":"AA 55 06 01 19 2E"}' http://127.0.0.1:8899/api/parser/parse-raw

# 指定解析器离线解析
curl -X POST -H "Content-Type: application/json" \
  -d '{"Hex":"AA 55 06 01 19 2E","ParserName":"sample"}' \
  http://127.0.0.1:8899/api/parser/parse-raw
```

### Modbus API

| 方法 | 路径 | 说明 |
|------|------|------|
| POST | `/api/modbus/read` | 读取 Modbus 寄存器（01-04 功能码） |
| POST | `/api/modbus/write` | 写入 Modbus 寄存器/线圈（05-06、15-16、22-23 功能码） |
| POST | `/api/modbus/scan` | 扫描 Modbus 网络上的从站设备 |
| POST | `/api/slave/create` | 创建虚拟 Modbus 从站 |
| POST | `/api/slave/remove` | 移除 Modbus 从站 |
| GET | `/api/slaves` / `/api/slave/list` | 列出活跃从站设备（两路由等价） |
| POST | `/api/slave/write` | 写入从站寄存器值 |
| POST | `/api/slave/read` | 读取从站寄存器值 |
| POST | `/api/baud/detect` | 自动探测设备波特率 |
| GET | `/api/statistics` | 获取接收速率、错误率、帧间隔等统计信息 |

```bash
# 读取保持寄存器
curl -X POST -H "Content-Type: application/json" \
  -d '{"slaveId":1,"functionCode":"ReadHoldingRegisters","startAddress":0,"quantity":10}' \
  http://127.0.0.1:8899/api/modbus/read

# 获取统计信息
curl http://127.0.0.1:8899/api/statistics

# 获取从站列表
curl http://127.0.0.1:8899/api/slaves
# → {"success":true,"data":[{"id":"slave_1","slaveId":1,"transportType":"tcp","connectionParam":"15000","isRunning":true}]}
```

### 录制 API

| 方法 | 路径 | 说明 |
|------|------|------|
| POST | `/api/recording/start` | 开始录制串口通信到 JSONL 文件 |
| POST | `/api/recording/stop` | 停止当前录制 |
| GET | `/api/recording/status` | 查询录制状态 |
| POST | `/api/recording/replay` | 回放历史录制的会话文件 |

## WebSocket 实时推送

`HttpService` 内嵌 `SerialWebSocketHandler`，提供 WebSocket 端点 `/ws`：

- 数据到达时自动推送到所有已连接的 WebSocket 客户端
- 格式与 HTTP API `/api/data` 一致
- 适合实时监控面板、Web 端数据流可视化

## i18n 国际化

基于 `LanguageManager` 的多语言支持：

- 内置语言包：中文（`zh-CN.json`）、英文（`en-US.json`）
- 语言包存放于 `src/ACCcom/Languages/` 目录
- 运行时切换，无需重启
- 所有 UI 文本通过资源键引用
- Modbus 功能本地化支持

## 主题系统

基于 WPF ResourceDictionary 的主题切换，共 7 款（`Ctrl+D` 循环切换，或点标题栏主题按钮打开画廊挑选，每款附实时预览与一句话说明）：

| 主题 | 灵感 | 风格 | 强调色 |
|------|------|------|--------|
| `LightTheme`（昼白） | — | 纸白底 + 罗兰紫，日间默认 | 紫 `#7C3AED` |
| `DarkTheme`（墨） | — | 中性锌灰暗色，夜间默认 | 亮紫 `#A78BFA` |
| `MonetSunrise` | 莫奈《日出·印象》 | 晨雾纸白 + 日出橙，明亮的日间印象派 | 橙 `#C4550A` |
| `VanGoghWheat` | 梵高《麦田群鸦》 | 麦浪奶油底 + 炽麦金，田野日光 | 金 `#C99700` |
| `KlimtKiss` | 克里姆特《吻》 | 暖夜黑 + 吻之绯红 + 金箔质感（深色） | 红 `#E5484D` |
| `HokusaiWave` | 葛饰北斋《神奈川冲浪里》 | 和纸米白 + 普鲁士蓝，版画清朗亮色 | 蓝 `#1D4E89` |
| `VermeerPearl` | 维米尔《戴珍珠耳环的少女》 | 深墨底 + 珍珠青 + 柠檬黄点缀（深色） | 青 `#2FBFA5` |

- 资源文件存放于 `src/ACCcom/Themes/` 目录，每个主题定义同一套资源键
- 卡片表面使用微渐变顶光，呈现干净的油画质感（不再叠加平铺底纹）
- 运行时无缝切换，无需重启；选择持久化到 `settings.json` 的 `Theme` 字段
- Modbus 窗口主题适配

## AI 集成

### 方案一：MCP Server（推荐）

ACCcom.McpServer 是一个独立进程的 MCP stdio 服务器，AI 客户端可直接启动并调用 11 个工具（list_ports / list_open_ports / open_port / close_port / send / read_data / wait_for_response / wait_for_quiet / send_and_wait / clear_buffer / traffic_log），无需 HTTP 配置。

**运行模式：**

> MCP Server 以**直连模式**运行，直接管理串口，串口工具始终可用。
> 首次真正的串口通信（open_port / send / send_and_wait）时，服务器会尝试拉起桌面 GUI 的「MCP 流量」窗口（每进程一次；GUI 已在运行则不重复拉起），让没有面板的客户端（Claude Code 等）的用户也能看到 AI 的收发。只读调用（list_ports / read_data / traffic_log）不触发。

**ACCCOM_MCP_NO_GUI：禁用 GUI 自动拉起**

当客户端自带流量视图时——典型是 DeepSeek Harness + dsh-serial-panel 插件（浏览器面板尾随同一份 `%LOCALAPPDATA%\ACCcom\mcp-traffic.jsonl`）——在 MCP server 的 env 中设置 `ACCCOM_MCP_NO_GUI=1` 即可彻底禁用自动拉起。取值 `1`/`true`/`yes`/`on`（大小写不敏感）有效；未设置或其它值表示允许拉起。

- 共享日志照常写入，`traffic_log` 工具与 DSH 面板数据不受任何影响；
- 需要桌面端时随时手动启动 `ACCcom.exe`，工具栏有「MCP 流量」窗口按钮；
- DSH 的配置位置：`~\.dsh\profiles\{desktop,web}\cordis.patch.yml` 中 `mcp-acccom` 块的 `env` 段。

**连接编程工具（AI 客户端）：**

所有支持 MCP 的编程工具都通过同一个 stdio 协议接入。推荐直接使用**编译后的 exe**（比 `dotnet run` 启动快 10 倍以上）。下例中 `<repo-root>` 指仓库根目录，请替换为你本机的实际路径：

```json
{
  "mcpServers": {
    "acccom": {
      "command": "<repo-root>\\src\\ACCcom.McpServer\\bin\\Release\\net8.0\\ACCcom.McpServer.exe",
      "cwd": "<repo-root>"
    }
  }
}
```

将上述 `mcpServers` 片段放入对应工具的配置文件：

| 工具 | 配置文件位置 | 说明 |
|------|-------------|------|
| **Claude Desktop** | `%APPDATA%\Claude\claude_desktop_config.json` | 完整 `{ "mcpServers": {...} }` 对象，修改后需重启应用 |
| **Cursor** | 项目根 `.cursor/mcp.json` 或全局 `~/.cursor/mcp.json` | 项目级配置需重新打开窗口生效 |
| **VS Code（Cline / Roo 等插件）** | 插件各自的管理界面或 `.vscode/mcp.json` | Cline 在设置页粘贴同一片段 |
| **opencode** | 项目根 `opencode.json` | `dotnet run` 或 exe 均可，推荐 exe |
| **ZCode** | `~/.zcode/cli/config.json`（全局）→ `mcp.servers` | 仓库内已提供 `launch_acccom.ps1` 启动器，见下方 ZCode 配置示例 |

> 提示：`cwd` 必须指向仓库根目录。若工具的配置格式不支持 `cwd` 字段，直接去掉该行即可。

**ZCode 配置示例（本机已生效）：**

编辑 `%USERPROFILE%\.zcode\cli\config.json`，在 `mcp.servers` 下加入：

```json
{
  "mcp": {
    "servers": {
      "acccom": {
        "enabled": true,
        "type": "stdio",
        "command": "powershell",
        "args": ["-ExecutionPolicy", "Bypass", "-File", "launch_acccom.ps1"],
        "cwd": "<repo-root>"
      }
    }
  }
}
```

`launch_acccom.ps1` 优先启动编译好的 Release exe（秒级启动），未构建时才回退到 `dotnet run`。修改配置后重启 ZCode 会话即生效，调用 `list_ports` 可验证连接。

**ZCode 内使用：** 无需手动打开任何东西，工具以 `mcp__acccom__*` 形式在会话内直接可用，用自然语言提出需求即可（如"列出可用串口"→ `list_ports`）。输入 `/acccom-gui` 启动 WPF 桌面端做可视化监控（桌面端与 MCP 互不影响，各自独立管理串口）。

> **性能提示：** 运行 `dotnet publish src/ACCcom.McpServer -c Release` 生成 R2R 预编译版本后，`launch_acccom.ps1` 会自动优先使用它——冷启动从 ~520ms 降至 ~310ms（工作集约 52MB，其中托管堆仅 ~3MB，其余为 .NET 运行时固定成本）。

**验证连接：** 调用 `list_ports` 列出本机串口即表示连接成功。

**AI 自动化串口调试完整工作流：**

```
阅读设备协议文档
  → open_port(port="COM3", baudRate=115200)     # 打开串口
  → send(data="AT+GMR")                         # 发送指令
  → send_and_wait(data="AT+GMR", pattern="OK", timeoutMs=3000)  # 发送并等待响应
  → wait_for_quiet(quietMs=200)                 # 或：等待流式响应传输完毕
  → read_data(tail=50, direction="RX")          # 读取最新响应（也可用 sinceId 增量拉取）
  → read_data(sinceId=cursor, waitMs=1500)      # 长轮询：有新数据立即返回，否则最多等 1.5s
  → read_data(tail=20, fields="text")           # 只要文本列（省掉 hex，响应减半）
```

**可用 MCP Tools（12 个）：**

| Tool | 说明 |
|------|------|
| `list_ports` | 列出可用串口 |
| `list_open_ports` | 列出已打开会话 |
| `open_port` | 打开串口（波特率、数据位、停止位、校验位、DTR/RTS），`port` 也接受 TCP 端点（见下节）；成功响应回显实际生效的 `port`/`baudRate`/`dataBits`/`parity`/`stopBits`（19200 8E1 等线路格式可直接确认） |
| `close_port` | 关闭串口 |
| `set_baud` | 在不关闭端口、不翻转 DTR/RTS（避免设备复位）的情况下改波特率，供波特率探测使用 |
| `send` | 发送数据（ASCII 或 HEX） |
| `read_data` | 读取缓冲数据：`sinceId`/`limit`/`direction` 增量拉取、`tail=N` 取最新 N 条、`waitMs` 长轮询（游标耗尽时挂起等待新数据，事件驱动、到达即返回；与 `tail=N` 同传时先等新数据到达或超时，再取最新 N 条）；`maxLength` 截断超长文本（默认服务端上限 2000 字符/条，显式指定可放宽至 65536）；`fields` 按列裁剪响应（如 `fields=text` 省掉 hex 列）；`direction` 只认 RX/TX（大小写不敏感、可留空白），其余值报 `INVALID_DIRECTION` |
| `wait_for_response` | 阻塞等待匹配数据（支持 contains / regex / exact 匹配，可超时） |
| `wait_for_quiet` | 等待串口静默 quietMs 毫秒（确认流式响应已传输完毕，配合 read_data tail 使用） |
| `send_and_wait` | 发送数据并等待匹配响应（组合 send + wait_for_response，减少 AI 调用轮次） |
| `clear_buffer` | 清空缓冲区（rx/tx/all，大小写不敏感；未知值报 `INVALID_CONFIG` 而非静默不清） |
| `traffic_log` | 串口流量飞行记录仪：所有 MCP 收发（含已被 read_data 消费的数据）的审计层读数；`sinceSeq` 游标增量、`direction`（TX/RX/SYS）/`portTag`（大小写不敏感）/`search` 过滤、`compact` 省 token 投影 |

**TCP 端点（串口桥）**

`open_port` 的 `port` 参数除 `COM3` 外还接受 TCP 端点：规范形式 `tcp://host:port` 与裸
`host:port`（Windows 串口名不含冒号，二者不冲突；响应统一回显归一化的 `tcp://host:port`）。
典型场景是无线 DAP（windowsair 固件）的 UART-TCP 桥（默认端口 1234）——SWD 走 usbip、
串口走 TCP，两条通路互不干扰，可同时无线烧录+无线看日志。语义要点：

- **波特率握手**：TCP 打开后服务会**把 baudRate+校验位后缀作为首包发出**（如 `19200E`；纯数字=8N1、`O`=奇校验、`E`=偶校验——即 open_port 的 `baudRate`+`parity` 参数共同决定桥侧线路配置）。首包**必须精确到字节、无结尾换行**：桥对整个首包做校验，内联换行会使解析失败且整包当垃圾转发给目标板。握手被桥吞掉不达目标板，且首包窗口被确定占用——之后发送任何纯数字/带后缀载荷都会原样转发，不会被误当指令。握手作为一条 TX 记录进缓冲与 traffic_log（连接后看到 TX "19200E" 是预期行为，不是脏数据）。波特率上限 1999999（桥固件约束，超出报 `INVALID_CONFIG`）。
- **非 windowsair 的裸 TCP 端点**（如 USR 类网串服务器）不认识该握手，会收到这条 TX——接这类设备时把这一点计入排障清单。
- **set_baud 透明重连**（v3 桥起可用）：换速指令只在连接后的首包有效，因此 TCP 上的 `set_baud` 通过断开重连+重握手实现；重连前固定留 **300ms 宽限**——桥处理完 FIN 前有 ~200ms busy 窗口，且旧 FIN 与新 SYN 走不同 TCP 连接、WiFi 重传可让 SYN 抢先到达（被踢无法在连接时同步检测，只能预防）。tag/缓冲/会话保持不变。
- **单客户端**：桥只允许一个 TCP 客户端，旧连接有效期内的新连接会被踢一次。**v3 固件（md5 0cf8c045）**对 FIN/RST/write 失败均正确释放槽位，断开后即可重连；acccom 的 set_baud 宽限与默认 3s 自动重连已覆盖 busy 窗口。v2 及更早：对端断开（含干净 FIN）不释放槽位，一次固件启动只服务一次连接，TCP 上的 set_baud 不可用，恢复需重启 DAP。
- **连接必然释放**（僵尸连接会占死单客户端桥）：进程内所有放弃路径（关闭/重连换速/异常回收）统一走 socket 关闭；MCP 宿主在 stdio EOF 时显式 Dispose 容器（排空后 FIN）；进程崩溃由 OS 在终止时关闭全部句柄（FIN/RST）。服务实例若被泄漏且已连接，会被挂起的读操作 GC 根化而不可回收——此残余场景由规划的固件侧空闲超时兜底。
- 数据位/停止位/校验位/DTR/RTS 对 TCP 端点无意义，参数被忽略。

### MCP 响应约定

所有 MCP 工具遵循统一信封与省 token 规则：

**信封**

```json
{"success": true,  "data": { ... }}
{"success": false, "error": {"code": "PORT_NOT_OPEN", "message": "Port with tag ghost is not open"}}
```

- 失败时按 `error.code` 机器分支，`error.message` 仅面向人类。稳定错误码：
  `PORT_REQUIRED` / `PORT_NOT_OPEN` / `OPEN_FAILED` / `CLOSE_FAILED` /
  `SEND_FAILED` / `EMPTY_DATA` / `INVALID_HEX` / `PATTERN_REQUIRED` / `INVALID_FIELDS` /
  `INVALID_CONFIG` / `INVALID_PATTERN` / `INVALID_DIRECTION` / `INTERNAL`

**健壮性契约**

- **tag 诚实化**：`read_data` / `wait_for_response` / `wait_for_quiet` / `clear_buffer` / `close_port`
  传入未打开的 tag 时立即报 `PORT_NOT_OPEN`（此前静默返回空数据或阻塞整个超时，
  `clear_buffer` 还会为拼错的 tag 永久分配缓冲）——agent 不会再把「tag 拼错」误读为「没有数据」。
  `close_port` 对未打开的端口同样报 `PORT_NOT_OPEN`，不再假报关闭成功。
- **matchMode 校验**：`wait_for_response` / `send_and_wait` 的 `matchMode` 必须是
  `contains` / `exact` / `regex`（大小写不敏感），regex 模式会先编译校验；未知模式或
  非法 regex 报 `INVALID_PATTERN`（此前未知模式静默按 `contains` 降级、非法 regex 表现为超时）。
- **direction/clear target 校验**：`read_data` / `wait_for_response` / `send_and_wait` /
  `traffic_log` 的 `direction` 过滤词归一化（去空白、大小写不敏感、`all` 等价于不过滤），
  未知值报 `INVALID_DIRECTION`（此前如 `"receive"` 会静默过滤成空结果、wait 工具白等满
  超时）；`send_and_wait` 的空字符串 `direction` 统一按默认 `RX` 处理（此前被当成
  「任意方向」，自己的 TX 回显即可满足等待）。`clear_buffer` 的 `target` 未知值报
  `INVALID_CONFIG`（此前静默 no-op 却返回 success，agent 会误以为旧数据已清空）。
- **异常信封**：任何工具内部未预期异常都经 `ToolContext.Guard` 转为 `INTERNAL`
  错误码信封（message 含异常类型与原因），不再以原始异常文本逃逸。
- **形状统一**：`open_port` 已开口响应与新开口同 schema（`port`/`baudRate`/`dataBits`/
  `parity`/`stopBits` 取自实际生效配置）；`send_and_wait` 响应带 `byteLength`（与 `send` 同契约）。

**条目（read_data / wait 响应内嵌 entry）**

```json
{"id":7,"timestamp":"2026-09-26T10:30:00.123+08:00","direction":"RX","text":"OK","hex":"4F 4B"}
```

- **稀疏省略**：空/默认值列不输出——`portTag:""`、`truncated:false`、空 `text`/`hex`、回显的空 `tag:""` 均省略（全部工具统一，含 `send`/`wait_*`/`open_port`/`clear_buffer` 的 `data.tag`）。解析方按「列可缺省」处理；`list_open_ports` 中默认会话的 `tag:""` 是会话标识而非回显，始终保留。
- **时间戳**：全工具统一 ISO-8601 毫秒精度 `yyyy-MM-ddTHH:mm:ss.fff±hh:mm`（不再输出 7 位小数）。
- **`fields` 列选择**：逗号分隔子集 `id,timestamp,direction,portTag,text,hex,truncated`（默认全量；`fields=text` 用于纯文本流，直接砍掉最大的 hex 列）；未知列名报 `INVALID_FIELDS`。
- **hex 保持空格分隔**（`4F 4B`），与 GUI 显示一致，可直接粘回 `send(isHex=true)`。

**游标**

- `read_data` 返回 `latestId`（到达序游标）；`wait_for_response` / `send_and_wait` / `wait_for_quiet` 响应同样带 `latestId`——任何读/等操作后都可用 `read_data(sinceId=latestId)` 无缝续轮，无重读、无遗漏。
- `send` / `send_and_wait` 不回显发送内容（请求与响应各一份即可），只返回 `byteLength` / `isHex`。

### 方案二：HTTP API（备用）

ACCCOM WPF 桌面端启动时自动监听 `http://127.0.0.1:8899`，通过 REST API 控制串口。

```powershell
# 发送指令并等待响应
Invoke-RestMethod -Uri "http://127.0.0.1:8899/api/send" -Method Post -ContentType "application/json" -Body '{"data":"AT+GMR"}'
Invoke-RestMethod -Uri "http://127.0.0.1:8899/api/wait-for" -Method Post -ContentType "application/json" -Body '{"pattern":"OK","timeoutMs":3000}'

# 增量读取接收数据
$data = Invoke-RestMethod -Uri "http://127.0.0.1:8899/api/data?since=0"
$data.data.entries | ForEach-Object { "[$($_.timestamp)][$($_.direction)] $($_.text)" }
```

### 数据格式

所有输出统一格式（日志 / API / MCP）：

```
[14:30:22.123][RX] 41 54 2B 47 4D 52 0D 0A | AT+GMR
```

- `RawHex`：十六进制，空格分隔
- `Text`：UTF-8 解码文本
- `Fields`：激活解析器后，RX 条目自动附带结构化字段标注
- Modbus 事务日志格式：`[时间戳] Slave=0x01 FC=0x03 Req=... Resp=... Status=OK`

## 相关文档

- [架构指南](../guide/architecture.md)
