# MT5 Direct DLL (mt5api.dll) Patching & Maintenance Guide

This directory documents the modifications made to the `.NET` MT5 API library (`mt5api.dll`) to establish reliable direct connections to brokers using MetaQuotes FB80 multi-cluster architecture (such as **Deriv**).

---

## 1. Automated Scripts

Two scripts are provided in `MT-DLLS/Patches/` for one-click patching, compiling, and deployment:
* **Python**: `python MT-DLLS/Patches/patch_mt5_dll.py`
* **PowerShell**: `.\MT-DLLS\Patches\patch_mt5_dll.ps1`

### Common Usage Commands:
```powershell
# 1. Standard build & deploy:
#    Recompiles CustomMt5, updates MT-DLLS/mt5api.dll, rebuilds MtBridgeService
python MT-DLLS/Patches/patch_mt5_dll.py

# 2. Update MT5 Terminal Client Build Number (e.g. to 6360):
python MT-DLLS/Patches/patch_mt5_dll.py --build-number 6360

# 3. Apply patches to a newly decompiled vendor source tree:
python MT-DLLS/Patches/patch_mt5_dll.py --patch-source "D:\Path\To\NewVendorSource"

# 4. Check if MtBridgeService is running and responsive:
python MT-DLLS/Patches/patch_mt5_dll.py --check-health
```

---

## 2. Core Protocol Changes (Deriv FB80 Support)

The source project is located at `MT-DLLS/CustomMt5/CustomMt5.csproj`. The key files modified:

### 1. `Connection.cs`
* **Session License Hook**:
  In `RequestTradeInfo()`, queries the license endpoint (`LoginIdPath = "http://107.161.75.156:6902/session"`) to acquire `loginId`, `loginIdEx`, and `sboxHex` before sending trade initialization.
* **FB80 Two-Flight Handshake**:
  Deriv's edge clusters require a complete two-flight configuration sequence before promoting the socket to a live trading session:
  - **Flight 1**:
    * Packet `105` with sections: `[8, 9, 67225, 67256, 67252, 10, 67226, 7, 67227, 67216, 4252]`
    * Packet `106` (order book initialization, ID `0`)
    * Packet `101` history burst (`cmd 32` and `cmd 33`)
  - **Flight 2**:
    * Second Packet `105` with **section 84** appended
    * Second Packet `106`
    * Second Packet `101` history burst (`cmd 32` and `cmd 33`)
* **Keepalive Ping**:
  Sends `type=10` ping packets every 3 seconds to prevent edge routers from closing idle TCP sockets.

### 2. `CmdHandler.cs` & `AccountLoader.cs`
* **Packet 12 Stream Transition**:
  During the symbol config download (packet 12), brokers like Deriv send interleaved frames (packet 53 news, packet 105 config acks, packet 51 quote subscriptions).
  `CmdHandler` transitions the `AccountLoader` without aborting the stream, allowing user details (`0x25`), open orders (`0x1F`), and deals (`0x24`) to parse into memory without throwing `EndOfStreamException`.

### 3. `ServersDatLoader.cs`, `AccessRecEx.cs`, `AddressRecEx.cs`
* Extended `servers.dat` binary parser to support `ServerInfoEx`, `AccessRecEx`, and `AddressRecEx` records used in newer MT5 terminal builds (Build 6000+).

---

## 3. Companion Bridge & Configuration Changes

In addition to `MT-DLLS/CustomMt5` (`mt5api.dll`), the following repository files were updated to support Deriv direct connections:

* **`MtBridgeService/Program.cs`**:
  * Increased `connectThread.Join` timeout from 15s to 35s to accommodate large broker symbol catalogs (e.g., 270 Deriv symbols) and position synchronization.
  * Removed the post-connect `Unsubscribe(sym)` loop over all catalog symbols (`_mt5.Symbols.Infos.Keys`), preventing gateway flooding that triggered immediate socket disconnects on Deriv; only active position symbols are subscribed.
  * Added defensive null checks around `_mt5.GetOpenedOrders()` and `_mt4.GetOpenedOrders()` during position polling.
* **`configs/mt_direct_accounts.json`**:
  * Configured `JU2-3-B-DERIV80536168` (`80536168`, `13.248.213.130:443`, `auto_connect_start: true`) and `DEMO-DERIV-32501192` (`32501192`, `35.71.178.220:443`, `auto_connect_start: false`).
  * Set `auto_connect_start: false` on legacy test accounts (`DEMO-MT5-52769010`, `DEMO-MT4-1218954455`).
* **`.gitignore`**:
  * Added `MT-DLLS/old/mt5api_*.dll` so automated timestamped backups created by the patch scripts stay untracked.

---

## 4. Workflow for Upstream / Vendor Updates

When receiving an updated `mt5api.dll` from the vendor:
1. Decompile the new DLL to C# (using ILSpy, dnSpy, or `ilspycmd`).
2. Run:
   ```powershell
   python MT-DLLS/Patches/patch_mt5_dll.py --patch-source "D:\Path\To\DecompiledVendorSource"
   ```
3. Copy the patched source tree into `MT-DLLS/CustomMt5/`.
4. Run:
   ```powershell
   python MT-DLLS/Patches/patch_mt5_dll.py
   ```
   *(Pass `--build-number <N>` if the new build requires bumping `CLIENT_BUILD` in `Connection.cs`.)*
5. Test connections via the dashboard or `mt_bridge_client.py`.
