$ErrorActionPreference = "Stop"
$ProjectDir = $PSScriptRoot
Set-Location $ProjectDir

$PublishExe = Join-Path $ProjectDir "src\ACCcom.McpServer\bin\Release\net8.0\win-x64\publish\ACCcom.McpServer.exe"
$BuildExe = Join-Path $ProjectDir "src\ACCcom.McpServer\bin\Release\net8.0\ACCcom.McpServer.exe"

# A build is stale when ANY source file under the MCP server or Core is newer
# than its payload. Comparing only the csproj mtime missed six weeks of fixes
# (csproj Oct 19, SerialTools.cs Nov 2 -> the Oct 27 exe passed the check and
# real sessions kept running the old server). The apphost .exe is only a
# launcher, so the freshness check takes the OLDER of exe and .dll.
function Get-NewestSourceTime {
    $newest = [datetime]::MinValue
    foreach ($rel in @("src\ACCcom.McpServer", "src\ACCcom.Core")) {
        $root = Join-Path $ProjectDir $rel
        if (-not (Test-Path $root)) { continue }
        foreach ($f in Get-ChildItem $root -Recurse -File -ErrorAction SilentlyContinue) {
            if ($f.FullName -match '\\(bin|obj)\\') { continue }
            if ($f.LastWriteTime -gt $newest) { $newest = $f.LastWriteTime }
        }
    }
    foreach ($rootFile in @("Directory.Build.props", "Directory.Packages.props")) {
        $p = Join-Path $ProjectDir $rootFile
        if ((Test-Path $p) -and ((Get-Item $p).LastWriteTime -gt $newest)) {
            $newest = (Get-Item $p).LastWriteTime
        }
    }
    return $newest
}

function Get-ArtifactTime([string]$exePath) {
    $dllPath = Join-Path (Split-Path $exePath) "ACCcom.McpServer.dll"
    $exeTime = (Get-Item $exePath).LastWriteTime
    if (-not (Test-Path $dllPath)) { return $exeTime }
    $dllTime = (Get-Item $dllPath).LastWriteTime
    if ($dllTime -lt $exeTime) { return $dllTime }
    return $exeTime
}

$srcTime = Get-NewestSourceTime

# Prefer the R2R-published exe (cold start ~310ms vs ~520ms) when it is
# newer than every source file; otherwise the plain build, else `dotnet run`.
if (Test-Path $PublishExe) {
    if ((Get-ArtifactTime $PublishExe) -ge $srcTime) {
        & $PublishExe
        exit $LASTEXITCODE
    }
}

if (Test-Path $BuildExe) {
    if ((Get-ArtifactTime $BuildExe) -ge $srcTime) {
        & $BuildExe
        exit $LASTEXITCODE
    }
}

# stderr only: stdout is the MCP stdio transport.
[Console]::Error.WriteLine("[ACCcom] No fresh Release build (stale or missing); falling back to dotnet run...")
dotnet run --project src\ACCcom.McpServer\ACCcom.McpServer.csproj -c Release
