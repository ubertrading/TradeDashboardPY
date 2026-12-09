#!/usr/bin/env python3
"""
mt_bridge_client.py — Python bridge client for MtBridgeService

Replaces pythonnet-based MT4/MT5 Direct connections with HTTP calls
to the standalone C# MtBridgeService. Same interface as
MT4DirectAccount / MT5DirectAccount / MTDirectManager.
"""

import json
import logging
import os
import subprocess
import sys
import threading
import time
import urllib.request
import urllib.error
import urllib.parse

logger = logging.getLogger(__name__)

# Global wakeup event for command loop (similar to MTDirect)
_quote_wakeup = threading.Event()

def _normalize_ticket(t):
    """Handle 32-bit overflow for MT4 tickets."""
    try:
        v = int(t)
        if v < 0:
            v = v + (1 << 32)
        return v
    except (ValueError, TypeError):
        return t

def normalize_mt_config(cfg):
    """Normalize a config dict from mt_direct_accounts.json to lowercase keys."""
    if not isinstance(cfg, dict):
        return {}
    
    # 1. First extract nested Extra if it exists
    extra_dict = {}
    for extra_key in ['Extra', 'extra']:
        if extra_key in cfg and isinstance(cfg[extra_key], dict):
            for k, v in cfg[extra_key].items():
                extra_dict[k.lower()] = v
                
    # 2. Build normalized dictionary from Extra contents first
    normalized = {}
    for k, v in extra_dict.items():
        normalized[k] = v
        
    # 3. Overwrite/add root keys (converted to lowercase)
    for k, v in cfg.items():
        if k not in ('Extra', 'extra'):
            normalized[k.lower()] = v
            
    # 4. Resolve the type correctly (using Platform/Extra first to avoid type: mt4 mangling)
    resolved_type = "mt5"
    for type_source in [cfg.get("Platform"), extra_dict.get("type"), extra_dict.get("platform"), cfg.get("type"), cfg.get("platform")]:
        if type_source:
            resolved_type = str(type_source).lower()
            break
    normalized['type'] = resolved_type
    
    # 5. Ensure standard keys are lowercase and clean
    login_val = None
    for k in ['Login', 'login']:
        if k in cfg:
            login_val = cfg[k]
            break
    if login_val is None:
        for k in ['login']:
            if k in extra_dict:
                login_val = extra_dict[k]
                break
    normalized['login'] = str(login_val) if login_val is not None else ''

    password_val = None
    for k in ['Password', 'password']:
        if k in cfg:
            password_val = cfg[k]
            break
    if password_val is None:
        for k in ['password']:
            if k in extra_dict:
                password_val = extra_dict[k]
                break
    normalized['password'] = str(password_val) if password_val is not None else ''

    server_val = None
    for k in ['Server', 'server']:
        if k in cfg:
            server_val = cfg[k]
            break
    if server_val is None:
        for k in ['server']:
            if k in extra_dict:
                server_val = extra_dict[k]
                break
    normalized['server'] = str(server_val) if server_val is not None else ''

    port_val = None
    for k in ['Port', 'port']:
        if k in cfg:
            port_val = cfg[k]
            break
    if port_val is None:
        for k in ['port']:
            if k in extra_dict:
                port_val = extra_dict[k]
                break
    try:
        normalized['port'] = int(port_val) if port_val is not None else 443
    except (ValueError, TypeError):
        normalized['port'] = 443
        
    # 6. Standardise auto_connect_start
    auto_conn = None
    for k in ['AutoConnect', 'auto_connect_start']:
        if k in cfg:
            auto_conn = cfg[k]
            break
    if auto_conn is None:
        for k in ['auto_connect_start', 'autoconnect']:
            if k in extra_dict:
                auto_conn = extra_dict[k]
                break
    normalized['auto_connect_start'] = bool(auto_conn) if auto_conn is not None else True

    # Clean up any leftover uppercase keys or nested Extra/platform/etc.
    normalized.pop('extra', None)
    normalized.pop('platform', None)
    normalized.pop('id', None)
    normalized.pop('autoconnect', None)
    normalized.pop('lotmultiplier', None)
    
    return normalized


# ─── Configuration ─────────────────────────────────────────────────────────
BRIDGE_URL = os.environ.get("MT_BRIDGE_URL", "http://localhost:5090")
_bridge_dir = os.path.dirname(os.path.abspath(__file__))
BRIDGE_EXE = os.path.join(_bridge_dir, "MtBridgeService", "bin", "Release", "net8.0", "MtBridgeService.exe")

# ─── HTTP Helpers ──────────────────────────────────────────────────────────

def _api(method, path, data=None, timeout=30):
    """Make an HTTP request to the bridge service."""
    url = f"{BRIDGE_URL}{path}"
    body = json.dumps(data).encode() if data else None
    req = urllib.request.Request(url, data=body, method=method)
    req.add_header("Content-Type", "application/json")
    try:
        with urllib.request.urlopen(req, timeout=timeout) as resp:
            return json.loads(resp.read().decode())
    except urllib.error.HTTPError as e:
        try:
            err_body = json.loads(e.read().decode())
        except Exception:
            err_body = {"error": str(e)}
        return err_body
    except urllib.error.URLError as e:
        return {"error": f"Bridge unreachable: {e.reason}"}
    except Exception as e:
        return {"error": str(e)}


def _get(path, timeout=30):
    return _api("GET", path, timeout=timeout)

def _post(path, data=None, timeout=30):
    return _api("POST", path, data=data, timeout=timeout)

def _put(path, data=None, timeout=30):
    return _api("PUT", path, data=data, timeout=timeout)

def _delete(path, timeout=30):
    return _api("DELETE", path, timeout=timeout)


# ─── Bridge Process Management ─────────────────────────────────────────────

_bridge_process = None

def ensure_bridge_running():
    """Start the bridge service if not already running, restarting if outdated."""
    global _bridge_process
    # Check if already running
    try:
        result = _get("/api/status", timeout=2)
        if result.get("status") == "ok":
            if result.get("version") == "2.2-accountinfo":
                logger.info("MtBridgeService already running (version %s)", result.get("version"))
                return True
            else:
                logger.warning("Running MtBridgeService is outdated (version=%s, expected 2.2-accountinfo). Terminating to upgrade...", result.get("version"))

                try:
                    subprocess.run(["taskkill", "/F", "/IM", "MtBridgeService.exe"], capture_output=True, timeout=5)
                    time.sleep(1.5)
                except Exception as e:
                    logger.warning("Could not terminate old MtBridgeService: %s", e)
    except Exception:
        pass

    if not os.path.exists(BRIDGE_EXE):
        logger.error("MtBridgeService not found at %s — run 'dotnet build -c Release' first", BRIDGE_EXE)
        return False

    # Pre-flight: verify ASP.NET Core 8 runtime is present before trying to launch the exe.
    # MtBridgeService.exe is built with Microsoft.NET.Sdk.Web and requires
    # Microsoft.AspNetCore.App 8.x — NOT just the base .NET runtime.
    # Without it the exe crashes instantly with exit code 2147516566
    # (0x80131556, COR_E_EXECUTIONENGINE) with the message "No frameworks were found."
    try:
        _dotnet_check = subprocess.run(
            ["dotnet", "--list-runtimes"],
            capture_output=True, text=True, timeout=5,
        )
        _has_aspnet8 = (
            _dotnet_check.returncode == 0
            and any(
                line.startswith("Microsoft.AspNetCore.App 8.")
                for line in _dotnet_check.stdout.splitlines()
            )
        )
    except Exception:
        _has_aspnet8 = False

    if not _has_aspnet8:
        logger.error(
            "MtBridgeService requires the ASP.NET Core 8 Runtime (Microsoft.AspNetCore.App), "
            "which is NOT installed on this server. The base .NET runtime alone is not enough. "
            "Download ASP.NET Core 8 Runtime: https://aka.ms/dotnet/8.0/aspnetcore-runtime-win-x64.exe — "
            "MtBridgeService will not start until it is installed."
        )
        return False




    logger.info("Starting MtBridgeService from %s (detached daemon)", BRIDGE_EXE)
    log_dir = os.path.join(_bridge_dir, "logs")
    os.makedirs(log_dir, exist_ok=True)
    bridge_log_path = os.path.join(log_dir, "MtBridgeService.log")


    creation_flags = 0
    if sys.platform == "win32":
        creation_flags = (
            getattr(subprocess, "DETACHED_PROCESS", 0x00000008) |
            getattr(subprocess, "CREATE_NEW_PROCESS_GROUP", 0x00000200) |
            getattr(subprocess, "CREATE_NO_WINDOW", 0x08000000)
        )

    try:
        bridge_log_file = open(bridge_log_path, "a", encoding="utf-8")
        # Attempt to spawn with CREATE_BREAKAWAY_FROM_JOB (0x01000000) so MtBridgeService
        # does not inherit any Windows Service / NSSM Job Object. This ensures it continues
        # running in background when the Python dashboard stops or restarts.
        try:
            _bridge_process = subprocess.Popen(
                [BRIDGE_EXE],
                cwd=os.path.dirname(BRIDGE_EXE),
                stdout=bridge_log_file,
                stderr=subprocess.STDOUT,
                stdin=subprocess.DEVNULL,
                creationflags=creation_flags | 0x01000000
            )
        except Exception:
            _bridge_process = subprocess.Popen(
                [BRIDGE_EXE],
                cwd=os.path.dirname(BRIDGE_EXE),
                stdout=bridge_log_file,
                stderr=subprocess.STDOUT,
                stdin=subprocess.DEVNULL,
                creationflags=creation_flags
            )
    except Exception as launch_err:
        logger.error("Failed to spawn MtBridgeService: %s", launch_err)
        return False

    # Wait for it to become ready
    for i in range(15):
        if _bridge_process.poll() is not None:
            logger.error("MtBridgeService exited immediately (code %s) — check %s",
                         _bridge_process.returncode, bridge_log_path)
            _bridge_process = None
            try:
                bridge_log_file.close()
            except Exception:
                pass
            return False
        time.sleep(1)
        try:
            result = _get("/api/status", timeout=2)
            if result.get("status") == "ok":
                logger.info("MtBridgeService started (PID %d) — running detached from dashboard", _bridge_process.pid)
                try:
                    bridge_log_file.close()
                except Exception:
                    pass
                return True
        except Exception:
            pass

    logger.error("MtBridgeService failed to start within 15s — check %s", bridge_log_path)
    try:
        bridge_log_file.close()
    except Exception:
        pass
    return False


def stop_bridge():
    """Stop the bridge service subprocess."""
    global _bridge_process
    if _bridge_process:
        _bridge_process.terminate()
        _bridge_process.wait(timeout=5)
        _bridge_process = None


# ═══════════════════════════════════════════════════════════════════════════
# MtBridgeAccount — drop-in replacement for MT4DirectAccount/MT5DirectAccount
# ═══════════════════════════════════════════════════════════════════════════

