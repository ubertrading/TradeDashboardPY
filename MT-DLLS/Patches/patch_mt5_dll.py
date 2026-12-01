#!/usr/bin/env python3
"""
patch_mt5_dll.py — Automated builder, patcher, and deployer for mt5api.dll and MtBridgeService.

Usage:
    python patch_mt5_dll.py                     # Build CustomMt5, deploy to MT-DLLS, rebuild MtBridgeService, restart service
    python patch_mt5_dll.py --build-number 6360 # Update CLIENT_BUILD in Connection.cs and rebuild
    python patch_mt5_dll.py --patch-source <dir># Apply Deriv/FB80 patches to a newly decompiled vendor source tree
    python patch_mt5_dll.py --check-health      # Check if MtBridgeService is running and responsive
"""

import os
import sys
import shutil
import subprocess
import time
import re
import argparse
import urllib.request
import json
from datetime import datetime

PATCHES_DIR = os.path.dirname(os.path.abspath(__file__))
ROOT_DIR = os.path.abspath(os.path.join(PATCHES_DIR, "..", ".."))
if ROOT_DIR not in sys.path:
    sys.path.insert(0, ROOT_DIR)
MT_DLLS_DIR = os.path.join(ROOT_DIR, "MT-DLLS")
CUSTOM_MT5_DIR = os.path.join(MT_DLLS_DIR, "CustomMt5")
CUSTOM_MT5_CSPROJ = os.path.join(CUSTOM_MT5_DIR, "CustomMt5.csproj")
MT5API_TARGET = os.path.join(MT_DLLS_DIR, "mt5api.dll")
OLD_DLLS_DIR = os.path.join(MT_DLLS_DIR, "old")
MT_BRIDGE_DIR = os.path.join(ROOT_DIR, "MtBridgeService")
MT_BRIDGE_CSPROJ = os.path.join(MT_BRIDGE_DIR, "MtBridgeService.csproj")
BRIDGE_URL = "http://localhost:5090"

# Key patched files that provide Deriv FB80 2-flight handshake and stream fixes
PATCHED_FILES = [
    "Connection.cs",
    "AccountLoader.cs",
    "CmdHandler.cs",
    "MT5API.cs",
    "ServersDatLoader.cs",
    "AccessRecEx.cs",
    "AddressRecEx.cs",
    "InBufAccLoad.cs",
    "ConnectHelper.cs",
    "Subscriber.cs"
]


def log(msg, prefix="[PATCH]"):
    print(f"{prefix} {msg}")


def check_dotnet():
    """Verify that dotnet SDK is available."""
    try:
        res = subprocess.run(["dotnet", "--version"], capture_output=True, text=True, timeout=10)
        if res.returncode == 0:
            log(f"Found .NET SDK: {res.stdout.strip()}")
            return True
    except Exception as e:
        log(f"Error checking dotnet: {e}")
    log("ERROR: .NET SDK (dotnet CLI) not found on PATH. Please install .NET 8 or 9 SDK.")
    return False


def stop_bridge():
    """Terminate running MtBridgeService processes."""
    log("Stopping any running MtBridgeService instances...")
    if sys.platform == "win32":
        try:
            subprocess.run(["taskkill", "/F", "/IM", "MtBridgeService.exe"], capture_output=True, timeout=5)
            time.sleep(1)
        except Exception:
            pass
    log("MtBridgeService stopped.")


def backup_dll():
    """Backup current mt5api.dll to MT-DLLS/old/."""
    if not os.path.exists(MT5API_TARGET):
        return
    os.makedirs(OLD_DLLS_DIR, exist_ok=True)
    timestamp = datetime.now().strftime("%Y%m%d_%H%M%S")
    backup_path = os.path.join(OLD_DLLS_DIR, f"mt5api_{timestamp}.dll")
    shutil.copy2(MT5API_TARGET, backup_path)
    log(f"Backed up current mt5api.dll -> {backup_path}")


def update_build_number(new_build: int):
    """Update CLIENT_BUILD constant in Connection.cs."""
    conn_cs = os.path.join(CUSTOM_MT5_DIR, "Connection.cs")
    if not os.path.exists(conn_cs):
        log(f"ERROR: {conn_cs} not found.")
        return False
    with open(conn_cs, "r", encoding="utf-8") as f:
        content = f.read()

    # Pattern for CLIENT_BUILD (supports e.g. 'internal ulong CLIENT_BUILD = 6207uL;' or 'public const int CLIENT_BUILD = 6207;')
    p1 = r"((?:internal|public|private)\s+(?:static\s+|const\s+)?(?:ulong|uint|int)\s+CLIENT_BUILD\s*=\s*)\d+([uUlL]*;)"
    p2 = r"(public\s+static\s+int\s+CLIENT_BUILD_STATIC\s*=\s*)\d+;"
    content, n1 = re.subn(p1, rf"\g<1>{new_build}\g<2>", content)
    content, n2 = re.subn(p2, rf"\g<1>{new_build};", content)
    if n1 == 0 and n2 == 0:
        log("ERROR: Could not find CLIENT_BUILD declaration in Connection.cs.")
        return False

    with open(conn_cs, "w", encoding="utf-8") as f:
        f.write(content)
    log(f"Updated Connection.cs with CLIENT_BUILD = {new_build}")
    return True


