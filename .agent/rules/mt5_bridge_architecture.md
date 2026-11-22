# MT5 & DAAS Bridge Architecture Rules & Context

## Project Overview
`trade_dashboard` uses `MtBridgeService` (a .NET 8 web service listening on `http://localhost:5090`) to interface with MetaTrader 4 and MetaTrader 5 brokers via native .NET libraries (`MT4ServerAPI.dll` and `mt5api.dll`).

## Critical MT5 Connection & DLL Details

### 1. Library Versions & Server Protocol Handshake
* **Source of DLL**: `mt5api.dll` is embedded and encrypted inside `DAAS.exe` (.NET Reactor) and extracted using in-memory scanning (`DumpAssemblies.exe`).
* **Client Build Requirement**: Modern MT5 servers (e.g., RKX, Britannia, Trade Capital Holding, Deriv) run builds >= 5800. MetaQuotes servers reject client connections with error code 1010 (`OLD_VERSION`) if the reported client build is outdated (e.g. 3677).
* **Current Working Build**: `mt5api.dll` extracted from DAAS 1.80.0 reports `CLIENT_BUILD = 6207` which connects cleanly without `OLD_VERSION` errors.

### 2. MtBridgeService Code Requirements (`MtBridgeService/Program.cs`)
When integrating the DAAS 1.80.0 `mt5api.dll`:
* **Obsolete Property**: `_mt5.DisconnectOnSymbolUpdate` does not exist in this build. Attempting to call it will cause compile errors (`CS1061`) or runtime JIT linkage failures. Do not add it back.
* **LoginIdPath Decoder**: For MT5 servers running build >= 4852, authentication credentials are decoded via a web decoder endpoint. You MUST configure:
  ```csharp
  _mt5.LoginIdPath = "http://107.161.75.156:6902";
  _mt5.ConnectTimeout = 30000;
  _mt5.ExecutionTimeout = 900000;
  ```
  If `LoginIdPath` is left at default (`http://loginid-mt5.mtapi.io`), decoding fails without paid mtapi.io subscription credentials.

### 3. Build & Deployment Path
* Reference path: `..\MT-DLLS\mt5api.dll` and `..\MT-DLLS\MT4ServerAPI.dll`.
* Executable path: `MtBridgeService/bin/Release/net8.0/MtBridgeService.exe`.
* When replacing DLLs, ALWAYS stop `MtBridgeService` first (via `kill-MTBridge.bat` or `taskkill /f /im MtBridgeService.exe`) before rebuilding, otherwise MSBuild fails due to file locks (`MSB3021`).
* Rebuild command:
  ```cmd
  dotnet build MtBridgeService/MtBridgeService.csproj -c Release
  ```

### 4. Updating DLLs from Future DAAS Releases
* Use `DumpAssemblies.exe` (run as Administrator while DAAS is running).
* Specify an output directory on a drive with sufficient disk space (e.g. `C:\DAAS_extracted`).
* Test connection with `TestConnect.cs` before deploying into `MtBridgeService`.
