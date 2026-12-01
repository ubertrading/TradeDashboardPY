<#
.SYNOPSIS
    Automated MT5 DLL Patcher & Deployer for TradeDashboard
.DESCRIPTION
    Builds CustomMt5, deploys mt5api.dll to MT-DLLS, rebuilds MtBridgeService,
    and restarts the service with a health check.
.PARAMETER BuildNumber
    Optional client build number to update in Connection.cs (e.g. 6230, 6360).
.PARAMETER PatchSource
    Optional path to a new decompiled vendor source folder to receive patch files.
.PARAMETER NoRestart
    Skip restarting MtBridgeService.
.PARAMETER CheckHealth
    Only check MtBridgeService status without building.
#>

param(
    [int]$BuildNumber = 0,
    [string]$PatchSource = "",
    [switch]$NoRestart,
    [switch]$CheckHealth
)

$ErrorActionPreference = "Stop"
$PatchesDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$RootDir = (Resolve-Path (Join-Path $PatchesDir "..\..")).Path
$MtDllsDir = Join-Path $RootDir "MT-DLLS"
$CustomMt5Dir = Join-Path $MtDllsDir "CustomMt5"
$CustomMt5Csproj = Join-Path $CustomMt5Dir "CustomMt5.csproj"
$Mt5ApiTarget = Join-Path $MtDllsDir "mt5api.dll"
$OldDllsDir = Join-Path $MtDllsDir "old"
$MtBridgeDir = Join-Path $RootDir "MtBridgeService"
$MtBridgeCsproj = Join-Path $MtBridgeDir "MtBridgeService.csproj"
$BridgeUrl = "http://localhost:5090"

function Write-PatchLog([string]$msg) {
    Write-Host "[PATCH] $msg" -ForegroundColor Cyan
}

if ($CheckHealth) {
    try {
        $resp = Invoke-RestMethod -Uri "$BridgeUrl/api/status" -TimeoutSec 3
        $resp | ConvertTo-Json -Depth 5
    } catch {
        Write-Host "Health check failed: $_" -ForegroundColor Red
        exit 1
    }
    exit 0
}

# Verify dotnet CLI
try {
    $ver = dotnet --version
    Write-PatchLog "Found .NET SDK: $ver"
} catch {
    Write-Host "ERROR: dotnet CLI not found on PATH. Install .NET 8 or 9 SDK." -ForegroundColor Red
    exit 1
}

# Apply patch files to an external source tree if requested
if ($PatchSource -ne "") {
    if (-not (Test-Path $PatchSource)) {
        Write-Host "ERROR: Source directory '$PatchSource' not found." -ForegroundColor Red
        exit 1
    }
    Write-PatchLog "Applying patch files to '$PatchSource'..."
    $patchedFiles = @(
        "Connection.cs", "AccountLoader.cs", "CmdHandler.cs", "MT5API.cs",
        "ServersDatLoader.cs", "AccessRecEx.cs", "AddressRecEx.cs",
        "InBufAccLoad.cs", "ConnectHelper.cs", "Subscriber.cs"
    )
    foreach ($f in $patchedFiles) {
        $src = Join-Path $CustomMt5Dir $f
        $dst = Join-Path $PatchSource $f
        if (Test-Path $src) {
            Copy-Item $src $dst -Force
            Write-PatchLog "  -> Applied $f"
        }
    }
}

# Update Build number if requested
if ($BuildNumber -gt 0) {
    $connCs = Join-Path $CustomMt5Dir "Connection.cs"
    Write-PatchLog "Updating CLIENT_BUILD in Connection.cs to $BuildNumber..."
    $content = Get-Content $connCs -Raw
    $content = $content -replace "((?:internal|public|private)\s+(?:static\s+|const\s+)?(?:ulong|uint|int)\s+CLIENT_BUILD\s*=\s*)\d+([uUlL]*;)", "`${1}$BuildNumber`${2}"
    $content = $content -replace "(public\s+static\s+int\s+CLIENT_BUILD_STATIC\s*=\s*)\d+;", "`${1}$BuildNumber;"
    Set-Content $connCs -Value $content -Encoding utf8
}

# Stop MtBridgeService
Write-PatchLog "Stopping running MtBridgeService instances..."
Get-Process MtBridgeService -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Seconds 1

# Build CustomMt5
Write-PatchLog "Building CustomMt5 (Release)..."
dotnet build $CustomMt5Csproj -c Release
if ($LASTEXITCODE -ne 0) {
    Write-Host "ERROR: CustomMt5 build failed!" -ForegroundColor Red
    exit 1
}

$builtDll = Join-Path $CustomMt5Dir "bin\Release\net8.0\mt5api.dll"
if (-not (Test-Path $builtDll)) {
    Write-Host "ERROR: Built DLL not found at $builtDll" -ForegroundColor Red
    exit 1
}

# Backup existing mt5api.dll
if (Test-Path $Mt5ApiTarget) {
    if (-not (Test-Path $OldDllsDir)) { New-Item -ItemType Directory -Path $OldDllsDir -Force | Out-Null }
    $timestamp = (Get-Date).ToString("yyyyMMdd_HHmmss")
    $backupPath = Join-Path $OldDllsDir "mt5api_$timestamp.dll"
    Copy-Item $Mt5ApiTarget $backupPath -Force
    Write-PatchLog "Backed up current mt5api.dll -> $backupPath"
}

# Deploy to MT-DLLS
Copy-Item $builtDll $Mt5ApiTarget -Force
$size = (Get-Item $Mt5ApiTarget).Length
Write-PatchLog "Deployed new mt5api.dll ($size bytes) to $Mt5ApiTarget"

# Rebuild MtBridgeService
Write-PatchLog "Rebuilding MtBridgeService (Release)..."
dotnet build $MtBridgeCsproj -c Release
if ($LASTEXITCODE -ne 0) {
    Write-Host "ERROR: MtBridgeService build failed!" -ForegroundColor Red
    exit 1
}

# Restart and verify bridge
if (-not $NoRestart) {
    Write-PatchLog "Starting MtBridgeService in background..."
    $bridgeExe = Join-Path $MtBridgeDir "bin\Release\net8.0\MtBridgeService.exe"
    Start-Process -FilePath $bridgeExe -WorkingDirectory $RootDir -WindowStyle Hidden

    Write-PatchLog "Waiting for MtBridgeService to respond on $BridgeUrl..."
    $healthy = $false
    for ($i = 0; $i -lt 15; $i++) {
        Start-Sleep -Seconds 1
        try {
            $st = Invoke-RestMethod -Uri "$BridgeUrl/api/status" -TimeoutSec 2
            if ($st.status -eq "ok") {
                $healthy = $true
                Write-PatchLog "SUCCESS: MtBridgeService is healthy (version: $($st.version))"
                # Load config
                $cfgPath = Join-Path $RootDir "configs\mt_direct_accounts.json"
                $body = @{ Path = $cfgPath } | ConvertTo-Json
                $loadRes = Invoke-RestMethod -Uri "$BridgeUrl/api/config/load" -Method Post -ContentType "application/json" -Body $body
                Write-PatchLog "Loaded $($loadRes.loaded) accounts from $($loadRes.path)"
                break
            }
        } catch { }
    }

    if (-not $healthy) {
        Write-Host "WARNING: MtBridgeService did not respond within 15 seconds." -ForegroundColor Yellow
        exit 1
    }
}

Write-PatchLog "ALL DONE! mt5api.dll patched, deployed, and MtBridgeService verified."
exit 0