def apply_patches_to_source(source_dir: str):
    """
    Apply key Deriv/FB80 patch files from CustomMt5 to a new decompiled vendor source tree.
    """
    if not os.path.exists(source_dir):
        log(f"ERROR: Source directory '{source_dir}' does not exist.")
        return False
    log(f"Applying patches to new source tree at '{source_dir}'...")
    applied = 0
    for fname in PATCHED_FILES:
        src = os.path.join(CUSTOM_MT5_DIR, fname)
        dst = os.path.join(source_dir, fname)
        if os.path.exists(src):
            shutil.copy2(src, dst)
            log(f"  -> Applied {fname}")
            applied += 1
        else:
            log(f"  WARNING: Patch source {src} not found.")
    log(f"Applied {applied}/{len(PATCHED_FILES)} patch files.")
    return True


def build_custom_mt5():
    """Build CustomMt5 in Release mode and copy output to MT-DLLS/mt5api.dll."""
    log("Building CustomMt5 (Release)...")
    cmd = ["dotnet", "build", CUSTOM_MT5_CSPROJ, "-c", "Release"]
    res = subprocess.run(cmd, capture_output=True, text=True)
    if res.returncode != 0:
        log("ERROR: CustomMt5 build failed!")
        print(res.stderr or res.stdout)
        return False

    built_dll = os.path.join(CUSTOM_MT5_DIR, "bin", "Release", "net8.0", "mt5api.dll")
    if not os.path.exists(built_dll):
        log(f"ERROR: Expected output DLL not found at {built_dll}")
        return False

    backup_dll()
    shutil.copy2(built_dll, MT5API_TARGET)
    dll_size = os.path.getsize(MT5API_TARGET)
    log(f"Successfully deployed new mt5api.dll ({dll_size:,} bytes) to {MT5API_TARGET}")
    return True


def rebuild_bridge_service():
    """Rebuild MtBridgeService in Release mode."""
    log("Rebuilding MtBridgeService (Release)...")
    cmd = ["dotnet", "build", MT_BRIDGE_CSPROJ, "-c", "Release"]
    res = subprocess.run(cmd, capture_output=True, text=True)
    if res.returncode != 0:
        log("ERROR: MtBridgeService build failed!")
        print(res.stderr or res.stdout)
        return False
    log("MtBridgeService built successfully.")
    return True


def start_and_verify_bridge():
    """Start MtBridgeService in background and verify /api/status."""
    log("Starting MtBridgeService and verifying connection...")
    try:
        import mt_bridge_client
        if not mt_bridge_client.ensure_bridge_running():
            log("ERROR: ensure_bridge_running() failed.")
            return False
    except Exception as e:
        log(f"ERROR: Failed to launch via mt_bridge_client: {e}")
        return False

    log("Waiting for MtBridgeService to respond on http://localhost:5090...")
    for _ in range(15):
        time.sleep(1)
        try:
            req = urllib.request.Request(f"{BRIDGE_URL}/api/status")
            with urllib.request.urlopen(req, timeout=2) as resp:
                data = json.loads(resp.read().decode())
                if data.get("status") == "ok":
                    log(f"SUCCESS: MtBridgeService is healthy (version {data.get('version')})")
                    # Trigger config reload
                    config_path = os.path.join(ROOT_DIR, "configs", "mt_direct_accounts.json")
                    req_load = urllib.request.Request(
                        f"{BRIDGE_URL}/api/config/load",
                        data=json.dumps({"Path": config_path}).encode(),
                        headers={"Content-Type": "application/json"}
                    )
                    with urllib.request.urlopen(req_load, timeout=5) as r2:
                        res_data = json.loads(r2.read().decode())
                        log(f"Accounts loaded: {res_data.get('loaded')} accounts from {res_data.get('path')}")
                    return True
        except Exception:
            pass

    log("WARNING: MtBridgeService did not respond within 15 seconds.")
    return False


def main():
    parser = argparse.ArgumentParser(description="Automated MT5 DLL Patcher & Deployer")
    parser.add_argument("--build-number", type=int, help="Update MT5 CLIENT_BUILD constant (e.g. 6230, 6360)")
    parser.add_argument("--patch-source", type=str, help="Apply patch files to a newly decompiled source folder")
    parser.add_argument("--no-restart", action="store_true", help="Do not restart MtBridgeService after building")
    parser.add_argument("--check-health", action="store_true", help="Check live status of MtBridgeService without building")

    args = parser.parse_args()

    if args.check_health:
        try:
            req = urllib.request.Request(f"{BRIDGE_URL}/api/status")
            with urllib.request.urlopen(req, timeout=3) as resp:
                data = json.loads(resp.read().decode())
                print(json.dumps(data, indent=2))
                return
        except Exception as e:
            print(f"Health check failed: {e}")
            sys.exit(1)

    if not check_dotnet():
        sys.exit(1)

    if args.patch_source:
        if not apply_patches_to_source(args.patch_source):
            sys.exit(1)

    if args.build_number:
        if not update_build_number(args.build_number):
            sys.exit(1)

    # Build and deploy
    stop_bridge()
    if not build_custom_mt5():
        sys.exit(1)

    if not rebuild_bridge_service():
        sys.exit(1)

    if not args.no_restart:
        if not start_and_verify_bridge():
            sys.exit(1)

    log("ALL DONE! mt5api.dll patched, deployed, and MtBridgeService verified.")


if __name__ == "__main__":
    main()