class MtBridgeAccount:
    """
    Bridge account that forwards all calls to MtBridgeService via HTTP.
    Same interface as MT4DirectAccount / MT5DirectAccount.
    """

    def __init__(self, account_id, config, dashboard_data):
        self.account_id = str(account_id)
        self.config = normalize_mt_config(config)
        self.dd = dashboard_data
        self._connected = False
        self._running = False
        self._last_error = None
        self._heartbeat_thread = None
        self._reconnect_attempt = 0
        self._reconnect_delay = 5
        self._empty_reads = 0
        self._desync_stable_count = 0   # consecutive polls with same eq-bal gap
        self._desync_stable_delta = 0.0  # last observed gap
        self._partial_read_count = 0

    @property
    def connected(self):
        return self._connected

    @property
    def label(self):
        return self.config.get("label", "")

    @label.setter
    def label(self, value):
        self.config["label"] = value

    @property
    def conn_type(self):
        t = self.config.get("type", self.config.get("platform", "mt5")).lower()
        # Normalise to canonical 'mt4_direct' / 'mt5_direct' — same as mt_direct_connector
        if t in ("mt5", "mt5_direct"):
            return "mt5_direct"
        return "mt4_direct"

    def start(self):
        """Connect to broker via bridge service. Returns True/False."""
        # Register account with bridge
        cfg = {
            "id": self.account_id,
            "platform": self.config.get("type", self.config.get("platform", "mt5")),
            "login": int(self.config.get("login", 0)),
            "password": str(self.config.get("password", "")),
            "server": str(self.config.get("server", "")),
            "port": int(self.config.get("port", 443)),
            "label": self.label,
        }

        # Add account (may already exist)
        _post("/api/accounts", cfg)

        # Connect
        result = _post(f"/api/accounts/{self.account_id}/connect", timeout=45)
        if result.get("connected"):
            self._connected = True
            self._last_error = None
            self._running = True
            self._start_heartbeat()
            self._push_account_info()
            self._push_positions()
            return True
        else:
            self._last_error = result.get("error", "Unknown error")
            logger.error("[%s] Bridge connect failed: %s", self.account_id, self._last_error)
            return False

    def _set_disconnected_state(self):
        """Mark account as disconnected in ea_account_info and flag positions as unknown."""
        self._connected = False
        try:
            info = self.dd.get("ea_account_info", {}).get(self.account_id)
            if info:
                info["connected"] = False
                info["online"] = False
                info["positions_unknown"] = True
            self.dd.get("ea_heartbeats", {}).pop(self.account_id, None)
        except Exception:
            pass

    def stop(self):
        """Disconnect from broker."""
        self._running = False
        self._set_disconnected_state()
        _post(f"/api/accounts/{self.account_id}/disconnect")

    def _start_heartbeat(self):
        if self._heartbeat_thread and self._heartbeat_thread.is_alive():
            return
        self._running = True
        self._heartbeat_thread = threading.Thread(
            target=self._heartbeat_loop, daemon=True,
            name=f"BridgeHB-{self.account_id}")
        self._heartbeat_thread.start()

    def _heartbeat_loop(self):
        """Periodically sync account info and positions from bridge."""
        while self._running:
            try:
                info = _get(f"/api/accounts/{self.account_id}/info", timeout=10)
                if info and "error" not in info:
                    self._connected = info.get("connected", False)
                    self._last_error = info.get("last_error")
                    if self._connected:
                        self._push_account_info(info)
                        self._push_positions()
                        self._reconnect_attempt = 0
                        self._reconnect_delay = 5
                        _quote_wakeup.set()  # Wake command loop immediately
                    else:
                        # Not connected yet (async stagger still in progress or
                        # reconnecting) — do NOT write positions so stale data
                        # from a previous session is never injected.
                        self._set_disconnected_state()
                        logger.debug("[%s] Bridge heartbeat: account not connected, skipping position push",
                                     self.account_id)
                else:
                    self._set_disconnected_state()
            except Exception as e:
                logger.error("[%s] Bridge heartbeat error: %s", self.account_id, e)
                self._set_disconnected_state()

            # Sleep between heartbeats (1.5s when connected, 5.0s when disconnected to prevent HTTP flooding)
            sleep_sec = 1.5 if self._connected else 5.0
            steps = int(sleep_sec / 0.25)
            for _ in range(steps):
                if not self._running:
                    break
                time.sleep(0.25)

    def _push_account_info(self, info=None):
        """Push account data into ea_account_info."""
        if info is None:
            info = _get(f"/api/accounts/{self.account_id}/info", timeout=10)
        if not info or "error" in info:
            return

        dd = self.dd
        aid = self.account_id

        if aid not in dd.get("ea_account_info", {}):
            dd.setdefault("ea_account_info", {})[aid] = {}

        acct = dd["ea_account_info"][aid]
        credit = info.get("credit", 0.0)
        acct["balance"] = info.get("balance", 0)
        acct["credit"] = credit           # persist so desync guard can read it
        acct["equity"] = info.get("equity", 0) - credit
        acct["margin"] = info.get("margin", 0)
        acct["free_margin"] = info.get("free_margin", 0)
        acct["profit"] = info.get("profit", 0)
        
        # Safely compute fallback PNL (avoid 0 - 112000 = -112000 glitches)
        eq = info.get("equity", 0)
        bal = info.get("balance", 0)
        if eq > 0 and bal > 0:
            acct["total_pnl"] = round(eq - bal - credit, 2)
        else:
            acct["total_pnl"] = round(acct["profit"], 2)
            
        acct["leverage"] = info.get("leverage", 0)
        cur = self.config.get("account_currency") or info.get("account_currency") or info.get("currency")
        if cur:
            acct["account_currency"] = str(cur).strip().upper()
        acct["mt_direct"] = True
        acct["conn_type"] = self.conn_type
        acct["direct_mode"] = True
        acct["connected"] = info.get("connected", False)
        if acct["connected"]:
            acct["online"] = True
        acct["last_update"] = time.time()

        # Statement identity fields
        login_val = info.get("login") or self.config.get("login")
        if login_val:
            acct["login"] = str(login_val).strip()
        srv = info.get("server") or self.config.get("server")
        if srv:
            acct["server"] = str(srv).strip()
        comp = info.get("company") or self.config.get("company") or self.config.get("broker")
        if comp:
            acct["company"] = str(comp).strip()
            acct["broker"] = str(comp).strip()
        owner = info.get("account_name") or self.config.get("account_name") or self.config.get("name")
        if owner:
            acct["account_name"] = str(owner).strip()
            acct["name"] = str(owner).strip()

    @staticmethod
    def _parse_open_time(ot_str):
        """Parse an open_time string into a Unix epoch float, or None."""
        if not ot_str:
            return None
        from datetime import datetime, timedelta
        import re
        try:
            from zoneinfo import ZoneInfo
            NY_TZ = ZoneInfo("America/New_York")
        except ImportError:
            import pytz
            NY_TZ = pytz.timezone("America/New_York")

        cleaned = str(ot_str).strip()
        has_tz = False
        if cleaned.endswith('Z') or re.search(r'[+-]\d{2}:\d{2}$', cleaned):
            has_tz = True

        if cleaned.endswith('Z'):
            cleaned = cleaned[:-1] + '+00:00'

        try:
            dt = datetime.fromisoformat(cleaned)
            if dt.tzinfo is not None and dt.tzinfo.utcoffset(dt) is not None:
                return dt.timestamp()
            else:
                dt_ny = dt - timedelta(hours=7)
                dt_ny = dt_ny.replace(tzinfo=NY_TZ)
                return dt_ny.timestamp()
        except Exception:
            pass

        s = re.sub(r'[+-]\d{2}:\d{2}$', '', cleaned)
        s = re.sub(r'\.\d+', '', s)
        for fmt in ("%Y-%m-%d %H:%M:%S", "%m/%d/%Y %I:%M:%S %p",
                    "%Y.%m.%d %H:%M:%S", "%Y.%m.%d %H:%M",
                    "%Y/%m/%d %H:%M:%S"):
            try:
                dt = datetime.strptime(s, fmt)
                dt_ny = dt - timedelta(hours=7)
                dt_ny = dt_ny.replace(tzinfo=NY_TZ)
                return dt_ny.timestamp()
            except (ValueError, TypeError):
                continue
        return None

    def _confirm_closed_tickets(self, prev_tickets):
        """Query recent deal/position history to verify if previously open tickets were closed on broker."""
        if not prev_tickets:
            return False
        try:
            now_ts = int(time.time())
            # Pad +24h ahead for broker server timezones ahead of UTC (e.g. UTC+2/UTC+3)
            # and look back 24h so closes aren't missed if >5 minutes have elapsed.
            from_ts = now_ts - 86400
            to_ts = now_ts + 86400
            url = f"/api/accounts/{self.account_id}/history?from={from_ts}&to={to_ts}"
            res = _get(url, timeout=5)
            if not res or not isinstance(res, dict):
                return False

            closed_tickets = set()

            def _add_ticket(val):
                if not val:
                    return
                closed_tickets.add(val)
                s = str(val)
                closed_tickets.add(s)
                if s.isdigit():
                    closed_tickets.add(int(s))
                norm = _normalize_ticket(val)
                if norm:
                    closed_tickets.add(norm)
                    closed_tickets.add(str(norm))

            # MT5 history returns closed positions under "positions" (ticket == position ID).
            for p in (res.get("positions") or []):
                if not isinstance(p, dict):
                    continue
                ptype = str(p.get("type", "")).lower()
                if not p.get("symbol") and ptype not in ("buy", "sell"):
                    continue
                for k in ("ticket", "ticket_id", "id", "position", "position_id"):
                    _add_ticket(p.get(k))

            # MT4 history returns closed orders under "deals" (ticket == order ticket).
            # MT5 history returns execution deals under "deals" where "position" is the position ID;
            # ignore opening ("in") deals so newly opened positions aren't mistaken for closures.
            for d in (res.get("deals") or res.get("closed_orders") or []):
                if not isinstance(d, dict):
                    continue
                if str(d.get("direction", "")).lower() == "in":
                    continue
                for k in ("position", "position_id", "ticket", "ticket_id", "id", "order"):
                    _add_ticket(d.get(k))

            for t in prev_tickets:
                norm_t = _normalize_ticket(t)
                if (
                    t in closed_tickets
                    or str(t) in closed_tickets
                    or (str(t).isdigit() and int(t) in closed_tickets)
                    or norm_t in closed_tickets
                    or str(norm_t) in closed_tickets
                ):
                    logger.info("[%s] _confirm_closed_tickets: confirmed ticket %s closed in deal history!", self.account_id, t)
                    return True
        except Exception as e:
            logger.debug("[%s] Error checking closed tickets history: %s", self.account_id, e)
        return False

    def _push_positions(self):
        """Push open positions into ea_account_info."""
        if not self._connected:
            return
        positions = _get(f"/api/accounts/{self.account_id}/positions", timeout=10)
        if positions is None or isinstance(positions, dict) and "error" in positions:
            return
        history_confirmed_zero = None
        # If the bridge returns an empty list but reports not connected, this is
        # likely the stagger window before the live handshake completes.  Skip
        # writing so stale positions from a previous session are not overwritten
        # with an empty dict (which would then look like "no positions" briefly
        # before the real data arrives — or worse, old positions if the bridge
        # wasn't restarted and still has its own stale in-memory cache).
        if isinstance(positions, list) and len(positions) == 0:
            if not self._connected:
                logger.debug("[%s] _push_positions: skipping empty list while not connected",
                             self.account_id)
                return
            
            # Debounce zero-position reads over 3 polls (1.5s).
            # If the account previously had positions, check deal history first to immediately confirm,
            # or require 3 consecutive zero reads to confirm a total account closure.
            info = self.dd.get("ea_account_info", {}).get(self.account_id, {})
            prev_count = info.get("open_count", 0)
            prev_tickets = info.get("open_tickets", [])
            if prev_count > 0:
                if prev_tickets:
                    history_confirmed_zero = self._confirm_closed_tickets(prev_tickets)
                else:
                    history_confirmed_zero = False
                if history_confirmed_zero:
                    logger.info("[%s] _push_positions: closed ticket confirmed in deal history — immediately confirming zero positions!", self.account_id)
                    self._empty_reads = 3
                else:
                    self._empty_reads += 1

                if self._empty_reads < 3:
                    logger.info("[%s] _push_positions: debouncing empty positions array (%d/3) to prevent restart glitch.", self.account_id, self._empty_reads)
                    return
            else:
                self._empty_reads = 3 # Already confirmed empty or never had positions

            # Only enforce the equity vs balance desync check if empty_reads < 3 (i.e. not yet confirmed zero)
            # Once 3 consecutive zero reads are confirmed, we know positions are truly 0 regardless of equity/balance gap.
            if self._empty_reads < 3:
                _STABLE_THRESH = 120
                eq  = info.get("equity", 0)
                bal = info.get("balance", 0)
                inferred_credit = info.get("inferred_credit", 0.0)
                net_eq = eq - inferred_credit
                if eq > 0 and bal > 0 and abs(net_eq - bal) > 1.0:
                    delta = round(eq - bal, 2)
                    if abs(delta - self._desync_stable_delta) < 1.0:
                        self._desync_stable_count += 1
                    else:
                        self._desync_stable_count = 1
                        self._desync_stable_delta = delta

                    if self._desync_stable_count >= _STABLE_THRESH:
                        if abs(info.get("inferred_credit", 0.0) - delta) > 1.0:
                            logger.info(
                                "[%s] _push_positions: stable equity-balance gap detected "
                                "(%.2f for %d polls) — treating as broker credit. "
                                "Storing as inferred_credit and resuming normal operation.",
                                self.account_id, delta, self._desync_stable_count
                            )
                            info["inferred_credit"] = delta
                        info["_positions_desync"] = False
                    else:
                        if self._desync_stable_count % 10 == 1:
                            credit_stored = info.get("credit", 0)
                            logger.warning(
                                "[%s] _push_positions: rejecting empty positions array — "
                                "equity (%.2f) != balance (%.2f) + credit (%.2f) "
                                "[inferred_credit=%.2f, stable_count=%d/%d]. "
                                "Broker is likely still syncing.",
                                self.account_id, eq, bal, credit_stored,
                                inferred_credit, self._desync_stable_count, _STABLE_THRESH
                            )
                        info["_positions_desync"] = True
                        return
                else:
                    self._desync_stable_count = 0
                    self._desync_stable_delta = 0.0
        else:
            self._empty_reads = 0

        dd = self.dd
        aid = self.account_id

        if aid not in dd.get("ea_account_info", {}):
            dd.setdefault("ea_account_info", {})[aid] = {}

        acct = dd["ea_account_info"][aid]
        acct["_positions_desync"] = False
        pos_dict = {}
        total_swap = 0.0
        tickets = []
        pos_details = []
        _lbi = {}  # lots_by_instrument: symbol -> {"buy": x, "sell": y}
        if positions and not getattr(self, '_bridge_pos_logged', False):
            self._bridge_pos_logged = True
            logger.warning("[%s] Bridge positions count: %d active positions", self.account_id, len(positions))

        for p in positions:
            side = p.get("side", "").lower()
            # Filter out pending limit/stop orders (we only want active market positions)
            if side not in ("buy", "sell", "0", "1", "op_buy", "op_sell", "position_type_buy", "position_type_sell"):
                continue
                
            ticket = p.get("ticket", 0)
            symbol = p.get("symbol", "")
            lots = p.get("lots", 0)
            open_time_str = p.get("open_time", p.get("openTime", ""))
            open_epoch = self._parse_open_time(open_time_str)

            pos_dict[ticket] = {
                "symbol": symbol,
                "type": 0 if side == "buy" else 1,
                "lots": lots,
                "open_price": p.get("open_price", p.get("openPrice", 0)),
                "open_time": open_time_str,
                "profit": p.get("profit", 0),
                "swap": p.get("swap", 0),
                "comment": p.get("comment", ""),
                "tp": float(p.get("tp", p.get("take_profit", p.get("TakeProfit", 0)))),
                "sl": float(p.get("sl", p.get("stop_loss", p.get("StopLoss", 0)))),
            }
            total_swap += p.get("swap", 0)
            tickets.append(ticket)

            # Position details for cycle age tracking
            pos_details.append({
                "ticket": ticket,
                "symbol": symbol,
                "comment": p.get("comment", ""),
                "open_epoch": open_epoch,
                "lots": float(lots or 0.0),
                "open_price": float(p.get("open_price", p.get("openPrice", 0)) or 0.0),
                "swap": float(p.get("swap", 0.0) or 0.0),
            })

            # Per-instrument lots breakdown
            sym_key = symbol.upper() if symbol else "Unknown"
            if sym_key not in _lbi:
                _lbi[sym_key] = {"buy": 0, "sell": 0}
            if side == "buy":
                _lbi[sym_key]["buy"] = round(_lbi[sym_key]["buy"] + lots, 2)
            else:
                _lbi[sym_key]["sell"] = round(_lbi[sym_key]["sell"] + lots, 2)

        # ── PARTIAL-READ DROP GUARD ───────────────────────────────────────
        # Detect when the bridge returns a suspiciously smaller position
        # list than previously known. This happens during MT4/MT5 terminal restart/reset
        # or async packet updates where positions are partially read.
        prev_tickets = acct.get("open_tickets")
        if prev_tickets and len(prev_tickets) > 4:
            drop_count = len(prev_tickets) - len(tickets)
            drop_ratio = drop_count / len(prev_tickets)
            if drop_ratio > 0.15:
                # If current read is 0 positions, require deal history confirmation (or 10 consecutive zero polls)
                if len(tickets) == 0:
                    confirmed = (
                        history_confirmed_zero
                        if history_confirmed_zero is not None
                        else self._confirm_closed_tickets(prev_tickets)
                    )
                    if confirmed:
                        logger.info("[%s] _push_positions (bridge): zero positions confirmed via deal history — bypassing drop guard", self.account_id)
                    else:
                        self._partial_read_count += 1
                        if self._partial_read_count < 10:
                            logger.warning(
                                "[%s] _push_positions (bridge): zero positions without deal history confirmation — "
                                "holding drop guard (poll %d/10) to prevent false liquidation.",
                                self.account_id, self._partial_read_count
                            )
                            return
                        logger.info(
                            "[%s] _push_positions (bridge): zero positions persisted over 10 polls without deal history confirmation — accepting 0 positions.",
                            self.account_id
                        )
                else:
                    self._partial_read_count += 1
                    if self._partial_read_count < 10:
                        logger.warning(
                            "[%s] _push_positions (bridge): PARTIAL-READ DROP GUARD triggered — "
                            "prev=%d tickets, now=%d tickets (drop=%.0f%%, poll %d/10). "
                            "Skipping open_tickets update to prevent false cascade.",
                            self.account_id, len(prev_tickets), len(tickets), drop_ratio * 100, self._partial_read_count
                        )
                        return
                    logger.info("[%s] _push_positions (bridge): position drop > 15%% confirmed over 10 polls — updating open_tickets to %d",
                                self.account_id, len(tickets))

        self._partial_read_count = 0

        acct["positions"] = pos_dict
        acct["open_count"] = len(pos_dict)
        acct["total_swap"] = round(total_swap, 2)
        acct["total_pnl"] = round(
            sum(p.get("profit", 0) + p.get("swap", 0)
                for p in pos_dict.values()), 2)
        # Signed lots: buy = positive, sell = negative (matches direct connector)
        acct["total_lots"] = round(
            sum(p["lots"] if p.get("type") == 0 else -p["lots"]
                for p in pos_dict.values()), 2)
        acct["open_tickets"] = tickets
        acct["position_details"] = pos_details
        acct["lots_by_instrument"] = _lbi

        # Per-instrument swap breakdown
        _sbi = {}
        for p in pos_dict.values():
            sym = p.get("symbol", "")
            sym_key = sym.upper() if sym else "Unknown"
            swap_val = p.get("swap", 0.0)
            _sbi[sym_key] = round(_sbi.get(sym_key, 0.0) + swap_val, 2)
        acct["swap_by_instrument"] = _sbi

        acct["positions_unknown"] = False
        acct["online"] = True
        acct["last_update"] = time.time()

        # Sync imported session filled count with the broker-confirmed position count.
        # This mirrors the same logic in the EA heartbeat route (trade_dashboard.py) which
        # only runs for EA poll-mode accounts. Bridge accounts bypass that route, so we
        # must do the sync here after every successful position push.
        # Skip during cycling/closing/opening — mid-execution the broker async delivery
        # can lag behind fill callbacks, causing a false rollback of the filled count.
        #
        # Guard this entire section with the dashboard lock: we iterate sessions_dict
        # while Flask request handlers may concurrently add/remove sessions under the
        # same lock, which caused intermittent RuntimeError (dict changed during iteration)
        # and the resulting GIL contention contributed to watchdog HTTP timeouts.
        # save_sessions() (file I/O) is called outside the lock to avoid holding it
        # during a disk write.
        _needs_save = False
        with dd["lock"]:
            sessions_dict = dd.get("sessions", {})
            for _sid, _sess in list(sessions_dict.items()):
                if not _sess.get("imported"):
                    continue
                if aid not in _sess.get("sides", {}):
                    continue
                sess_action = _sess.get("action", "")
                # Skip when the session is actively opening, cycling, or closing.
                # During "open" the broker count can lag behind fill callbacks by 1-2 polls
                # (500ms each) causing this sync to decrease filled and retrigger extra orders.
                if sess_action in ("open", "close", "close_limit") or sess_action.startswith("cycle_"):
                    continue

                # Exclude tickets that are already claimed by OTHER sessions for this account
                other_claimed_tickets = set()
                for other_sid, other_sess in sessions_dict.items():
                    if other_sid == _sid:
                        continue
                    other_closed = set(
                        str(cf.get("ticket")) for cf in other_sess.get("close_fills", [])
                        if cf.get("account") == aid and cf.get("ticket") is not None
                    )
                    for f in other_sess.get("fills", []):
                        if f.get("account") == aid and f.get("ticket") is not None:
                            norm_t = str(f.get("ticket"))
                            if norm_t not in other_closed:
                                other_claimed_tickets.add(norm_t)

                # Count only positions that match this session's pair, match expected lot size,
                # and are NOT already claimed by another session on this account.
                sess_pair = (_sess.get("sides", {}).get(aid, {}).get("pair") or _sess.get("pair", "")).upper().strip()
                sess_lot_size = float(_sess.get("sides", {}).get(aid, {}).get("lot_size") or _sess.get("lot_size") or 0.0)

                matching_positions = []
                for tk, p in pos_dict.items():
                    if str(tk) in other_claimed_tickets:
                        continue
                    sym = (p.get("symbol", "") or "").upper().strip()
                    if sess_pair:
                        if not (sym.startswith(sess_pair) or sess_pair.startswith(sym)):
                            continue
                    if sess_lot_size > 0:
                        p_lots = float(p.get("lots", 0.0) or 0.0)
                        already_in_session = any(_normalize_ticket(f.get("ticket")) == _normalize_ticket(tk) for f in _sess.get("fills", []) if f.get("account") == aid)
                        if not already_in_session and p_lots > 0 and abs(p_lots - sess_lot_size) > 0.0001:
                            continue
                    matching_positions.append(tk)

                ea_pos = len(matching_positions)
                # Never let auto-sync exceed total_positions for imported sessions
                sess_total = _sess.get("total_positions")
                if sess_total is not None and sess_total > 0:
                    ea_pos = min(ea_pos, int(sess_total))

                old_filled = _sess.get("filled", {}).get(aid, 0)
                if ea_pos == old_filled:
                    continue
                # Safety: never decrease the filled count via auto-sync.
                # A decrease means the broker hasn't fully propagated the new position yet.
                # Only upward corrections (recovering from a missed fill callback) are safe.
                if ea_pos < old_filled:
                    logger.debug("[%s] Bridge auto-sync sid=%s: suppressing downward correction %d -> %d (broker lag)",
                                 aid, _sid[:8], old_filled, ea_pos)
                    continue
                logger.info("[%s] Bridge auto-sync sid=%s: filled %d -> %d (broker confirmed, pair=%s)", aid, _sid[:8], old_filled, ea_pos, sess_pair)
                _sess.setdefault("filled", {})[aid] = ea_pos
                _needs_save = True

        # save_sessions() does file I/O — call it outside the lock to avoid holding
        # the dashboard lock during a disk write.
        if _needs_save:
            save_fn = dd.get("save_sessions")
            if save_fn:
                save_fn()

    def get_positions_for_import(self, pair_filter="", comment_filter=""):
        """Get open positions in import-compatible format.
        Pair is filtered at the bridge level; comment filtering is handled in Python
        to support comma-separated lists, <blank>, and trailing commas.
        """
        params = []
        if pair_filter:
            params.append(f"pair={urllib.parse.quote(str(pair_filter))}")
        qs = "&".join(params)
        path = f"/api/accounts/{self.account_id}/import"
        if qs:
            path += f"?{qs}"
        res = _get(path, timeout=10)
        if isinstance(res, list):
            return res
        if isinstance(res, dict) and "error" in res:
            logger.error("[%s] Bridge import error: %s", self.account_id, res["error"])
        return []

    def get_deal_history(self, from_ts, to_ts, fee_keywords=None, exclude_balance=True, timeout=30, **kwargs):
        """Get deal history PnL totals.

        Filters deals by ``comment_filters`` if provided.
        """
        eb = "true" if exclude_balance else "false"
        url = f"/api/accounts/{self.account_id}/history?from={int(from_ts)}&to={int(to_ts)}&exclude_balance={eb}"
        if fee_keywords:
            kw_str = ",".join(fee_keywords) if isinstance(fee_keywords, (list, tuple)) else str(fee_keywords)
            if kw_str.strip():
                url += f"&fee_keywords={urllib.parse.quote(kw_str)}"
        result = _get(url, timeout=timeout)
        if result and "error" in result:
            if "404" in str(result['error']):
                logger.warning(f"[{self.account_id}] Bridge returned 404 for deal history (not connected?)")
            else:
                logger.error(f"Bridge returned error: {result['error']}")
            return None
        if result:
            comment_filters_raw = kwargs.get("comment_filters", [])
            if isinstance(comment_filters_raw, str):
                comment_filters = [c.strip() for c in comment_filters_raw.split(",") if c.strip()]
            elif isinstance(comment_filters_raw, (list, tuple)):
                comment_filters = [str(c).strip() for c in comment_filters_raw if str(c).strip()]
            else:
                comment_filters = []

            # MT5 reports closed positions in "positions" (where comments are preserved)
            # and individual execution fills in "deals" (where exit deals have empty comments).
            # MT4 reports closed orders in "deals".
            use_positions = bool(result.get("positions"))
            records = result.get("positions") if use_positions else result.get("deals", [])
            if comment_filters and records:
                filtered_records = []
                pnl = 0.0
                swap = 0.0
                fees = 0.0
                by_sym = {}
                for r in records:
                    comm = str(r.get("comment") or "")
                    if any(cf in comm for cf in comment_filters):
                        filtered_records.append(r)
                        dp = float(r.get("profit", 0) or 0)
                        ds = float(r.get("swap", 0) or 0)
                        df = float(r.get("commission", 0) or 0) + float(r.get("fee", 0) or 0)
                        pnl += dp
                        swap += ds
                        fees += df
                        sym = str(r.get("symbol") or "UNKNOWN")
                        if sym not in by_sym:
                            by_sym[sym] = {"pnl": 0.0, "swap": 0.0, "fees": 0.0, "count": 0, "lots": 0.0}
                        by_sym[sym]["pnl"] += dp
                        by_sym[sym]["swap"] += ds
                        by_sym[sym]["fees"] += df
                        by_sym[sym]["count"] += 1
                        by_sym[sym]["lots"] += float(r.get("lots", 0) or 0)
                if use_positions:
                    result["positions"] = filtered_records
                else:
                    result["deals"] = filtered_records
                result["pnl"] = round(pnl, 2)
                result["swap"] = round(swap, 2)
                result["fees"] = round(fees, 2)
                result["deal_count"] = len(filtered_records)
                result["by_symbol"] = by_sym
                logger.info(f"[{self.account_id}] Applied comment_filters={comment_filters} on {'positions' if use_positions else 'deals'}: {len(filtered_records)}/{len(records)} matched, pnl={result['pnl']}, swap={result['swap']}, fees={result['fees']}")
            # Post-process by_symbol: bridge returns deal 'count' per symbol.
            # Use net PnL (pnl + swap + fees) so per-pair figures match the parent report's Net PnL.
            # hedge_lots = count / 2  (1 buy deal + 1 sell deal = 1 hedge lot)
            by_sym = result.get("by_symbol")
            if isinstance(by_sym, dict):
                for sym, sv in by_sym.items():
                    if not isinstance(sv, dict):
                        continue
                    count    = sv.get("count", 0) or 0
                    gross    = float(sv.get("pnl",  0) or 0)
                    swap     = float(sv.get("swap", 0) or 0)
                    fees     = float(sv.get("fees", 0) or 0)
                    net      = gross + swap + fees          # true net per pair
                    hedge_lots = round(count / 2.0, 2)
                    sv["net_pnl"]    = round(net, 2)       # net field — do NOT overwrite pnl (avoids double-count in aggregation)
                    sv["hedge_lots"] = hedge_lots
                    sv["pnl_per_lot"] = round(net / hedge_lots, 2) if hedge_lots > 0 else 0.0
            return result
        return None

    def get_symbol_info(self, symbol, force_fresh=False):
        """Get bid/ask/spread for a symbol.
        force_fresh: if True, bypass the local cache and always hit the bridge HTTP API.
        Used by get_quote_direct() so DIFF calculations get live prices."""
        if not getattr(self, '_connected', False):
            return None
        now = time.time()
        if not hasattr(self, '_quote_cache'):
            self._quote_cache = {}
        if not force_fresh:
            cached = self._quote_cache.get(symbol)
            if cached and (now - cached.get("ts", 0)) < 2.5:
                return cached.get("data")

        encoded = urllib.parse.quote(symbol, safe='')
        result = _get(f"/api/accounts/{self.account_id}/quote/{encoded}", timeout=2)
        if result and "error" in result:
            err_str = str(result.get('error', ''))
            # Suppress high-severity error logs for expected transient states during quote polling (404, timeouts, or disconnected bridge)
            if not any(k in err_str.lower() for k in ("404", "timed out", "unreachable", "not connected")):
                logger.warning(f"[{self.account_id}] Bridge quote error for {symbol}: {err_str}")
            self._quote_cache[symbol] = {"data": None, "ts": now}
            return None
        if result:
            self._quote_cache[symbol] = {"data": result, "ts": now}
            return result
        self._quote_cache[symbol] = {"data": None, "ts": now}
        return None

    def get_quote_direct(self, symbol):
        """Get live bid/ask — always fetches fresh from bridge (bypasses cache)."""
        return self.get_symbol_info(symbol, force_fresh=True)

    def get_swap_rates(self, symbols):
        """Get swap rates for symbols."""
        sym_str = ",".join(symbols) if isinstance(symbols, (list, tuple)) else str(symbols)
        result = _get(f"/api/accounts/{self.account_id}/swaps?symbols={sym_str}", timeout=10)
        if result and "error" in result:
            if "404" in str(result['error']):
                logger.warning(f"[{self.account_id}] Bridge returned 404 for swap rates (not connected?)")
            else:
                logger.error(f"Bridge returned error: {result['error']}")
            return {}
        if result:
            return result
        return {}

    def _get_open_orders(self):
        """Get open positions from bridge in the expected dict format."""
        try:
            positions = _get(f"/api/accounts/{self.account_id}/positions", timeout=10)
            if not positions or not isinstance(positions, list):
                return []
            result = []
            for p in positions:
                result.append({
                    'Ticket': int(p.get("ticket", p.get("Ticket", 0))),
                    'Symbol': str(p.get("symbol", p.get("Symbol", ""))),
                    'Type': str(p.get("side", p.get("Side", ""))),
                    'Lots': float(p.get("lots", p.get("Lots", 0))),
                    'Comment': str(p.get("comment", p.get("Comment", ""))),
                    'OpenPrice': float(p.get("open_price", p.get("openPrice", p.get("OpenPrice", 0)))),
                    'OpenTime': str(p.get("open_time", p.get("openTime", p.get("OpenTime", "")))),
                    'Profit': float(p.get("profit", p.get("Profit", 0))),
                    'Swap': float(p.get("swap", p.get("Swap", 0))),
                    'TakeProfit': float(p.get("tp", p.get("take_profit", p.get("TakeProfit", 0)))),
                    'StopLoss': float(p.get("sl", p.get("stop_loss", p.get("StopLoss", 0)))),
                })
            return result
        except Exception as e:
            logger.error("[%s] Bridge _get_open_orders error: %s", self.account_id, e)
            return []

    def _report_result(self, session_id, status, ticket, detail="", fill_price=0, quote_price=0, lots=0):
        """Report trade result back to dashboard."""
        try:
            report_fn = self.dd.get("report_trade_result")
            if report_fn:
                report_fn({
                    "session_id": session_id,
                    "account": self.account_id,
                    "status": status,
                    "ticket": _normalize_ticket(ticket) if ticket else 0,
                    "spread": 0,
                    "detail": detail,
                    "fill_price": fill_price,
                    "quote_price": quote_price,
                    "lots": float(lots) if lots else 0,
                })
        except Exception as e:
            logger.error("[%s] Bridge report result error: %s", self.account_id, e)

    def send_market_order(self, symbol, side, lots, session_id="", comment=""):
        """Send a market order. Returns (success, ticket, price)."""
        data = {
            "symbol": symbol,
            "side": side,
            "lots": lots,
            "sessionId": session_id,
            "comment": comment
        }
        result = _post(f"/api/accounts/{self.account_id}/order", data, timeout=120)
        if result and result.get("success"):
            ticket = result.get("ticket", 0)
            price = result.get("open_price", 0)
            quote_price = result.get("quote_price", 0)
            self._report_result(session_id, "filled", ticket, fill_price=price, quote_price=quote_price, lots=lots)
            return (True, ticket, price)
        else:
            detail = result.get("error", "Unknown error") if result else "Connection failed"
            self._report_result(session_id, "error", 0, detail=detail)
            return (False, 0, 0)

    def close_position(self, ticket, symbol, side, lots, session_id="", comment=""):
        """Close a position by ticket. Returns (success, ticket, close_price)."""
        data = {
            "ticket": ticket,
            "symbol": symbol,
            "side": side,
            "lots": lots,
            "sessionId": session_id,
            "comment": comment
        }
        result = _post(f"/api/accounts/{self.account_id}/close", data, timeout=120)
        if result and result.get("success"):
            close_ticket = result.get("ticket", 0)
            price = result.get("close_price", 0)
            quote_price = result.get("quote_price", 0)
            
            # Determine rollback status
            status = "closed"
            if session_id:
                sessions_dict = self.dd.get("sessions", {})
                session = sessions_dict.get(session_id)
                if session and session.get("rollback_needed", {}).get(self.account_id, 0) > 0:
                    status = "rollback_closed"
            
            self._report_result(session_id, status, close_ticket, fill_price=price, quote_price=quote_price, lots=lots)
            return (True, close_ticket, price)
        else:
            detail = result.get("error", "Unknown error") if result else "Connection failed"
            self._report_result(session_id, "error", ticket, detail=detail)
            return (False, 0, 0)

    def modify_position_tp(self, ticket, symbol, side, lots, tp, sl=None, price=None):
        """Modify TakeProfit/StopLoss for an existing position."""
        data = {
            "ticket": ticket,
            "symbol": symbol,
            "side": side,
            "lots": lots,
            "sl": sl,
            "tp": tp,
            "price": price
        }
        result = _post(f"/api/accounts/{self.account_id}/modify", data, timeout=60)
        if result and result.get("success"):
            return True, ticket
        return False, result.get("error", "Unknown error") if result else "Connection failed"

    def modify_limit_price(self, ticket, symbol, side, lots, price):
        """Modify the entry price of a pending limit order."""
        return self.modify_position_tp(ticket, symbol, side, lots, tp=None, sl=None, price=price)

    def send_limit_order(self, symbol, side, lots, price, limit_type, session_id="", comment=""):
        """Send a limit/pending order."""
        # Capture current positions to know what's new
        _prev_positions = set(
            int(p.get("Ticket", p.get("ticket", 0)))
            for p in self._get_open_orders()
        )

        data = {
            "symbol": symbol,
            "side": side,
            "lots": lots,
            "price": price,
            "type": limit_type,
            "sessionId": session_id,
            "comment": comment
        }
        result = _post(f"/api/accounts/{self.account_id}/order", data, timeout=120)
        if result and result.get("success"):
            ticket = result.get("ticket", 0)
            open_price = result.get("open_price", 0)
            quote_price = result.get("quote_price", 0)
            self._report_result(session_id, "limit_placed", ticket, fill_price=open_price, quote_price=quote_price, lots=lots)

            # ── Background fill-watcher (Bridge Version) ─────────────────────
            _watch_symbol = symbol
            _watch_lots = float(lots)
            
            def _watch_limit_fill():
                import time as _time
                _timeout = 86400  # watch for up to 24h
                _start = _time.time()
                _poll_interval = 2.0
                logger.info("[%s] LIMIT-WATCH: watching ticket=%d for fill (symbol=%s lots=%.2f)",
                            self.account_id, ticket, _watch_symbol, _watch_lots)
                
                sym_upper = _watch_symbol.upper().replace(".", "")
                while _time.time() - _start < _timeout:
                    _time.sleep(_poll_interval)
                    if not self._running:
                        return
                    try:
                        orders = self._get_open_orders()
                        new_ticket = 0
                        new_price = price
                        
                        # Find new position matching symbol and lots
                        for o in orders:
                            t = int(o.get('Ticket', 0))
                            if t == 0 or t in _prev_positions:
                                continue
                            o_sym = str(o.get('Symbol', '')).upper().replace(".", "")
                            if sym_upper not in o_sym and o_sym not in sym_upper:
                                continue
                            
                            # Match by lots (within 1% tolerance)
                            o_lots = float(o.get('Lots', 0))
                            if abs(o_lots - _watch_lots) > _watch_lots * 0.01 + 0.001:
                                continue
                            
                            new_ticket = t
                            new_price = float(o.get('OpenPrice', price))
                            break
                            
                        # Fallback: any new position on this symbol
                        if new_ticket == 0:
                            for o in orders:
                                t = int(o.get('Ticket', 0))
                                if t == 0 or t in _prev_positions:
                                    continue
                                o_sym = str(o.get('Symbol', '')).upper().replace(".", "")
                                if sym_upper in o_sym or o_sym in sym_upper:
                                    new_ticket = t
                                    new_price = float(o.get('OpenPrice', price))
                                    break
                                    
                        if new_ticket > 0:
                            logger.info("[%s] LIMIT-WATCH: FILLED! pending=%d -> position=%d @ %.5f",
                                        self.account_id, ticket, new_ticket, new_price)
                            self._report_result(session_id, "filled", new_ticket,
                                                fill_price=new_price, quote_price=new_price, lots=_watch_lots)
                            return
                            
                    except Exception as _e:
                        logger.debug("[%s] LIMIT-WATCH poll error: %s", self.account_id, _e)
                logger.warning("[%s] LIMIT-WATCH: timed out watching ticket=%d", self.account_id, ticket)

            import threading as _threading
            _t = _threading.Thread(target=_watch_limit_fill, daemon=True,
                                   name=f"BridgeLimitWatch-{self.account_id}-{ticket}")
            _t.start()
            # ─────────────────────────────────────────────────────────────────

            return (True, ticket, open_price)
        else:
            detail = result.get("error", "Unknown error") if result else "Connection failed"
            self._report_result(session_id, "error", 0, detail=detail)
            return (False, 0, 0)

    def subscribe_symbol(self, symbol):
        """Ensure the symbol is watched (update ea_account_info with it).

        Calls POST /api/accounts/{id}/subscribe/{symbol} so the bridge tells
        the MT4/MT5 API to start streaming ticks for this symbol. Without this,
        the bridge only subscribes to open-position symbols at connect time —
        meaning strategy pairs with no open positions (monitor mode) get no quotes.
        """
        info = self.dd["ea_account_info"].get(self.account_id, {})
        info["symbol"] = symbol
        self.dd["ea_account_info"][self.account_id] = info
        # Tell the bridge to subscribe (start tick streaming for this symbol)
        encoded = urllib.parse.quote(symbol, safe='')
        try:
            _post(f"/api/accounts/{self.account_id}/subscribe/{encoded}", {}, timeout=2)
        except Exception:
            pass
        # Pull the latest quote now that the subscription is active
        sym_info = self.get_symbol_info(symbol)
        if sym_info:
            for k, v in sym_info.items():
                if v is not None:
                    info[k] = v


# ═══════════════════════════════════════════════════════════════════════════
# MtBridgeManager — drop-in replacement for MTDirectManager
# ═══════════════════════════════════════════════════════════════════════════

# ─── Startup connection synchronization ────────────────────────────────────
_batch_connect_done = threading.Event()
_batch_connect_done.set()  # Default set (ready)
_is_batch_connecting = False

def is_startup_connecting():
    """Return True if initial startup connect/sync is still in progress."""
    return _is_batch_connecting

def wait_for_initial_connect(timeout=600):
    """Block until startup connect attempt is fully done (or timeout)."""
    return _batch_connect_done.wait(timeout=timeout)


class MtBridgeManager:
    """
    Manages MT4/MT5 accounts via the MtBridgeService HTTP API.
    Same interface as MTDirectManager.
    """

    CONFIG_FILE = "mt_direct_accounts.json"

    def __init__(self, dashboard_data, config_dir="."):
        self.dd = dashboard_data
        self.config_dir = config_dir
        self.accounts = {}
        self._running = False
        self._command_thread = None
        # Don't auto-start in __init__ — dashboard calls .start() explicitly
    
    def start(self, force_connect_all=False, **kwargs):
        """Start the bridge and load config."""
        if self._running:
            return  # already started
        if not ensure_bridge_running():
            logger.error("MtBridgeService failed to start — MT Direct disabled")
            return
        self._running = True

        global _is_batch_connecting
        _is_batch_connecting = True
        _batch_connect_done.clear()

        self._load_config()

        # Start initial connect monitor thread
        threading.Thread(
            target=self._monitor_initial_connect, daemon=True, name="BridgeInitSync"
        ).start()

        # Start the Python-side background command processor thread (same as MTDirectManager)
        self._command_thread = threading.Thread(
            target=self._command_loop, daemon=True, name="BridgeCommandLoop"
        )
        self._command_thread.start()

    def _monitor_initial_connect(self):
        """Monitor initial bridge connection and signal _batch_connect_done when ready."""
        global _is_batch_connecting
        logger.info("[MT-BRIDGE] Waiting for initial account connection sync...")
        start_t = time.time()
        max_wait = 60.0  # max 60s wait
        try:
            while time.time() - start_t < max_wait:
                auto_accts = [a for a in self.accounts.values() if a.config.get("auto_connect_start", True)]
                if auto_accts and all(a.connected for a in auto_accts):
                    logger.info("[MT-BRIDGE] All %d auto-connect accounts connected", len(auto_accts))
                    break
                time.sleep(2.0)
            else:
                connected = sum(1 for a in self.accounts.values() if a.connected)
                logger.info("[MT-BRIDGE] Initial connection window elapsed: %d/%d accounts connected", connected, len(self.accounts))
        finally:
            _is_batch_connecting = False
            _batch_connect_done.set()
            logger.info("[MT-BRIDGE] Initial batch connect marked done — alert and monitoring loops active")

    def _command_loop(self):
        """Background thread executing orders from dashboard shared data (dd)."""
        logger.info("Bridge background command processor thread started")
        while self._running:
            try:
                # Wait for wake signal or timeout
                _quote_wakeup.wait(timeout=1.0)
                _quote_wakeup.clear()
                
                # Check and process commands
                had_cycle = self._process_commands()
                if had_cycle:
                    # Immediately re-run command check to process next step without delay
                    _quote_wakeup.set()
            except Exception as e:
                logger.error("Bridge command loop error: %s", e)
                time.sleep(1.0)

    def _process_commands(self):
        """
        Scan active sessions and execute actions.
        Matches MTDirectManager._process_commands logic and layout.
        """
        should_issue = self.dd.get("should_issue_command")
        if not should_issue:
            return False

        # Phase 1: Collect commands under the dashboard lock (fast — no broker calls)
        pending_commands = []  # list of (direct_acct, session, session_id, account_id, pair, lot_size, comment, result, action, side_info)

        with self.dd["lock"]:
            for session_id, session in self.dd["sessions"].items():
                if session.get("status") not in ("active", "partial_close"):
                    continue
                sides = session.get("sides", {})

                # Skip sessions whose parent strategy was deleted or is disabled/stopped
                strat_id = session.get("strategy_id")
                if strat_id:
                    strats = self.dd.get("strategies", {})
                    strat = strats.get(strat_id)
                    if not strat or not strat.get("running", False) or not strat.get("enabled", True):
                        continue

                action = session.get("action", "open")

                # ── Pre-subscribe all session symbols for connected accounts ───
                # Must happen BEFORE the atomic spread gate so that quotes are
                # available when the gate checks. Without this, the gate fires
                # "no quote" → blocks → subscribe_symbol never called → stuck loop.
                for _pre_aid, _pre_side in sides.items():
                    _pre_acct = self.accounts.get(_pre_aid)
                    if not _pre_acct or not _pre_acct.connected:
                        continue
                    _pre_pair = (_pre_side.get("pair") or session.get("pair", "")).strip()
                    if _pre_pair:
                        _pre_acct.subscribe_symbol(_pre_pair)
                # ───────────────────────────────────────────────────────────────

                # ── Atomic Session-wide Spread Check for OPEN mode ─────────────
                # Block command issuance for ALL linked accounts if ANY leg fails spread gate.
                # BUT if an uncompleted hedge pair exists (one side is already filled ahead),
                # bypass the atomic spread check so the matching leg can open immediately!
                is_completing_fn = self.dd.get("is_completing_hedge")
                has_lagging = is_completing_fn(session) if is_completing_fn else False

                if action in ("open", "open_limit") and not has_lagging:
                    atomic_spread_ok = True
                    for check_aid in sides:
                        check_side = sides[check_aid]
                        check_pair = (check_side.get("pair") or session.get("pair", "")).strip()
                        check_max_spread = check_side.get("max_spread") if check_side.get("max_spread") is not None else session.get("max_spread_points")
                        try:
                            check_max_spread = float(check_max_spread) if check_max_spread is not None else None
                        except (ValueError, TypeError):
                            check_max_spread = None

                        if check_max_spread is not None:
                            check_obj = self.accounts.get(check_aid)
                            cur_sp = None
                            if check_obj and check_pair:
                                try:
                                    quote = check_obj.get_quote_direct(check_pair)
                                    if quote:
                                        cur_sp = quote.get("spread")
                                except Exception:
                                    pass
                            if cur_sp is None:
                                ea_i = self.dd["ea_account_info"].get(check_aid, {})
                                cur_sp = ea_i.get("spread")

                            if cur_sp is None:
                                _gate_key = ("bridge_gate_noquote", check_aid, session_id)
                                _gate_last = getattr(self, '_gate_log_ts', {})
                                if time.time() - _gate_last.get(_gate_key, 0) > 30:
                                    logger.info("[%s] ATOMIC OPEN SPREAD GATE: no quote for %s — blocking session %s", check_aid, check_pair, session_id[:8])
                                    _gate_last[_gate_key] = time.time()
                                    self._gate_log_ts = _gate_last
                                atomic_spread_ok = False
                                break
                            if cur_sp > check_max_spread:
                                _gate_key = ("bridge_gate_highspread", check_aid, session_id)
                                _gate_last = getattr(self, '_gate_log_ts', {})
                                if time.time() - _gate_last.get(_gate_key, 0) > 30:
                                    logger.info("[%s] ATOMIC OPEN SPREAD GATE: spread %.1f > max %s for %s — blocking session %s", check_aid, cur_sp, check_max_spread, check_pair, session_id[:8])
                                    _gate_last[_gate_key] = time.time()
                                    self._gate_log_ts = _gate_last
                                session.setdefault("spread_rejects", {})[check_aid] = session.get("spread_rejects", {}).get(check_aid, 0) + 1
                                atomic_spread_ok = False
                                break
                    if not atomic_spread_ok:
                        continue  # Skip entire session — neither side fires!
                # ───────────────────────────────────────────────────────────────

                for account_id in sides:
                    # Only process accounts managed by this manager
                    direct_acct = self.accounts.get(account_id)
                    if not direct_acct:
                        continue
                    if not direct_acct.connected:
                        continue

                    # Ensure symbol is subscribed
                    side_info = sides[account_id]
                    pair = (side_info.get("pair") or session.get("pair", "")).strip()
                    if pair:
                        direct_acct.subscribe_symbol(pair)

                    # Mirror ea_account_info from Direct account's internal key to the session's raw account_id
                    internal_id = direct_acct.account_id
                    if internal_id != account_id:
                        src = self.dd["ea_account_info"].get(internal_id, {})
                        if src:
                            dst = self.dd["ea_account_info"].get(account_id, {})
                            dst.update(src)
                            self.dd["ea_account_info"][account_id] = dst
                            self.dd["ea_heartbeats"][account_id] = time.time()

                    # Debug: log rollback state before calling should_issue (throttled to max 1x per 15s)
                    rb = session.get("rollback_needed", {})
                    if rb.get(account_id, 0) > 0:
                        now_log = time.time()
                        last_log = getattr(self, "_last_rb_log_ts", {}).get(account_id, 0)
                        if now_log - last_log > 15:
                            if not hasattr(self, "_last_rb_log_ts"):
                                self._last_rb_log_ts = {}
                            self._last_rb_log_ts[account_id] = now_log
                            logger.info("[%s] ROLLBACK PENDING: rb_needed=%s rb_tickets=%s",
                                        account_id, rb, session.get("rollback_tickets", {}))

                    result = should_issue(session, account_id)

                    # Debug: log should_issue result for rollback cases (throttled to max 1x per 15s)
                    if rb.get(account_id, 0) > 0:
                        now_log = time.time()
                        last_log = getattr(self, "_last_rb_ret_log_ts", {}).get(account_id, 0)
                        if now_log - last_log > 15:
                            if not hasattr(self, "_last_rb_ret_log_ts"):
                                self._last_rb_ret_log_ts = {}
                            self._last_rb_ret_log_ts[account_id] = now_log
                            logger.info("[%s] should_issue returned: %s (status=%s action=%s)",
                                        account_id, result, session.get("status"), session.get("action"))

                    # Debug: log should_issue result for cycle actions
                    action_dbg = session.get("action", "")
                    if action_dbg.startswith("cycle_"):
                        logger.info("[%s] CYCLE-TRACE: should_issue=%s action=%s phase=%s idx=%s",
                                    account_id, result, action_dbg,
                                    session.get("cycle_progress", {}).get("phase"),
                                    session.get("cycle_progress", {}).get("index"))

                    if result is False:
                        continue

                    lot_size = side_info.get("lot_size") or session.get("lot_size", 0.01)
                    comment = side_info.get("comment", "") or session.get("comment", "")
                    max_spread = side_info.get("max_spread") if side_info.get("max_spread") is not None else session.get("max_spread_points")
                    try:
                        max_spread = float(max_spread) if max_spread is not None else None
                    except (ValueError, TypeError):
                        max_spread = None

                    # Check spread gating — bypass for rollback, cycle close, cycle_limit_open (reopen), close_limit, and completing matching hedge leg
                    # cycle_limit_close (TP setting) IS subject to spread check; market reopen always bypasses
                    is_cycle_reopen = (session.get("action", "").startswith("cycle_") and
                                       session.get("cycle_progress", {}).get("phase") == "open")
                    is_completing_hedge = (is_completing_fn(session, account_id) if is_completing_fn else False)
                    act_check = session.get("action", "")
                    if result not in ("rollback", "cycle_close", "cycle_limit_open") and not is_cycle_reopen and not is_completing_hedge and not act_check.startswith("close_limit"):
                        current_spread = None
                        session_pair = pair
                        acct_obj = self.accounts.get(account_id)

                        # Query real-time quote via bridge quote cache
                        if acct_obj and session_pair:
                            try:
                                quote = acct_obj.get_quote_direct(session_pair)
                                if quote:
                                    current_spread = quote.get("spread")
                            except Exception:
                                pass

                        # Fallback to ea_account_info
                        if current_spread is None:
                            ea_info = self.dd["ea_account_info"].get(account_id, {})
                            current_spread = ea_info.get("spread")

                        if current_spread is None:
                            _gate_key = ("bridge_gate_single_noquote", account_id, pair)
                            _gate_last = getattr(self, '_gate_log_ts', {})
                            if time.time() - _gate_last.get(_gate_key, 0) > 30:
                                logger.info("[%s] Spread gate: no quotes for %s, skipping", account_id, pair)
                                _gate_last[_gate_key] = time.time()
                                self._gate_log_ts = _gate_last
                            continue
                        if max_spread is not None and current_spread > max_spread:
                            _gate_key = ("bridge_gate_single_highspread", account_id, pair)
                            _gate_last = getattr(self, '_gate_log_ts', {})
                            if time.time() - _gate_last.get(_gate_key, 0) > 30:
                                logger.info("[%s] Spread gate: spread %.1f > max %s for %s", account_id, current_spread, max_spread, pair)
                                _gate_last[_gate_key] = time.time()
                                self._gate_log_ts = _gate_last
                            session.setdefault("spread_rejects", {})[account_id] = session.get("spread_rejects", {}).get(account_id, 0) + 1
                            continue

                    logger.info("[%s] PASSED all gates for %s — executing order", account_id, pair)
                    # Auto-clear spread_rejects so the ⏳ spread indicator disappears once spread normalises
                    if session.get("spread_rejects", {}).get(account_id, 0) > 0:
                        session.setdefault("spread_rejects", {})[account_id] = 0

                    # Mark in-flight
                    self.dd["in_flight_commands"][(session_id, account_id)] = time.time()

                    # Queue the command for execution outside the lock
                    pending_commands.append((
                        direct_acct, session, session_id, account_id,
                        pair, lot_size, comment, result, action, side_info
                    ))

        # Phase 2: Execute broker commands OUTSIDE the lock
        had_cycle = False

        # Group open commands by session for simultaneous parallel dispatch
        open_cmds_by_session = {}
        non_open_cmds = []

        for item in pending_commands:
            (direct_acct, session, session_id, account_id, pair, lot_size, comment, result, action, side_info) = item
            if action == "open" and result not in ("rollback", "cycle_close", "cycle_limit_close"):
                open_cmds_by_session.setdefault(session_id, []).append(item)
            else:
                non_open_cmds.append(item)

        # 1. Dispatch OPEN orders in parallel threads per session
        for sid, open_items in open_cmds_by_session.items():
            threads = []
            def _exec_single_open(dacct, sess, sid_val, aid_val, pr, ls, cm, s_info):
                try:
                    trade_side = s_info.get("action", "buy")
                    logger.info("[%s] SIMULTANEOUS OPEN: sending market order for %s %s %.2f lots", aid_val, trade_side.upper(), pr, ls)
                    order_res = dacct.send_market_order(pr, trade_side, ls, session_id=sid_val, comment=cm)
                    if isinstance(order_res, tuple) and not order_res[0]:
                        logger.warning("[%s] SIMULTANEOUS OPEN order failed (returned False) — clearing in-flight", aid_val)
                        self.dd["in_flight_commands"].pop((sid_val, aid_val), None)
                except Exception as ex:
                    logger.error("[%s] SIMULTANEOUS OPEN error: %s", aid_val, ex)
                    self.dd["in_flight_commands"].pop((sid_val, aid_val), None)

            for item in open_items:
                (direct_acct, session, session_id, account_id, pair, lot_size, comment, result, action, side_info) = item
                t = threading.Thread(target=_exec_single_open, args=(direct_acct, session, session_id, account_id, pair, lot_size, comment, side_info))
                threads.append(t)
                t.start()

            for t in threads:
                t.join()

        # 2. Process non-open commands sequentially
        for (direct_acct, session, session_id, account_id,
             pair, lot_size, comment, result, action, side_info) in non_open_cmds:
            try:
                if result == "rollback":
                    self._send_close_command(direct_acct, session, account_id, pair, lot_size, comment)
                elif result == "cycle_close":
                    self._send_close_command(direct_acct, session, account_id, pair, lot_size, comment)
                elif result == "cycle_limit_close":
                    limit_dist = session.get("cycle_limit_distance")
                    limit_dist = 10 if limit_dist is None or limit_dist == "" else float(limit_dist)
                    self._send_close_command(direct_acct, session, account_id, pair, lot_size, comment,
                                             is_limit=True, limit_dist=limit_dist, limit_batch=1, limit_days=0)
                elif result == "cycle_limit_open":
                    # Cycle-limit REOPEN: send batch_size passive limit orders to re-enter positions
                    trade_side = side_info.get("action", "buy")
                    limit_dist = session.get("cycle_limit_distance")
                    limit_dist = 10 if limit_dist is None or limit_dist == "" else float(limit_dist)
                    closed_tickets = session.get("cycle_progress", {}).get("closed_tickets", [])
                    batch_size = len(closed_tickets) if closed_tickets else int(session.get("cycle_limit_batch_size", 1))
                    
                    prog = session.get("cycle_progress", {})
                    already_placed = prog.get("limit_placed_this_batch", 0)
                    to_place = batch_size - already_placed
                    
                    if to_place <= 0:
                        logger.info("[%s] cycle_limit_open: target %d already placed in this batch, skipping", account_id, batch_size)
                        had_cycle = True
                        continue

                    # Determine exact closed lot size for cycle reopen
                    op_lot_size = prog.get("last_closed_lots")
                    if not op_lot_size:
                        ct = prog.get("closed_ticket") or (prog.get("closed_tickets")[-1] if prog.get("closed_tickets") else None) or (prog.get("confirmed_closed_tickets")[-1] if prog.get("confirmed_closed_tickets") else None)
                        if ct is not None:
                            for cf in reversed(session.get("close_fills", [])):
                                if cf.get("account") == account_id and _normalize_ticket(cf.get("ticket")) == _normalize_ticket(ct):
                                    op_lot_size = cf.get("lots")
                                    break
                    if not op_lot_size:
                        op_lot_size = lot_size
                    try:
                        op_lot_size = float(op_lot_size)
                    except (ValueError, TypeError):
                        op_lot_size = float(lot_size)

                    # Fetch initial quote for sanity check before loop
                    quote = direct_acct.get_quote_direct(pair)
                    if not quote:
                        logger.warning("[%s] cycle_limit_open: no quote for %s — clearing in-flight", account_id, pair)
                        self.dd["in_flight_commands"].pop((session_id, account_id), None)
                    else:
                        is_jpy = "JPY" in pair.upper()
                        pip_mult = 1000.0 if is_jpy else 100000.0
                        limit_type = "BuyLimit" if trade_side == "buy" else "SellLimit"
                        any_placed = False
                        placed_now = 0
                        if "MT5" in account_id.upper():
                            threads = []
                            results = [False] * to_place
                            def _place_init_limit(i, lim_pr, b_pr):
                                logger.info("[%s] cycle_limit_open [%d/%d]: placing %s at %.5f (dist=%s pips, base=%.5f, lots=%.2f)",
                                            account_id, already_placed + i + 1, batch_size, limit_type, lim_pr, limit_dist, b_pr, op_lot_size)
                                order_result = direct_acct.send_limit_order(
                                    pair, trade_side, op_lot_size, lim_pr, limit_type,
                                    session_id=session_id, comment=comment
                                )
                                if isinstance(order_result, tuple) and not order_result[0]:
                                    logger.warning("[%s] cycle_limit_open [%d/%d]: limit order failed", account_id, already_placed + i + 1, batch_size)
                                else:
                                    results[i] = True
                            for i in range(to_place):
                                fresh_quote = direct_acct.get_quote_direct(pair) or quote
                                base_price = fresh_quote.get("ask", 0) if trade_side == "buy" else fresh_quote.get("bid", 0)
                                lim_price = base_price - (limit_dist / pip_mult) if trade_side == "buy" else base_price + (limit_dist / pip_mult)
                                lim_price = round(lim_price, 3 if is_jpy else 5)
                                t = threading.Thread(target=_place_init_limit, args=(i, lim_price, base_price))
                                threads.append(t)
                                t.start()
                            for t in threads:
                                t.join()
                            placed_now = sum(results)
                            any_placed = placed_now > 0
                        else:
                            for i in range(to_place):
                                # Re-fetch quote on EVERY order — price can tick between placements
                                # and stale prices cause "Invalid price in the request" broker rejection
                                fresh_quote = direct_acct.get_quote_direct(pair) or quote
                                base_price = fresh_quote.get("ask", 0) if trade_side == "buy" else fresh_quote.get("bid", 0)
                                limit_price = base_price - (limit_dist / pip_mult) if trade_side == "buy" else base_price + (limit_dist / pip_mult)
                                limit_price = round(limit_price, 3 if is_jpy else 5)
                                logger.info("[%s] cycle_limit_open [%d/%d]: placing %s at %.5f (dist=%s pips, base=%.5f, lots=%.2f)",
                                            account_id, already_placed + i + 1, batch_size, limit_type, limit_price, limit_dist, base_price, op_lot_size)
                                order_result = direct_acct.send_limit_order(
                                    pair, trade_side, op_lot_size, limit_price, limit_type,
                                    session_id=session_id, comment=comment
                                )
                                if isinstance(order_result, tuple) and not order_result[0]:
                                    logger.warning("[%s] cycle_limit_open [%d/%d]: limit order failed", account_id, already_placed + i + 1, batch_size)
                                else:
                                    any_placed = True
                                    placed_now += 1
                                
                        if placed_now > 0:
                            prog["limit_placed_this_batch"] = already_placed + placed_now
                            session["cycle_progress"] = prog
                            
                        if not any_placed:
                            logger.warning("[%s] cycle_limit_open: all %d limit orders failed — clearing in-flight", account_id, to_place)
                            self.dd["in_flight_commands"].pop((session_id, account_id), None)
                        else:
                            had_cycle = True
                elif action == "close" or action.startswith("close_limit"):
                    limit_dist = session.get("limit_distance")
                    limit_dist = 100 if limit_dist is None or limit_dist == "" else float(limit_dist)
                    limit_batch = session.get("limit_batch_size") or 1
                    limit_days = session.get("limit_days") or 0
                    
                    target_side_num = 1 if "acc1" in action else (2 if "acc2" in action else 0)
                    my_side_num = side_info.get("side_number", 0)
                    is_limit_side = action.startswith("close_limit") and ((target_side_num == 0) or (target_side_num == my_side_num))
                    
                    self._send_close_command(direct_acct, session, account_id, pair, lot_size, comment, is_limit=is_limit_side, limit_dist=limit_dist, limit_batch=limit_batch, limit_days=limit_days)
                elif action == "open" or (action.startswith("cycle_") and result is True) or action.startswith("open_limit"):
                    # Normal open OR cycle reopen phase OR open_limit
                    trade_side = side_info.get("action", "buy")
                    is_cycle_op = action.startswith("cycle_") or result == "cycle_limit_open"
                    op_lot_size = None
                    if is_cycle_op:
                        op_lot_size = session.get("cycle_progress", {}).get("last_closed_lots")
                        if not op_lot_size:
                            prog = session.get("cycle_progress", {})
                            ct = prog.get("closed_ticket") or (prog.get("closed_tickets")[-1] if prog.get("closed_tickets") else None) or (prog.get("confirmed_closed_tickets")[-1] if prog.get("confirmed_closed_tickets") else None)
                            if ct is not None:
                                for cf in reversed(session.get("close_fills", [])):
                                    if cf.get("account") == account_id and _normalize_ticket(cf.get("ticket")) == _normalize_ticket(ct):
                                        op_lot_size = cf.get("lots")
                                        break
                    if not op_lot_size:
                        op_lot_size = lot_size
                    try:
                        op_lot_size = float(op_lot_size)
                    except (ValueError, TypeError):
                        op_lot_size = float(lot_size)
                    
                    target_side_num = 1 if "acc1" in action else (2 if "acc2" in action else 0)
                    my_side_num = side_info.get("side_number", 0)
                    is_limit_side = action.startswith("open_limit") and ((target_side_num == 0) or (target_side_num == my_side_num))
                    
                    if is_limit_side:
                        limit_dist = session.get("limit_distance")
                        limit_dist = 100 if limit_dist is None or limit_dist == "" else float(limit_dist)
                        quote = direct_acct.get_quote_direct(pair)
                        base_price = (quote.get("ask", 0) if trade_side == "buy" else quote.get("bid", 0)) if quote else 0
                        is_jpy = "JPY" in pair.upper()
                        pip_mult = 1000.0 if is_jpy else 100000.0
                        limit_price = base_price - (limit_dist / pip_mult) if trade_side == "buy" else base_price + (limit_dist / pip_mult)
                        limit_price = round(limit_price, 3 if is_jpy else 5)
                        limit_type = "BuyLimit" if trade_side == "buy" else "SellLimit"
                        order_result = direct_acct.send_limit_order(
                            pair, trade_side, lot_size, limit_price, limit_type,
                            session_id=session_id, comment=comment
                        )
                    else:
                        closed_tickets = session.get("cycle_progress", {}).get("closed_tickets_this_reopen") or session.get("cycle_progress", {}).get("closed_tickets", [])
                        if action.startswith("cycle_lm_") and closed_tickets:
                            batch_size = len(closed_tickets)
                        elif action.startswith("cycle_lm_") or action.startswith("cycle_limit_"):
                            batch_size = int(session.get("cycle_limit_batch_size", 1))
                        else:
                            batch_size = 1

                        if batch_size > 1:
                            threads = []
                            results = [False] * batch_size
                            def _place_mkt(i):
                                res = direct_acct.send_market_order(
                                    pair, trade_side, op_lot_size,
                                    session_id=session_id, comment=comment
                                )
                                if isinstance(res, tuple) and res[0]:
                                    results[i] = True
                            for i in range(batch_size):
                                t = threading.Thread(target=_place_mkt, args=(i,))
                                threads.append(t)
                                t.start()
                            for t in threads:
                                t.join()
                            if any(results):
                                had_cycle = True
                            else:
                                logger.warning("[%s] All %d market orders failed — clearing in-flight", account_id, batch_size)
                                self.dd["in_flight_commands"].pop((session_id, account_id), None)
                        else:
                            order_result = direct_acct.send_market_order(
                                pair, trade_side, op_lot_size,
                                session_id=session_id, comment=comment
                            )
                            if isinstance(order_result, tuple) and not order_result[0]:
                                logger.warning("[%s] Order failed (returned False) — clearing in-flight", account_id)
                                self.dd["in_flight_commands"].pop((session_id, account_id), None)
                            elif action.startswith("cycle_"):
                                had_cycle = True
                else:
                    logger.warning("[%s] Unknown action=%s result=%s — skipping",
                                   account_id, action, result)
            except Exception as e:
                logger.error("[%s] Command execution error: %s", account_id, e)
                # Clear in-flight so the command can be retried on next loop
                self.dd["in_flight_commands"].pop((session_id, account_id), None)
        return had_cycle

    def _send_close_command(self, direct_acct, session, account_id, pair, lot_size, comment, is_limit=False, limit_dist=0, limit_batch=1, limit_days=0):
        """Send a close order for the oldest open position tracked in fills."""
        def _fill_sort_key(f):
            ep = f.get("open_epoch") or f.get("ts_epoch", 0) or 0
            if not ep:
                ts_str = f.get("open_time") or f.get("ts") or f.get("time") or ""
                if ts_str:
                    import re
                    s = re.sub(r'\.\d+(?=\s*$|\s*[a-zA-Z]+$)', '', str(ts_str).strip().replace("T", " ").rstrip("Z"))
                    for fmt in ("%Y-%m-%d %H:%M:%S", "%m/%d/%Y %I:%M:%S %p", "%Y.%m.%d %H:%M:%S", "%Y.%m.%d %H:%M", "%d/%m/%Y %H:%M:%S", "%d.%m.%Y %H:%M:%S"):
                        try:
                            ep = time.mktime(time.strptime(s, fmt))
                            break
                        except (ValueError, TypeError):
                            continue
            try:
                ep = float(ep or 0)
            except (ValueError, TypeError):
                ep = 0.0
            tk = f.get("ticket", 0)
            try:
                tk_num = int(tk)
            except (ValueError, TypeError):
                import re
                m = re.match(r'^(\d+)', str(tk or ""))
                tk_num = int(m.group(1)) if m else 0
            return (ep, tk_num)

        fills = session.get("fills", [])
        close_fills = session.get("close_fills", [])
        closed_tickets = {f["ticket"] for f in close_fills if f.get("account") == account_id}

        # Check if there's a specific rollback ticket to close
        rb_tickets = session.get("rollback_tickets", {}).get(account_id, [])
        if rb_tickets:
            first_ticket = rb_tickets[0]
            if isinstance(first_ticket, dict):
                ticket = first_ticket.get("ticket")
                custom_lots = first_ticket.get("lots")
                if custom_lots:
                    lot_size = custom_lots
            else:
                ticket = first_ticket

            side_info = session.get("sides", {}).get(account_id, {})
            original_side = side_info.get("action", "buy")

            # Look up actual position volume from broker — MT5 rejects mismatched lots
            matched_f = next((f for f in session.get("fills", []) if f.get("account") == account_id and str(f.get("ticket")) == str(ticket)), None)
            actual_lots = (matched_f.get("lots") if matched_f else None) or lot_size
            try:
                orders = direct_acct._get_open_orders()
                for o in orders:
                    # Don't try to parse "missing_X" dummy tickets
                    if not str(ticket).startswith("missing_") and o.get('Ticket') and int(o['Ticket']) == int(ticket):
                        if o.get('Lots'):
                            actual_lots = float(o['Lots'])
                        elif o.get('Volume'):
                            actual_lots = float(o['Volume'])
                        break
            except Exception as e:
                logger.error("[%s] Could not look up actual lots for ticket %s: %s",
                             account_id, ticket, e)

            logger.info("[%s] ROLLBACK CLOSE: ticket=%s pair=%s side=%s lots=%s (session_lots=%s)",
                        account_id, ticket, pair, original_side, actual_lots, lot_size)
            direct_acct.close_position(
                ticket, pair, original_side, actual_lots,
                session_id=session.get("id", ""), comment=comment
            )
            return

        # For cycle_close: use cycle_progress index to close the correct fill (oldest first)
        action = session.get("action", "")
        if action.startswith("cycle_"):
            progress = session.get("cycle_progress", {})
            idx = progress.get("index", 0)
            cycle_account = session.get("cycle_account", "")
            if cycle_account == account_id:
                closed_tickets_cycle = {
                    str(f["ticket"]) for f in close_fills
                    if f.get("account") == account_id
                }
                # Exclude newly-reopened tickets so the fresh position isn't immediately
                # targeted for TP close on the very next cycle step.
                new_cycle_tks = set(str(t) for t in progress.get("new_cycle_tickets", []))
                acct_fills = [
                    f for f in fills
                    if f.get("account") == account_id
                    and str(f.get("ticket")) not in closed_tickets_cycle
                    and str(f.get("ticket")) not in new_cycle_tks
                ]
                # Sort oldest-first to match _should_issue_command's sorted order —
                # progress["index"] was set based on sorted acct_fills, so we must
                # use the same sort here to close the correct position.
                def _fill_sort_key(f):
                    # Sort by (ts_epoch, ticket) — must match _should_issue_command's sort
                    # exactly so that progress["index"] refers to the same fill in both places.
                    # Do NOT parse the ts string here — ts_epoch is set at import/fill time
                    # and is reliable. Using time.mktime() for string fallback would apply
                    # local machine timezone instead of the broker's EET offset, causing
                    # the two sorted lists to diverge.
                    ep = f.get("ts_epoch", 0) or 0
                    ticket = int(f.get("ticket") or 0)
                    return (ep, ticket)
                acct_fills.sort(key=_fill_sort_key)
                if idx < len(acct_fills):
                    side_info = session.get("sides", {}).get(account_id, {})
                    original_side = side_info.get("action", "buy")
                    batch_size = int(session.get("cycle_limit_batch_size", 1))

                    if is_limit:
                        # CYCLE-LIMIT: modify TakeProfit to passive limit price for all batch tickets
                        quote = direct_acct.get_quote_direct(pair)
                        base_price = (quote.get("bid", 0) if original_side == "buy" else quote.get("ask", 0)) if quote else 0
                        pip_mult = 1000.0 if "JPY" in pair.upper() else 100000.0
                        limit_price = base_price + (limit_dist / pip_mult) if original_side == "buy" else base_price - (limit_dist / pip_mult)

                        any_tp_ok = False
                        all_gone = True  # True if every ticket in batch is gone (already closed)
                        for i in range(batch_size):
                            if idx + i >= len(acct_fills):
                                break
                            fill = acct_fills[idx + i]
                            ticket = fill.get("ticket")

                            # Look up actual position volume from broker
                            actual_lots = fill.get("lots") or lot_size
                            try:
                                orders = direct_acct._get_open_orders()
                                for o in orders:
                                    if o.get('Ticket') and int(o['Ticket']) == int(ticket):
                                        if o.get('Lots'):
                                            actual_lots = float(o['Lots'])
                                        elif o.get('Volume'):
                                            actual_lots = float(o['Volume'])
                                        break
                            except Exception as e:
                                logger.error("[%s] Could not look up lots for cycle ticket %s: %s",
                                             account_id, ticket, e)

                            logger.info("[%s] CYCLE-LIMIT CLOSE: modifying TP ticket=%s pair=%s side=%s lots=%s TP=%.5f (batch item %d, fill #%d of %d)",
                                        account_id, ticket, pair, original_side, actual_lots, limit_price,
                                        i + 1, idx + i + 1, len(acct_fills))
                            tp_result = direct_acct.modify_position_tp(ticket, pair, original_side, actual_lots, limit_price)
                            tp_ok = isinstance(tp_result, tuple) and tp_result[0]
                            msg = str(tp_result[1]) if isinstance(tp_result, tuple) and len(tp_result) > 1 else str(tp_result)

                            if not tp_ok and ("No changes" in msg or "no changes" in msg.lower()):
                                logger.info("[%s] CYCLE-LIMIT TP already at %.5f for ticket %s - treating as success", account_id, limit_price, ticket)
                                tp_ok = True

                            if tp_ok:
                                any_tp_ok = True
                                all_gone = False
                            elif "Ticket not found" in msg or "Invalid ticket" in msg:
                                logger.info("[%s] CYCLE-LIMIT ticket %s is gone — already closed", account_id, ticket)
                                # Ticket is gone — already closed, that's OK
                            else:
                                logger.warning("[%s] CYCLE-LIMIT: TP modify failed for ticket %s (result=%s)",
                                               account_id, ticket, tp_result)
                                all_gone = False

                        if all_gone and not any_tp_ok:
                            # All tickets in this batch are already gone — advance to open phase
                            logger.info("[%s] CYCLE-LIMIT: all batch tickets gone — advancing to open phase", account_id)
                            with self.dd["lock"]:
                                prog = session.get("cycle_progress", {})
                                prog["phase"] = "open"
                                prog["cycle_close_ts"] = time.time()
                                prog.pop("close_tp_set", None)
                                prog.pop("close_tp_set_ts", None)
                                prog.pop("close_tp_confirmed", None)
                                prog.pop("open_dispatched", None)
                                prog.pop("open_fill_received", None)
                                batch_tickets = [acct_fills[idx + i].get("ticket") for i in range(batch_size) if idx + i < len(acct_fills)]
                                prog["closed_tickets"] = batch_tickets
                                for ticket in batch_tickets:
                                    session.setdefault("close_fills", []).append({
                                        "account": account_id,
                                        "ticket": ticket,
                                        "price": limit_price,
                                        "ts": time.strftime("%Y-%m-%d %H:%M:%S"),
                                        "ts_epoch": time.time(),
                                        "external": True,
                                    })
                                session["cycle_progress"] = prog
                            self.dd["in_flight_commands"].pop((session.get("id", ""), account_id), None)
                        elif any_tp_ok:
                            # At least one TP set successfully — mark as broker-confirmed
                            with self.dd["lock"]:
                                prog = session.get("cycle_progress", {})
                                prog["close_tp_set"] = True
                                prog["close_tp_set_ts"] = time.time()
                                prog["close_tp_confirmed"] = True
                                prog["close_tp_price"] = limit_price
                                
                                batch_tickets = [acct_fills[idx + i].get("ticket") for i in range(batch_size) if idx + i < len(acct_fills)]
                                prog["closed_tickets"] = batch_tickets
                                
                                session["cycle_progress"] = prog
                            self.dd["in_flight_commands"].pop((session.get("id", ""), account_id), None)
                            save_fn = self.dd.get("save_sessions")
                            if save_fn:
                                save_fn()
                            logger.info("[%s] CYCLE-LIMIT: TP confirmed at %.5f for batch — in-flight cleared, watchdog active",
                                        account_id, limit_price)
                        else:
                            # All failed for non-gone reasons — clear in-flight for retry
                            logger.warning("[%s] CYCLE-LIMIT: all TP modifies failed — clearing in-flight for retry", account_id)
                            self.dd["in_flight_commands"].pop((session.get("id", ""), account_id), None)
                        # We don't append to close_limit_fills because cycle tracking handles state
                    else:
                        fill = acct_fills[idx]
                        ticket = fill.get("ticket")
                        actual_lots = fill.get("lots") or lot_size
                        try:
                            orders = direct_acct._get_open_orders()
                            for o in orders:
                                if o.get('Ticket') and int(o['Ticket']) == int(ticket):
                                    if o.get('Lots'):
                                        actual_lots = float(o['Lots'])
                                    elif o.get('Volume'):
                                        actual_lots = float(o['Volume'])
                                    break
                        except Exception as e:
                            logger.error("[%s] Could not look up lots for cycle ticket %s: %s",
                                         account_id, ticket, e)
                        with self.dd["lock"]:
                            prog = session.get("cycle_progress", {})
                            prog["last_closed_lots"] = float(actual_lots)
                            session["cycle_progress"] = prog
                        logger.info("[%s] CYCLE CLOSE: ticket=%s pair=%s side=%s lots=%s (fill #%d of %d)",
                                    account_id, ticket, pair, original_side, actual_lots,
                                    idx + 1, len(acct_fills))
                        direct_acct.close_position(
                            ticket, pair, original_side, actual_lots,
                            session_id=session.get("id", ""), comment=comment
                        )
                    return
                else:
                    logger.warning("[%s] CYCLE: idx=%d >= acct_fills=%d — nothing to close",
                                   account_id, idx, len(acct_fills))
                    return

        # Otherwise close oldest open fill (or limit batch)
        # Filter for batch closing
        eligible_fills = []
        now_epoch = time.time()
        close_limit_done = set()
        if is_limit:
            for clf in session.get("close_limit_fills", []):
                t = clf.get("ticket") if isinstance(clf, dict) else clf
                if t is not None:
                    close_limit_done.add(str(t))
        for fill in fills:
            if fill.get("account") != account_id:
                continue
            ticket = fill.get("ticket")
            if ticket in closed_tickets:
                continue
            if is_limit and str(ticket) in close_limit_done:
                continue  # TP already set — skip to next pending fill
            
            # Age filter for limit orders
            if is_limit and limit_days > 0:
                ts_epoch = fill.get("ts_epoch", 0)
                if ts_epoch:
                    days_held = (now_epoch - ts_epoch) / (24 * 3600)
                    if days_held < limit_days:
                        continue
                        
            eligible_fills.append(fill)

        eligible_fills.sort(key=_fill_sort_key)
        batch_count = int(limit_batch) if is_limit else 1
        processed_count = 0

        # Calculate single limit price for the whole batch
        batch_limit_price = None
        if is_limit and eligible_fills:
            quote = direct_acct.get_quote_direct(pair)
            side_info = session.get("sides", {}).get(account_id, {})
            original_side = side_info.get("action", "buy")
            base_price = (quote.get("bid", 0) if original_side == "buy" else quote.get("ask", 0)) if quote else 0
            is_jpy = "JPY" in pair.upper()
            pip_mult = 1000.0 if is_jpy else 100000.0
            limit_price = base_price + (limit_dist / pip_mult) if original_side == "buy" else base_price - (limit_dist / pip_mult)
            batch_limit_price = round(limit_price, 3 if is_jpy else 5)

        all_placed = True
        any_placed = False

        for fill in eligible_fills:
            if processed_count >= batch_count:
                break

            ticket = fill.get("ticket")
            side_info = session.get("sides", {}).get(account_id, {})
            original_side = side_info.get("action", "buy")

            # Look up actual position volume from broker — MT5 rejects mismatched lots
            actual_lots = fill.get("lots") or lot_size
            ticket_found = False
            try:
                orders = direct_acct._get_open_orders()
                for o in orders:
                    if o.get('Ticket') and int(o['Ticket']) == int(ticket):
                        ticket_found = True
                        if o.get('Lots'):
                            actual_lots = float(o['Lots'])
                        elif o.get('Volume'):
                            actual_lots = float(o['Volume'])
                        break
            except Exception as e:
                logger.error("[%s] Could not look up actual lots for ticket %s: %s",
                             account_id, ticket, e)
                # If we can't check, try anyway
                ticket_found = True

            if not ticket_found:
                # If tracked ticket was not found, check if broker has live open orders for this pair/account
                pair_clean = (pair or "").strip().upper()
                matching_orders = []
                orders = []
                try:
                    orders = direct_acct._get_open_orders()
                    if orders:
                        for o in orders:
                            o_sym = (o.get("Symbol") or o.get("symbol") or "").strip().upper()
                            if o_sym and (o_sym == pair_clean or o_sym.startswith(pair_clean) or pair_clean.startswith(o_sym)):
                                matching_orders.append(o)
                except Exception:
                    pass

                # Collect all other pending (unclosed) tickets for this account in this session
                other_pending_tickets = {
                    str(f.get("ticket")) for f in session.get("fills", [])
                    if f.get("account") == account_id
                    and str(f.get("ticket")) not in {str(t) for t in closed_tickets}
                    and f is not fill
                }

                # Find live orders on the broker not already claimed by another pending fill
                untracked_live_orders = [
                    o for o in matching_orders
                    if str(o.get("Ticket") or o.get("ticket") or "") not in other_pending_tickets
                ]

                if untracked_live_orders:
                    # An untracked live order exists on the broker for this pair!
                    # Map this fill to the untracked live order and close it.
                    live_order = untracked_live_orders[0]
                    live_ticket = live_order.get("Ticket") or live_order.get("ticket")
                    if live_ticket:
                        if live_order.get("Lots"):
                            actual_lots = float(live_order["Lots"])
                        elif live_order.get("Volume"):
                            actual_lots = float(live_order["Volume"])
                        orig_ticket = ticket
                        logger.info("[%s] LIVE-RETRY: Tracked ticket %s not found, mapped to live untracked ticket %s for %s (lots=%s)",
                                    account_id, orig_ticket, live_ticket, pair, actual_lots)
                        print(f"[LIVE-RETRY] {account_id}: ticket {orig_ticket} mapped to live ticket {live_ticket}")
                        fill["ticket"] = live_ticket
                        fill["orig_ticket"] = orig_ticket
                        ticket = live_ticket
                        ticket_found = True
                    else:
                        break
                else:
                    # Either the broker has 0 open orders for this pair, OR all remaining open orders
                    # on the broker already belong to other pending fills.
                    # In either case, THIS specific fill has 0 open positions on the broker.
                    if len(orders) <= 0 and not getattr(direct_acct, "connected", True):
                        logger.warning("[%s] SKIP ABORTED: broker disconnected, not marking ticket %s as closed", account_id, ticket)
                        break

                    reason = "verified-zero: 0 live broker open orders for pair" if not matching_orders else f"verified-gone: all {len(matching_orders)} broker orders match other fills"
                    logger.info("[%s] %s: ticket=%s not on broker — marking fill closed",
                                account_id, "VERIFIED-ZERO" if not matching_orders else "VERIFIED-GONE", ticket)
                    print(f"[{'VERIFIED-ZERO' if not matching_orders else 'VERIFIED-GONE'}] {account_id}: ticket {ticket} not on broker — marking closed ({reason})")
                    session.setdefault("close_fills", []).append({
                        "ticket": ticket, "account": account_id,
                        "time": time.strftime("%Y-%m-%dT%H:%M:%S"),
                        "note": reason
                    })
                    session["closed"][account_id] = session.get("closed", {}).get(account_id, 0) + 1

                    # Check if the OTHER side of the session STILL has live open positions for this pair!
                    sides = session.get("sides", {})
                    for other_acc in sides:
                        if other_acc != account_id:
                            other_closed = session.get("closed", {}).get(other_acc, 0)
                            other_filled = session.get("filled", {}).get(other_acc, 0)
                            if other_closed < other_filled:
                                logger.warning("[%s] HEDGE IMBALANCE DETECTED during close: %s closed fill but %s has remaining open positions! Setting partial_close.",
                                               account_id, account_id, other_acc)
                                print(f"[HEDGE-IMBALANCE-CLOSE] {account_id} completed fill, setting partial_close for {other_acc}")
                                session["status"] = "partial_close"
                    break

            if is_limit:
                logger.info("[%s] CYCLE-LIMIT CLOSE: modifying TP ticket=%s pair=%s side=%s lots=%s TP=%s (batch item %d)",
                            account_id, ticket, pair, original_side, actual_lots, batch_limit_price, processed_count + 1)
                
                res = direct_acct.modify_position_tp(
                    ticket, pair, original_side, actual_lots, batch_limit_price
                )
                
                if isinstance(res, tuple) and not res[0]:
                    logger.warning("[%s] CYCLE-LIMIT: TP modify failed for ticket %s (result=%s)", account_id, ticket, res)
                    all_placed = False
                else:
                    any_placed = True
                    # Mark as 'close_limit_placed' so we don't keep modifying it
                    session.setdefault("close_limit_fills", []).append({
                        "account": account_id,
                        "ticket": ticket,
                        "tp": batch_limit_price,
                        "lots": actual_lots,
                        "ts_epoch": time.time()
                    })
            else:
                logger.info("[%s] CLOSE: ticket=%s pair=%s side=%s lots=%s",
                            account_id, ticket, pair, original_side, actual_lots)
                direct_acct.close_position(
                    ticket, pair, original_side, actual_lots,
                    session_id=session.get("id", ""), comment=comment
                )

            processed_count += 1

        if is_limit:
            if any_placed and all_placed:
                # CYCLE-LIMIT: Mark TP as confirmed so watchdog can take over
                if session.get("action", "").startswith("cycle_limit_"):
                    with self.dd["lock"]:
                        prog = session.get("cycle_progress", {})
                        prog["close_tp_set"] = True
                        prog["close_tp_set_ts"] = time.time()
                        prog["close_tp_confirmed"] = True
                        prog["close_tp_price"] = batch_limit_price
                        session["cycle_progress"] = prog
                    save_fn = self.dd.get("save_sessions")
                    if save_fn:
                        save_fn()
                self.dd["in_flight_commands"].pop((session.get("id", ""), account_id), None)
            else:
                # All failed or partial success - clear in-flight so it retries with fresh price
                logger.warning("[%s] CYCLE-LIMIT: Not all TPs placed successfully, clearing in-flight for retry", account_id)
                self.dd["in_flight_commands"].pop((session.get("id", ""), account_id), None)

    def _load_config(self):
        """Load Direct accounts from config file and connect via bridge."""
        config_path = os.path.join(self.config_dir, self.CONFIG_FILE)
        if not os.path.exists(config_path):
            logger.warning("Config file not found: %s", config_path)
            return

        with open(config_path, "r") as f:
            configs = json.load(f)

        logger.info("Loading %d MT Direct accounts via bridge", len(configs))

        # Tell bridge to load config directly (it handles staggered connects)
        result = _post("/api/config/load", {"path": os.path.abspath(config_path)})
        loaded = result.get("loaded", 0)
        logger.info("Bridge loaded %d accounts", loaded)

        # Create local MtBridgeAccount wrappers for each
        for account_id, cfg in configs.items():
            acct = MtBridgeAccount(account_id, cfg, self.dd)
            # Bridge handles staggered async connects; we start the Python-side
            # heartbeat immediately so it will pick up the connection once the
            # bridge finishes the handshake.  The heartbeat skips position pushes
            # until connected=True, so no stale data from a previous session
            # will be injected during the startup window.
            acct._running = True
            acct._start_heartbeat()
            self.accounts[account_id] = acct

    def save_config(self):
        """Save config — Python is the authoritative source."""
        config_path = os.path.join(self.config_dir, self.CONFIG_FILE)

        # Sanity check: refuse to overwrite if self.accounts is empty or severely truncated
        if not self.accounts:
            if os.path.exists(config_path) and os.path.getsize(config_path) > 10:
                logger.warning("MtBridgeManager.save_config: self.accounts is empty, refusing to overwrite non-empty %s", config_path)
                return
        elif os.path.exists(config_path) and os.path.getsize(config_path) > 100:
            try:
                with open(config_path, "r") as f:
                    disk_cfg = json.load(f)
                if isinstance(disk_cfg, dict) and len(disk_cfg) > 5:
                    if len(self.accounts) < len(disk_cfg) / 2:
                        logger.error(
                            "MtBridgeManager.save_config: Refusing to save %d accounts when disk file has %d accounts! (Safety guard triggered)",
                            len(self.accounts), len(disk_cfg)
                        )
                        return
            except Exception as _e:
                logger.warning("MtBridgeManager.save_config: Failed to inspect existing config for count validation: %s", _e)

        # 1. Write JSON directly from Python -- authoritative on restart
        _configs = {aid: a.config for aid, a in self.accounts.items()}
        try:
            import tempfile as _tmpfile, shutil as _shutil
            _dir = os.path.dirname(os.path.abspath(config_path))
            # Auto-backup: snapshot current file to .bak before overwriting.
            _bak = config_path + ".bak"
            if os.path.exists(config_path) and os.path.getsize(config_path) > 10:
                try:
                    _shutil.copy2(config_path, _bak)
                except Exception as _be:
                    logger.warning("MtBridgeManager.save_config: failed to write backup: %s", _be)
            with _tmpfile.NamedTemporaryFile("w", dir=_dir, delete=False, suffix=".tmp") as _tf:
                json.dump(_configs, _tf, indent=2)
                _tmp = _tf.name
            try:
                os.replace(_tmp, config_path)
            except Exception:
                if os.path.exists(_tmp): os.unlink(_tmp)
                raise
            logger.info("MtBridgeManager: saved %d accounts to %s", len(_configs), config_path)
        except Exception as _e:
            logger.error("Failed to save MT Bridge config: %s", _e)

        # 2. Also sync to bridge in-memory state
        for account_id, acct in self.accounts.items():
            cfg = {
                "id": account_id,
                "platform": acct.config.get("type", acct.config.get("platform", "mt5")),
                "login": int(acct.config.get("login", 0)),
                "password": str(acct.config.get("password", "")),
                "server": str(acct.config.get("server", "")),
                "port": int(acct.config.get("port", 443)),
                "label": acct.config.get("label", ""),
                "autoConnect": acct.config.get("auto_connect_start", True),
                "lotMultiplier": acct.config.get("lot_multiplier", 100000),
                "extra": acct.config,
            }
            _put(f"/api/accounts/{account_id}", cfg)

    def add_account(self, account_id, config, save=True, auto_connect=True):
        """Add a new MT Direct account. Returns True on success."""
        if account_id in self.accounts:
            return False

        acct = MtBridgeAccount(account_id, config, self.dd)
        self.accounts[account_id] = acct

        cfg = {
            "id": account_id,
            "platform": config.get("type", config.get("platform", "mt5")),
            "login": int(config.get("login", 0)),
            "password": str(config.get("password", "")),
            "server": str(config.get("server", "")),
            "port": int(config.get("port", 443)),
            "label": config.get("label", ""),
            "autoConnect": config.get("auto_connect_start", True),
            "lotMultiplier": config.get("lot_multiplier", 100000),
            "extra": config,
        }
        _post("/api/accounts", cfg)

        if auto_connect:
            acct.start()
        if save:
            self.save_config()
        return True

    def remove_account(self, account_id):
        """Stop and remove a Direct account. Returns True on success."""
        if account_id in self.accounts:
            self.accounts[account_id].stop()
            del self.accounts[account_id]
        _delete(f"/api/accounts/{account_id}")
        # Persist the removal so the account does not reappear on restart
        self.save_config()
        # Clean up stale dashboard data
        self.dd.get("ea_account_info", {}).pop(account_id, None)
        self.dd.get("ea_heartbeats", {}).pop(account_id, None)
        return True

    def connect_account(self, account_id):
        """Connect a specific account. Returns (ok, error_msg) tuple."""
        acct = self.accounts.get(account_id)
        if not acct:
            return False, "Account not found"
        ok = acct.start()
        if ok:
            return True, None
        return False, acct._last_error or "Connection failed (unknown error)"

    def disconnect_account(self, account_id):
        """Disconnect a specific account. Returns True on success."""
        if account_id in self.accounts:
            self.accounts[account_id].stop()
            return True
        return False

    def get_status(self):
        """Get status of all Direct accounts. Same shape as MTDirectManager."""
        result = {}
        for acct_id, acct in self.accounts.items():
            info = self.dd.get("ea_account_info", {}).get(acct_id, {})
            pos = info.get("positions", {})
            pos_count = len(pos) if isinstance(pos, dict) else 0
            # Compute totals from position data
            t_pnl = info.get("total_pnl")
            t_swap = info.get("total_swap")
            t_lots = info.get("total_lots")
            if t_pnl is None and isinstance(pos, dict):
                t_pnl = sum(p.get("profit", 0) + p.get("swap", 0) for p in pos.values())
            if t_swap is None and isinstance(pos, dict):
                t_swap = sum(p.get("swap", 0) for p in pos.values())
            if t_lots is None and isinstance(pos, dict):
                # Signed lots: type 0 (buy) = positive, type 1 (sell) = negative
                t_lots = sum(p.get("lots", 0) if p.get("type") == 0 else -p.get("lots", 0)
                             for p in pos.values())
            result[acct_id] = {
                "label": acct.label,
                "type": acct.conn_type,
                "connected": acct.connected,
                "balance": info.get("balance") if acct.connected else None,
                "equity": info.get("equity") if acct.connected else None,
                "margin": info.get("margin") if acct.connected else None,
                "leverage": info.get("leverage"),
                "total_pnl": round(t_pnl, 2) if (acct.connected and t_pnl is not None) else None,
                "total_swap": round(t_swap, 2) if (acct.connected and t_swap is not None) else None,
                "total_lots": round(t_lots, 2) if (acct.connected and t_lots is not None) else None,
                "positions": pos_count if acct.connected else None,
                "positions_unknown": not acct.connected,
                "server": acct.config.get("server", ""),
                "login": acct.config.get("login", ""),
                "last_error": acct._last_error,
                "group_label": acct.config.get("group_label"),
                "alert_email": acct.config.get("alert_email"),
                "alert_telegram": acct.config.get("alert_telegram"),
                "auto_connect_start": acct.config.get("auto_connect_start", True),
                "swapfree": acct.config.get("swapfree", False),
                "stop_out_level": acct.config.get("stop_out_level"),
                "account_currency": acct.config.get("account_currency") or info.get("account_currency") or info.get("currency"),
            }
        return result

    def stop(self):
        """Stop all accounts."""
        self._running = False
        for acct in self.accounts.values():
            acct.stop()

