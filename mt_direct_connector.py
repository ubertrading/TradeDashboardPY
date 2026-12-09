#!/usr/bin/env python3
"""
mt_direct_connector.py — MT4/MT5 Direct API Connector

Connects directly to MetaTrader broker servers using .NET DLLs
(MT4ServerAPI.dll / mt5api.dll) via pythonnet, bypassing the terminal.

Follows the same integration pattern as fix_connector.py:
- Feeds quotes/account data into ea_account_info + ea_heartbeats
- Uses _should_issue_command() for trade decisions
- Reports fills/closes through the standard trade_result endpoint
"""

import os
import sys
import re
import json
import time
import logging
import threading
from datetime import datetime

logger = logging.getLogger("mt_direct")

# ─── .NET interop via pythonnet ─────────────────────────────────────────────
_clr_loaded = False
_mt4_asm = None
_mt5_asm = None
_clr_lock = threading.Lock()  # Global lock: pythonnet is NOT thread-safe for .NET iteration
# Separate locks for MT4 and MT5 connection serialization.
# MT4 (MT4ServerAPI.dll) and MT5 (mt5api.dll) have isolated DLL namespaces
# and memory spaces. Running MT4 and MT5 connection batches concurrently
# cuts startup time significantly while maintaining single-account serialization
# within each platform.
#
# Per-server MT5 locks: accounts on DIFFERENT broker servers connect in parallel;
# accounts on the SAME server still serialize to avoid shared MT5API static state.
_mt4_connect_lock = threading.Lock()
_mt5_server_locks_lock = threading.Lock()   # Protects the dict itself
_mt5_server_locks: dict = {}                # server_key -> threading.Lock()

def _get_mt5_server_lock(server: str) -> threading.Lock:
    """Return (creating if needed) a per-server connect lock for MT5."""
    key = server.lower().strip()
    with _mt5_server_locks_lock:
        if key not in _mt5_server_locks:
            _mt5_server_locks[key] = threading.Lock()
        return _mt5_server_locks[key]

# Legacy alias kept for any external references — maps to a dummy lock that is
# never actually acquired (per-server locks are used in start() instead).
_mt5_connect_lock = threading.Lock()
_mt_connect_lock = _mt5_connect_lock  # Backwards compatibility alias
DLL_DIR = os.path.join(os.path.dirname(os.path.abspath(__file__)), "MT-DLLS")

# ─── Per-platform callback suppression gates ────────────────────────────────
# Default OPEN (set). Cleared during connection init to prevent .NET callbacks
# from dispatching through pythonnet while CLR reflection is in progress.
# Split per-platform: MT4 callbacks don't need suppression during MT5 connects.
_mt4_init_gate = threading.Event()
_mt4_init_gate.set()
# Per-account set of account_ids currently inside Connect() — replaces the
# single _mt5_init_gate so that accounts on different servers don't block each
# other's heartbeats. _mt5_init_gate is retained as a compat shim that reads
# from this set.
_mt5_connecting_accounts: set = set()
_mt5_connecting_lock = threading.Lock()  # Protects _mt5_connecting_accounts

class _MT5InitGateCompat:
    """Compat shim: behaves like threading.Event but reflects the per-account
    connecting set. is_set() returns True only when no MT5 account is currently
    in Connect(). set()/clear() are kept for legacy call sites that pass a
    specific account_id to the real helpers."""
    def is_set(self):
        with _mt5_connecting_lock:
            return len(_mt5_connecting_accounts) == 0
    def set(self):
        pass   # No-op — real set/clear is done via _mt5_gate_enter/_exit
    def clear(self):
        pass   # No-op

_mt5_init_gate = _MT5InitGateCompat()

def _mt5_gate_enter(account_id: str):
    """Mark account_id as currently connecting (suppresses its heartbeat)."""
    with _mt5_connecting_lock:
        _mt5_connecting_accounts.add(account_id)

def _mt5_gate_exit(account_id: str):
    """Mark account_id as done connecting (re-enables its heartbeat)."""
    with _mt5_connecting_lock:
        _mt5_connecting_accounts.discard(account_id)

def _mt5_account_is_connecting(account_id: str) -> bool:
    """True while account_id is inside Connect() (heartbeats should pause)."""
    with _mt5_connecting_lock:
        return account_id in _mt5_connecting_accounts

def _is_init_gate_set():
    """True when no account (MT4 or MT5) is actively connecting.
    MT4 and MT5 share the same CLR thread pool in pythonnet, so all background
    heartbeats must pause while any account is in Connect() handshake.
    """
    return _mt4_init_gate.is_set() and _mt5_init_gate.is_set()

# Flag set while initial batch connection is running to defer heavy history/statement downloads
_is_batch_connecting = False
# Event that is cleared at startup (while batch is running) and set when batch finishes.
# Use wait_for_initial_connect() to block until startup connect attempt is fully done.
_batch_connect_done = threading.Event()
_batch_connect_done.set()  # Default set (no batch running). Cleared by _batch_connect.

def is_startup_connecting():
    """Return True if the initial startup batch connect is still in progress.
    Alert loops and order-query loops should skip their work while this is True."""
    return _is_batch_connecting

def wait_for_initial_connect(timeout=600):
    """Block until the initial startup batch connect has finished (or timeout).
    Returns True when the batch is done, False if timed out.
    Safe to call from any thread — has no effect if called after startup is already done."""
    return _batch_connect_done.wait(timeout=timeout)

# ─── Quote-driven command loop wakeup ────────────────────────────────────
# Signaled by any MT4/MT5 _on_quote callback so the command loop wakes
# immediately on tick arrival instead of blind polling.
_quote_wakeup = threading.Event()

# ─── Heartbeat throttle ─────────────────────────────────────────────────────
# Fully serializes Python→.NET API calls (GetQuote / GetOpenedOrders) across
# all heartbeat threads.  With 25+ accounts, even 2-3 concurrent calls cause
# CLR corruption: the library's internal CalcProfit task runs unsafe memcpy
# on order objects (OrderProfit.UpdateSymbolTick) concurrently with our
# GetOpenedOrders iteration of the same collection.  Using a mutex (sem=1)
# eliminates the race at the cost of slightly slower heartbeat throughput.
import random as _random
_heartbeat_sem = threading.Semaphore(1)

# C# QuoteBuffer shim instance — initialized in _load_clr() if QuoteBuffer.dll exists
_quote_buffer = None

# Currencies recognized as valid Forex pairs (base + quote)
_FX_CURRENCIES = {
    "USD", "EUR", "GBP", "CHF", "JPY", "AUD", "CAD", "NZD",
    "SGD", "HKD", "NOK", "SEK", "ZAR", "MXN", "PLN", "TRY",
    "HUF", "CZK", "CNH", "XAU", "XAG"
}

def _is_forex_or_tracked(sym_str, tracked_set=None):
    """Return True if symbol is an explicit tracked instrument or a standard Forex pair.
    Filters out hundreds of stock CFDs (AAPL, TSLA, etc.) to prevent CPU starvation."""
    s = str(sym_str).strip().upper()
    if not s:
        return False
    if tracked_set and s in tracked_set:
        return True
    clean = "".join(c for c in s if c.isalnum())
    if tracked_set and (clean in tracked_set or clean[:6] in tracked_set):
        return True
    if len(clean) >= 6 and clean[:3] in _FX_CURRENCIES and clean[3:6] in _FX_CURRENCIES:
        return True
    return False


# ─── Active account registry for connection-time callback pause/resume ──────
# Tracks all accounts with active .NET event subscriptions.  Before each new
# connection init, _pause_all_callbacks() physically unsubscribes every
# registered account's .NET event handlers.  After init completes,
# _resume_all_callbacks() re-subscribes them.  This prevents .NET from
# dispatching ANY callbacks through pythonnet during type/assembly loading.
_registered_accounts = []
_registry_lock = threading.Lock()


def extract_fee_symbol(comment, deal_symbol=""):
    """Extract symbol(s) from storage fee or fee comment if deal symbol is missing or generic."""
    if deal_symbol and deal_symbol.upper() != "FEES":
        return deal_symbol.upper().strip()
    if not comment:
        return "FEES"
    # Check for multiple symbols in comment (e.g. Storage Fees USDCHF. 71.00 GBPCHF. 50.00)
    pat = re.compile(r'([A-Za-z]{3,}[A-Za-z0-9._/-]*)[.\s]+([0-9]+(?:\.[0-9]*)?)')
    ignore_words = {'STORAGE', 'FEES', 'HOLDING', 'DAYS', 'CHARGE', 'DEBIT', 'CREDIT', 'FOR', 'TOTAL'}
    symbols = []
    for s, _ in pat.findall(str(comment)):
        clean = s.strip()
        if clean.upper().rstrip('.') not in ignore_words and any(c.isalpha() for c in clean):
            u = clean.upper()
            if u not in symbols:
                symbols.append(u)
    if len(symbols) > 1:
        return " ".join(symbols)
    if len(symbols) == 1:
        return symbols[0]

    # Match: Storage Fees [optional Ndays] <SYMBOL> [optional volume]
    m = re.search(r'(?:storage|holding)\s+fees?\s+(?:\d+\s*days?\s+)?([A-Za-z0-9._/-]+)', str(comment), re.IGNORECASE)
    if m:
        sym = m.group(1).strip()
        if any(c.isalpha() for c in sym) and sym.upper().rstrip('.') not in ignore_words:
            return sym.upper()
    # Match generic: Fee [for] <SYMBOL>
    m2 = re.search(r'fees?\s+(?:for\s+)?([A-Za-z0-9._/-]+)', str(comment), re.IGNORECASE)
    if m2:
        sym = m2.group(1).strip()
        if any(c.isalpha() for c in sym) and sym.upper() not in ("DEBIT", "CREDIT", "CHARGE", "FOR") and sym.upper().rstrip('.') not in ignore_words:
            return sym.upper()
    return "FEES"



def _pause_all_callbacks():

    """Unsubscribe .NET event handlers from ALL registered accounts."""
    with _registry_lock:
        for acct in _registered_accounts:
            try:
                acct._unsubscribe_events()
            except Exception:
                pass
    logger.info("Paused .NET callbacks on %d account(s)", len(_registered_accounts))


def _resume_all_callbacks():
    """Re-subscribe .NET event handlers on ALL registered accounts.
    Uses staggered re-subscription (0.5s between each) to prevent a
    thundering herd of .NET thread pool work items that crash the CLR
    when ManualResetEvent objects are created concurrently."""
    with _registry_lock:
        count = len(_registered_accounts)
        for i, acct in enumerate(_registered_accounts):
            try:
                acct._subscribe_events()
            except Exception:
                pass
            # Stagger re-subscription to avoid overwhelming .NET thread pool
            # 3s per account — 0.5s was too aggressive, causing CLR corruption
            # when ManualResetEvent + RoundBidAsk collide on the thread pool
            if i < count - 1:
                time.sleep(3)
    logger.info("Resumed .NET callbacks on %d account(s)", count)


def _register_account(acct):
    with _registry_lock:
        if acct not in _registered_accounts:
            _registered_accounts.append(acct)


def _unregister_account(acct):
    with _registry_lock:
        try:
            _registered_accounts.remove(acct)
        except ValueError:
            pass

# ─── Auto-reconnect constants ───────────────────────────────────────────────
RECONNECT_BASE_DELAY = 5      # initial wait (seconds)
RECONNECT_MAX_DELAY  = 30     # cap (30s max — faster recovery without long idle gaps)
RECONNECT_BACKOFF    = 1.5    # multiplier per failed attempt (5s -> 7s -> 11s -> 16s -> 25s -> 30s)


def _parse_open_time(ot):
    """Robustly parse a .NET DateTime (or its string representation) into a UTC epoch,
    adjusting naive broker time (EET/EEST) by 7 hours to align with New York rollover calculations.
    Returns epoch (int) or None on failure."""
    from datetime import datetime as _dt, timedelta
    try:
        from zoneinfo import ZoneInfo
        NY_TZ = ZoneInfo("America/New_York")
    except ImportError:
        import pytz
        NY_TZ = pytz.timezone("America/New_York")

    # If it's a .NET DateTime object, try extracting Ticks directly
    if not isinstance(ot, str):
        try:
            ticks = getattr(ot, 'Ticks', None)
            if ticks:
                broker_epoch = int((int(ticks) - 621355968000000000) / 10000000)
                dt = _dt.utcfromtimestamp(broker_epoch)
                dt_ny = dt - timedelta(hours=7)
                dt_ny = dt_ny.replace(tzinfo=NY_TZ)
                return int(dt_ny.timestamp())
        except Exception:
            pass

    s = str(ot).strip().replace("T", " ").rstrip("Z")
    if not s:
        return None

    import re
    # Strip fractional seconds like .123456 at the end of the time string
    s = re.sub(r'\.\d+(?=\s*$|\s*[a-zA-Z]+$)', '', s)

    # MT5 APIs sometimes return TimeCreate as an integer (Unix timestamp in broker time)
    if s.isdigit() and len(s) >= 9:
        try:
            broker_epoch = int(s)
            dt = _dt.utcfromtimestamp(broker_epoch)
            dt_ny = dt - timedelta(hours=7)
            dt_ny = dt_ny.replace(tzinfo=NY_TZ)
            return int(dt_ny.timestamp())
        except Exception:
            pass

    # Try multiple date formats
    _FORMATS = [
        '%Y-%m-%d %H:%M:%S',    # ISO: 2026-03-30 01:43:22
        '%Y.%m.%d %H:%M:%S',    # Dot: 2026.03.30 01:43:22
        '%Y/%m/%d %H:%M:%S',    # Slash: 2026/03/30 01:43:22
        '%m/%d/%Y %I:%M:%S %p', # US 12h: 3/30/2026 1:43:22 AM
        '%m/%d/%Y %H:%M:%S',    # US 24h: 03/30/2026 01:43:22
        '%d/%m/%Y %H:%M:%S',    # EU: 30/03/2026 01:43:22
        '%d.%m.%Y %H:%M:%S',    # EU dot: 30.03.2026 01:43:22
    ]
    for fmt in _FORMATS:
        try:
            parsed = _dt.strptime(s, fmt)
            dt_ny = parsed - timedelta(hours=7)
            dt_ny = dt_ny.replace(tzinfo=NY_TZ)
            return int(dt_ny.timestamp())
        except ValueError:
            continue
    logger.warning("_parse_open_time: could not parse %r", s)
    return None


def _load_clr():
    """Load pythonnet and the MT DLLs. Call once at startup."""
    global _clr_loaded, _mt4_asm, _mt5_asm
    if _clr_loaded:
        return True
    try:
        # pythonnet 3.x requires explicit runtime load before import clr.
        # Track whether ANY runtime backend succeeded -- if not, we must abort
        # before calling import clr, because importing the stub without an
        # initialized runtime produces cryptic per-connect errors like
        # "module 'clr' has no attribute '_add_pending_namespaces'".
        _runtime_loaded = False
        try:
            from pythonnet import load as _pn_load
            _pn_load("coreclr")
            logger.info("pythonnet 3.x runtime loaded (coreclr)")
            _runtime_loaded = True
        except ImportError:
            # pythonnet 2.x -- no explicit load needed, import clr is enough
            _runtime_loaded = True
        except RuntimeError as e:
            if "already" in str(e).lower():
                _runtime_loaded = True  # Runtime already loaded, that's fine
            else:
                # coreclr failed -- try .NET Framework runtime instead
                try:
                    from pythonnet import load as _pn_load2
                    _pn_load2("netfx")
                    logger.info("pythonnet 3.x runtime loaded (netfx)")
                    _runtime_loaded = True
                except Exception as e2:
                    logger.warning("pythonnet runtime load warning: %s / %s", e, e2)
        except Exception as e:
            # Try netfx as fallback
            try:
                from pythonnet import load as _pn_load3
                _pn_load3("netfx")
                logger.info("pythonnet 3.x runtime loaded (netfx fallback)")
                _runtime_loaded = True
            except Exception as e2:
                logger.warning("pythonnet runtime load warning: %s / %s", e, e2)

        if not _runtime_loaded:
            # Runtime load failed for both coreclr and netfx.
            # Proceeding to 'import clr' would return an uninitialized stub
            # that crashes on every clr.AddReference() call with
            # "module 'clr' has no attribute '_add_pending_namespaces'".
            # Raise now so _load_clr() returns False cleanly and the caller
            # can surface a single, actionable error instead.
            raise RuntimeError(
                "pythonnet .NET runtime could not be loaded (both coreclr and netfx failed). "
                "Ensure the .NET 8 Runtime is installed: https://aka.ms/dotnet/8.0/dotnet-runtime-win-x64.exe"
            )

        import clr  # pythonnet
        logger.info("pythonnet clr imported successfully")

        # Verify the CLR is actually functional before proceeding.
        # An uninitialized stub (runtime failed to load) will be missing
        # AddReference and other internal attributes.
        if not hasattr(clr, "AddReference"):
            raise RuntimeError(
                "pythonnet clr module is missing AddReference -- the .NET runtime "
                "did not initialize correctly. Check that the .NET 8 Runtime is installed."
            )

        # Add DLL directory to path
        import sys as _sys
        if DLL_DIR not in _sys.path:
            _sys.path.append(DLL_DIR)

        mt4_path = os.path.join(DLL_DIR, "MT4ServerAPI.dll")
        mt5_path = os.path.join(DLL_DIR, "mt5api.dll")

        if os.path.exists(mt4_path):
            try:
                clr.AddReference(mt4_path)
                _mt4_asm = True
                logger.info("Loaded MT4ServerAPI.dll from %s", mt4_path)
                # Pre-import to avoid pythonnet concurrent import crash in parallel connect threads
                try:
                    import mtapi.mt4
                except Exception:
                    pass
            except Exception as e:
                logger.error("Failed to load MT4ServerAPI.dll: %s", e)
        else:
            logger.warning("MT4ServerAPI.dll not found at %s", mt4_path)

        if os.path.exists(mt5_path):
            try:
                clr.AddReference(mt5_path)
                _mt5_asm = True
                logger.info("Loaded mt5api.dll from %s", mt5_path)
                # Pre-import to avoid pythonnet concurrent import crash in parallel connect threads
                try:
                    import mtapi.mt5
                except Exception:
                    pass
            except Exception as e:
                logger.error("Failed to load mt5api.dll: %s", e)
        else:
            logger.warning("mt5api.dll not found at %s", mt5_path)

        # Load QuoteBuffer shim — handles .NET events natively in C#
        # to avoid CLR corruption (0x80131506) from pythonnet's event dispatch
        qb_path = os.path.join(DLL_DIR, "QuoteBuffer.dll")
        if os.path.exists(qb_path):
            try:
                clr.AddReference(qb_path)
                from QuoteBufferLib import QuoteBuffer as _QBClass
                global _quote_buffer
                _quote_buffer = _QBClass()
                logger.info("QuoteBuffer.dll loaded — C# event shim active")
            except Exception as e:
                logger.error("Failed to load QuoteBuffer.dll: %s", e)
        else:
            logger.warning("QuoteBuffer.dll not found at %s — running in polling-only mode", qb_path)

        _clr_loaded = True
        return True
    except ImportError as e:
        logger.error("pythonnet not installed: %s. Install with: pip install pythonnet", e)
        return False
    except Exception as e:
        err_str = str(e).lower()
        # Distinguish missing .NET runtime from other CLR issues so the log is actionable.
        if any(kw in err_str for kw in ("coreclr", "runtime", "clr", "dotnet", "net framework")):
            logger.error(
                "Failed to initialize .NET CLR: %s (%s). "
                "This usually means the .NET 8 Runtime is not installed on this server. "
                "Download it from: https://aka.ms/dotnet/8.0/dotnet-runtime-win-x64.exe",
                e, type(e).__name__,
            )
        else:
            logger.error("Failed to load MT DLLs: %s (%s)", e, type(e).__name__)
        return False



# ─── Normalize ticket (same as dashboard) ───────────────────────────────────
def _normalize_ticket(t):
    """Handle 32-bit overflow for MT4 tickets."""
    try:
        v = int(t)
        if v < 0:
            v = v + (1 << 32)
        return v
    except (ValueError, TypeError):
        return t


# ─── MT4 Direct Account ────────────────────────────────────────────────────
class MT4DirectAccount:
    """
    Wraps TradingAPI.MT4Server.QuoteClient + OrderClient.
    Provides connect, quotes, positions, and trade execution.
    """

    def __init__(self, account_id, config, dashboard_data):
        self.account_id = str(account_id)
        self.config = config
        self.dd = dashboard_data
        self.label = config.get("label", f"MT4-{account_id}")
        self.conn_type = "mt4_direct"
        self.lot_divisor = config.get("lot_divisor", 1.0)

        self._client = None  # QuoteClient instance
        self._order_client = None  # OrderClient instance
        self._connected = False
        self._running = False
        self._lock = threading.Lock()
        self._quote_thread = None
        self._last_error = None
        self._events_subscribed = False
        self._order_update_pending = threading.Event()  # Flag for deferred order refresh

        # Auto-reconnect state
        self._reconnect_delay = RECONNECT_BASE_DELAY
        self._reconnect_attempt = 0

        # Per-symbol quote cache — populated by _push_account_info (CLR-safe thread),
        # read by get_symbol_info (Flask thread, no CLR calls)
        self._symbol_cache = {}  # {"USDCHF": {"bid": ..., "ask": ..., "spread": ...}}

    @property
    def connected(self):
        return self._connected

    def _subscribe_events(self):
        """Subscribe to .NET events via C# QuoteBuffer shim.
        All handlers run as pure .NET delegates — no pythonnet dispatch."""
        if self._events_subscribed or not self._client or not self._connected:
            return
        global _quote_buffer
        if _quote_buffer is not None:
            try:
                target = (self.dd.get("ea_account_info", {}).get(self.account_id, {}).get("symbol", "") or "")
                _quote_buffer.SubscribeMT4(self._client, self.account_id, target)
                self._events_subscribed = True
                logger.info("[%s] Events subscribed via C# QuoteBuffer (symbol=%s)", self.account_id, target)
            except Exception as e:
                logger.warning("[%s] Failed to subscribe via QuoteBuffer: %s", self.account_id, e)
        else:
            logger.info("[%s] QuoteBuffer not available — polling-only mode", self.account_id)

    def _unsubscribe_events(self):
        """Unsubscribe .NET event handlers. Safe to call multiple times."""
        if not self._events_subscribed or not self._client:
            return
        # Remove from QuoteBuffer FIRST (C# side) — this stops new callbacks
        # from being dispatched before we touch the .NET event list, preventing
        # the CLR access violation from concurrent OnQuote dispatch.
        global _quote_buffer
        if _quote_buffer is not None:
            try:
                _quote_buffer.RemoveAccount(self.account_id)
            except Exception:
                pass
        # Brief yield so any in-flight C# callback completes before we
        # modify the delegate list.
        time.sleep(0.05)
        try:
            self._client.OnQuote -= self._on_quote
        except Exception:
            pass
        try:
            self._client.OnOrderUpdate -= self._on_order_update
        except Exception:
            pass
        try:
            self._client.OnDisconnect -= self._on_disconnect
        except Exception:
            pass
        self._events_subscribed = False

    def _deferred_subscribe(self):
        """Subscribe .NET events via C# QuoteBuffer.
        With QuoteBuffer handling events natively in C#, no deferral needed —
        subscribe immediately. The C# handlers are thread-safe and don't
        involve pythonnet dispatch."""
        if self._connected and self._running:
            if _quote_buffer is not None:
                try:
                    _quote_buffer.CheckAndClearDisconnect(self.account_id)
                except Exception:
                    pass
            self._subscribe_events()
            logger.info("[%s] Events subscribed (immediate via QuoteBuffer)", self.account_id)

    def start(self):
        """Connect to the MT4 server."""
        self._last_error = None
        # Mark running BEFORE attempting connect so the heartbeat thread
        # always starts — it handles auto-reconnect on failure.
        self._running = True
        if not _load_clr():
            self._last_error = (
                "pythonnet CLR failed to initialize — check server logs for details. "
                "Ensure .NET 8 Runtime is installed: "
                "https://aka.ms/dotnet/8.0/dotnet-runtime-win-x64.exe"
            )
            logger.error("[%s] Cannot start — %s", self.account_id, self._last_error)
            return False


        try:
            from TradingAPI.MT4Server import QuoteClient, Op, PlacedType
            import System
            import hashlib
            import subprocess

            login = int(self.config["login"])
            password = str(self.config["password"])
            server = str(self.config["server"])
            port = int(self.config.get("port", 443))

            # Ensure LoginId.dll is findable: add DLL_DIR to system PATH
            if DLL_DIR not in os.environ.get("PATH", ""):
                os.environ["PATH"] = DLL_DIR + os.pathsep + os.environ.get("PATH", "")

            # Step 1: Use 4-arg constructor to initialize internal state
            # (will fail to connect because HardwareId can't be generated from
            # the dead loginid-mt4.mtapi.io service, but internal state is set up)
            logger.info("[%s] Connecting to MT4 server %s:%d ...", self.account_id, server, port)
            # Serialize connection init — .NET MT API has shared static buffers
            # Gate suppresses heartbeat + callback processing on the Python side
            # during connect. We do NOT pause/resume other accounts' .NET event
            # handlers — doing so corrupts their IO completion ports.
            with _mt4_connect_lock:
                _mt4_init_gate.clear()
                logger.info("[%s] Gate closed for connection init", self.account_id)

                # Tear down any previous client under the connect lock with the gate closed
                self._cleanup_for_reconnect()

                # Brief settle — QuoteBuffer handles events in C# so no
                # callback collision risk, but serialized connect still needed
                # for MT4 API's shared static buffers.
                time.sleep(0.5)

                self._client = QuoteClient(login, password, server, port)

                if self._client is None:
                    self._last_error = "QuoteClient constructor returned None — .NET resources may not have been fully released. Try again."
                    logger.error("[%s] %s", self.account_id, self._last_error)
                    _mt4_init_gate.set()
                    return False

                if not self._client.Connected:
                    # Step 2: Generate HardwareId unique per account
                    # Mix machine UUID + account login so each instance gets its own ID
                    try:
                        r = subprocess.run(
                            ['powershell', '-c', '(Get-CimInstance Win32_ComputerSystemProduct).UUID'],
                            capture_output=True, text=True, timeout=5)
                        machine_uuid = r.stdout.strip()
                        unique_seed = f"{machine_uuid}:{self.account_id}"
                        hwid_bytes = hashlib.md5(unique_seed.encode()).digest()
                        arr = System.Array.CreateInstance(System.Byte, len(hwid_bytes))
                        for i, b in enumerate(hwid_bytes):
                            arr[i] = System.Byte(b)
                        self._client.HardwareId = arr
                        logger.info("[%s] Generated unique HardwareId (machine+account)", self.account_id)
                    except Exception as e:
                        logger.warning("[%s] Could not generate HardwareId: %s", self.account_id, e)

                    # Step 3: Re-set credentials and reconnect with valid HardwareId
                    self._client.User = login
                    self._client.Password = password
                    self._client.Host = server
                    self._client.Port = port
                    try:
                        self._client.Disconnect()
                        time.sleep(0.5)
                    except Exception:
                        pass
                    self._client.Connect()

                # Try to get OrderClient — multiple approaches
                self._order_client = self._client.OrderClient
                if not self._order_client:
                    # Try OrderClientSafe
                    self._order_client = getattr(self._client, 'OrderClientSafe', None)
                if not self._order_client:
                    # Try creating OrderClient from the namespace
                    try:
                        from TradingAPI.MT4Server import OrderClient as MT4OrderClient
                        self._order_client = MT4OrderClient(self._client)
                        logger.info("[%s] Created OrderClient from constructor", self.account_id)
                    except Exception as oe:
                        logger.warning("[%s] OrderClient constructor failed: %s", self.account_id, oe)
                if not self._order_client:
                    # Log all properties containing 'Order' or 'Client'
                    try:
                        order_attrs = [a for a in dir(self._client) if 'Order' in a or 'Client' in a or 'Trade' in a]
                        logger.info("[%s] Available order-related attrs: %s", self.account_id, order_attrs)
                    except Exception:
                        pass
                self._connected = self._client.Connected
                self._running = True
                logger.info("[%s] OrderClient=%s connected=%s", self.account_id, 
                            type(self._order_client).__name__ if self._order_client else None,
                            self._connected)

                if self._connected:
                    logger.info("[%s] Connected! Account: %s Balance: %.2f Equity: %.2f Leverage: 1:%d",
                                self.account_id, self._client.AccountName,
                                self._client.AccountBalance, self._client.AccountEquity,
                                self._client.AccountLeverage)

                    # Initial data push (no events yet — safe)
                    self._push_account_info()
                    self._push_positions()

                    # Register for callback management, then subscribe events
                    _register_account(self)
                else:
                    # Try to extract more details from the client object
                    err_detail = ""
                    try:
                        for attr in dir(self._client):
                            if 'error' in attr.lower() or 'message' in attr.lower() or 'reason' in attr.lower():
                                try:
                                    val = getattr(self._client, attr)
                                    if val is not None and not callable(val):
                                        err_detail += f" {attr}={val}"
                                except Exception:
                                    pass
                    except Exception:
                        pass
                    self._last_error = f"Connection failed (Connected=False){err_detail} — check server/login/password"
                    logger.error("[%s] %s", self.account_id, self._last_error)
                    # Log all available properties for debugging
                    try:
                        diag_attrs = ['ServerName', 'ServerBuild', 'HardwareId', 'SoftId',
                                      'LoginIdExPath', 'LoginIdTimeoutMs', 'IsInvestor',
                                      'User', 'AccountName', 'ServerTime', 'ConnectTime',
                                      'Host', 'Port', 'Id']
                        for a in diag_attrs:
                            try:
                                val = getattr(self._client, a, '???')
                                logger.info("[%s] %s = %s", self.account_id, a, val)
                            except Exception:
                                pass
                    except Exception:
                        pass

                # Brief settle — QuoteBuffer eliminates callback collision risk
                time.sleep(0.5)

                # DO NOT subscribe events inside the lock — deferring to a
                # background thread prevents callback traffic from colliding
                # with the next account's ConnectThread.LoadSymbols on the
                # shared .NET thread pool (deterministic crash prevention).

                # Open gate — settle complete, safe for heartbeats
                _mt4_init_gate.set()
                logger.info("[%s] Gate opened (heartbeats may resume)", self.account_id)

            # If not in batch connect, subscribe events and start heartbeat immediately.
            # During batch connect, this is deferred to after the entire batch finishes.
            if not _is_batch_connecting:
                if self._connected:
                    if _quote_buffer is not None:
                        try:
                            _quote_buffer.CheckAndClearDisconnect(self.account_id)
                        except Exception:
                            pass
                    self._deferred_subscribe()

                if self._quote_thread is None or not self._quote_thread.is_alive():
                    self._quote_thread = threading.Thread(
                        target=self._heartbeat_loop, daemon=True,
                        name=f"MT4Direct-{self.account_id}")
                    self._quote_thread.start()

            return self._connected
        except Exception as e:
            self._last_error = str(e)
            logger.error("[%s] Connection error: %s", self.account_id, e)
            self._connected = False
            # Ensure heartbeat thread runs for auto-reconnect even after exceptions
            self._running = True
            if self._quote_thread is None or not self._quote_thread.is_alive():
                self._quote_thread = threading.Thread(
                    target=self._heartbeat_loop, daemon=True,
                    name=f"MT4Direct-{self.account_id}")
                self._quote_thread.start()
            # Make sure gate is reopened even on error
            try:
                _mt4_init_gate.set()
            except Exception:
                pass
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
        """Disconnect from the MT4 server."""
        self._running = False
        self._set_disconnected_state()
        _unregister_account(self)
        # Wait for heartbeat thread to exit before tearing down .NET objects
        if self._quote_thread and self._quote_thread.is_alive():
            self._quote_thread.join(timeout=5)
        self._quote_thread = None
        # Properly tear down .NET client to prevent CLR corruption on reconnect
        self._cleanup_for_reconnect()
        # Brief settle delay to let .NET GC release resources before any reconnect
        time.sleep(1)
        logger.info("[%s] Disconnected", self.account_id)

    def _heartbeat_loop(self):
        """Safety-net sync: re-push account info and positions every 30s.
        Persists through disconnections — triggers reconnect with backoff."""
        # Brief random stagger (0-2s) to desynchronize heartbeat threads
        time.sleep(_random.uniform(0, 2))
        while self._running:
            try:
                if self._connected:
                    # Skip .NET calls while batch connect is running or another account is mid-Connect()
                    # to prevent CPU starvation and CLR corruption (0x80131506) on 1-core VPS
                    if _is_batch_connecting or not _mt4_init_gate.is_set():
                        time.sleep(2)
                        continue
                    # Check if an order update callback set the pending flag
                    # — do an immediate refresh so position data stays current.
                    # This replaces doing .NET iteration on the callback thread
                    # which crashes tp_iternext (CLR 0x80131506).
                    if self._order_update_pending.is_set():
                        self._order_update_pending.clear()
                        _heartbeat_sem.acquire()
                        try:
                            self._push_account_info()
                            self._push_positions()
                        finally:
                            _heartbeat_sem.release()
                        continue  # re-check immediately in case more updates queued
                    # Throttle concurrent .NET API calls across all accounts
                    _heartbeat_sem.acquire()
                    try:
                        self._push_account_info()
                        self._push_positions()
                    finally:
                        _heartbeat_sem.release()
                    # Check if connection silently died
                    if not self._check_connection():
                        continue  # will enter reconnect on next iteration
                    # Sleep in short increments — polling every 5s
                    for _ in range(5):
                        if self._order_update_pending.is_set() or not self._running:
                            break
                        # Check C# QuoteBuffer for order updates + disconnects
                        if _quote_buffer is not None:
                            try:
                                if _quote_buffer.CheckAndClearOrderUpdate(self.account_id):
                                    self._order_update_pending.set()
                                    break
                                if _quote_buffer.CheckAndClearDisconnect(self.account_id):
                                    logger.warning("[%s] Disconnect detected via QuoteBuffer", self.account_id)
                                    self._set_disconnected_state()
                                    break
                            except Exception:
                                pass
                        time.sleep(1)
                else:
                    # Disconnected — attempt reconnect with backoff
                    self._set_disconnected_state()
                    self._attempt_reconnect()
            except Exception as e:
                logger.error("[%s] Heartbeat error: %s", self.account_id, e)
                if not self._check_connection():
                    continue
                time.sleep(30)

    def _check_connection(self):
        """Check if still connected; if not, mark as disconnected."""
        try:
            if self._client and self._client.Connected:
                return True
        except Exception:
            pass
        if self._connected:
            logger.warning("[%s] Connection lost (detected by heartbeat)", self.account_id)
            self._set_disconnected_state()
        return False

    def _attempt_reconnect(self):
        """Try to reconnect with exponential backoff."""
        if not self._running:
            return
        # Do NOT reconnect while the startup batch is still connecting other
        # accounts — the CLR cannot safely handle concurrent connect+cleanup.
        if _is_batch_connecting:
            logger.debug("[%s] Reconnect deferred — batch connect in progress", self.account_id)
            time.sleep(5)  # prevent tight spin-loop while batch is running
            return
        self._reconnect_attempt += 1
        delay = self._reconnect_delay
        logger.info("[%s] Attempting reconnect (attempt #%d, waiting %ds)...",
                    self.account_id, self._reconnect_attempt, delay)
        # Sleep in small increments so we can exit quickly if stopped
        for _ in range(int(delay * 2)):
            if not self._running:
                return
            time.sleep(0.5)
        if not self._running:
            return
        try:
            # start() safely handles cleanup under _mt_connect_lock with gate closed
            if not self._running:
                return
            ok = self.start()
            if ok:
                # Belt-and-suspenders: clear disconnect flag again in case
                # the old client's OnDisconnect fired during start().
                if _quote_buffer is not None:
                    try:
                        _quote_buffer.CheckAndClearDisconnect(self.account_id)
                    except Exception:
                        pass
                logger.info("[%s] Reconnected successfully after %d attempt(s)",
                            self.account_id, self._reconnect_attempt)
                self._reconnect_delay = RECONNECT_BASE_DELAY
                self._reconnect_attempt = 0
            else:
                logger.warning("[%s] Reconnect failed: %s", self.account_id, self._last_error)
                self._reconnect_delay = min(delay * RECONNECT_BACKOFF, RECONNECT_MAX_DELAY)
        except Exception as e:
            logger.error("[%s] Reconnect error: %s", self.account_id, e)
            self._reconnect_delay = min(delay * RECONNECT_BACKOFF, RECONNECT_MAX_DELAY)

    def _cleanup_for_reconnect(self):
        """Tear down stale .NET client objects before reconnecting."""
        self._unsubscribe_events()
        # Let CLR settle after event removal before calling Disconnect —
        # prevents a final OnDisconnect callback from racing a torn event list.
        time.sleep(0.2)
        try:
            if self._client:
                try:
                    self._client.Disconnect()
                except Exception:
                    pass
                try:
                    if hasattr(self._client, 'Dispose'):
                        self._client.Dispose()
                except Exception:
                    pass
        except Exception:
            pass
        self._client = None
        self._order_client = None

    def _push_account_info(self):
        """Push account data into ea_account_info (same shape as EA polls)."""
        if not self._client:
            return
        # Get or create info dict — store immediately so partial updates aren't lost
        info = self.dd["ea_account_info"].get(self.account_id, {})
        self.dd["ea_account_info"][self.account_id] = info
        info["conn_type"] = "mt5_direct" if self.config.get("type") == "mt5" else "mt4_direct"

        # Debug: log available account properties (once) to find MT5 equivalents
        if not getattr(self, '_acct_props_logged', False):
            try:
                acct_attrs = {a: str(getattr(self._client, a, '?'))[:40] for a in dir(self._client)
                              if not a.startswith('_') and ('alance' in a.lower() or 'quity' in a.lower()
                                  or 'argin' in a.lower() or 'everage' in a.lower() or 'account' in a.lower())}
                logger.info("[%s] Account attrs: %s", self.account_id, acct_attrs)
                self._acct_props_logged = True
            except Exception:
                pass

        # Account properties — each wrapped individually so one failure doesn't kill all
        for prop, attr in [("balance", "AccountBalance"), ("equity", "AccountEquity"),
                           ("margin", "AccountMargin"), ("free_margin", "AccountFreeMargin"),
                           ("leverage", "AccountLeverage"), ("credit", "AccountCredit")]:
            try:
                val = getattr(self._client, attr, None)
                if val is not None:
                    info[prop] = int(val) if prop == "leverage" else float(val)
            except Exception:
                pass

        # ── Statement identity fields ───────────────────────────────────────
        # login: the numeric broker account number (from connection config)
        try:
            info["login"] = str(self.config["login"])
        except Exception:
            pass

        # account_name: the account holder name returned by the MT4 DLL (AccountName)
        try:
            acct_name_raw = getattr(self._client, "AccountName", None)
            if acct_name_raw is not None:
                info["account_name"] = str(acct_name_raw).strip()
        except Exception:
            pass

        # server: the broker server hostname from the connection config
        try:
            info["server"] = str(getattr(self._client, "ServerName", "") or self.config.get("server", ""))
        except Exception:
            pass

        # company / broker: ConGroup.company on MT4 Server API, or ServerName
        try:
            con_group = getattr(self._client, "Account", None)
            grp_company = getattr(con_group, "company", None) if con_group else None
            company = (str(grp_company).strip() if grp_company else None) or \
                      str(getattr(self._client, "ServerName", "") or "").strip() or \
                      self.config.get("company") or self.config.get("broker")
            if company:
                info["company"] = str(company).strip()
                info["broker"] = str(company).strip()
        except Exception:
            pass

        # account owner name: try self.config first, then QuoteClient.Name
        try:
            cfg_name = self.config.get("account_name") or self.config.get("name")
            if cfg_name:
                info["account_name"] = str(cfg_name).strip()
                info["name"] = str(cfg_name).strip()
            else:
                raw_name = getattr(self._client, "Name", None)
                if raw_name and str(raw_name).strip():
                    info["account_name"] = str(raw_name).strip()
                    info["name"] = str(raw_name).strip()
        except Exception:
            pass

        # Extract account currency: prefer Account.currency (ConGroup struct on MT4 Server API),
        # then fall back to AccountName (which may be a 3-letter code like "EUR" or a composite like "1299147.2201EUR")
        try:
            con_group = getattr(self._client, "Account", None)
            grp_cur = getattr(con_group, "currency", None) if con_group else None
            if grp_cur and len(str(grp_cur).strip()) == 3 and str(grp_cur).strip().isalpha():
                info["account_currency"] = str(grp_cur).strip().upper()
            else:
                acct_name = getattr(self._client, "AccountName", None)
                if acct_name is not None:
                    s = str(acct_name).strip().upper()
                    if len(s) == 3 and s.isalpha():
                        info["account_currency"] = s
                    elif len(s) >= 3 and s[-3:].isalpha():
                        info["account_currency"] = s[-3:]
        except Exception:
            pass

        if self._connected:
            info["connected"] = True
            info["online"] = True
        info["last_update"] = time.time()


        # Push symbol quotes — prefer C# QuoteBuffer (real-time),
        # fall back to GetQuote / SymbolsInfo polling
        target_symbol = info.get("symbol", "")
        if target_symbol:
            quote_ok = False
            # Method 0: C# QuoteBuffer (real-time, zero .NET calls from Python)
            if _quote_buffer is not None:
                try:
                    qb_quote = _quote_buffer.GetQuote(self.account_id)
                    if qb_quote is not None:
                        info["bid"] = float(qb_quote.Bid)
                        info["ask"] = float(qb_quote.Ask)
                        info["quote_symbol"] = target_symbol.upper()
                        if info["bid"] > 0 and info["ask"] > 0:
                            pair = target_symbol.upper()
                            pip_mult = 1000 if "JPY" in pair else 100000
                            info["spread"] = round((info["ask"] - info["bid"]) * pip_mult, 1)
                        quote_ok = True
                except Exception:
                    pass
            # Method 1: GetQuote (direct, reliable)
            if not quote_ok:
                try:
                    if hasattr(self._client, 'GetQuote'):
                        quote = self._client.GetQuote(target_symbol)
                        if quote:
                            info["bid"] = float(quote.Bid)
                            info["ask"] = float(quote.Ask)
                            info["quote_symbol"] = target_symbol.upper()
                            if info["bid"] > 0 and info["ask"] > 0:
                                pair = target_symbol.upper()
                                pip_mult = 1000 if "JPY" in pair else 100000
                                info["spread"] = round((info["ask"] - info["bid"]) * pip_mult, 1)
                            quote_ok = True
                except Exception:
                    pass
            # Method 2: SymbolsInfo iteration (fallback for quote ONLY if needed)
            if not quote_ok:
                try:
                    with _clr_lock:
                        symbols_info = self._client.SymbolsInfo
                        if symbols_info:
                            for sym in symbols_info:
                                try:
                                    sym_name = getattr(sym, 'Name', None) or getattr(sym, 'Symbol', None) or str(sym)
                                    sn_upper = str(sym_name).upper()
                                    if sn_upper == target_symbol.upper():
                                        bid_val = float(sym.Bid)
                                        ask_val = float(sym.Ask)
                                        info["bid"] = bid_val
                                        info["ask"] = ask_val
                                        info["quote_symbol"] = sn_upper
                                        if bid_val > 0 and ask_val > 0:
                                            pair = target_symbol.upper()
                                            pip_mult = 1000 if "JPY" in pair else 100000
                                            info["spread"] = round((ask_val - bid_val) * pip_mult, 1)
                                        break
                                except Exception:
                                    continue
                except Exception:
                    pass

        # Always cache ALL symbols from SymbolsInfo for swap data
        # (runs every poll, NOT gated by quote_ok)
        try:
            with _clr_lock:
                symbols_info = self._client.SymbolsInfo
                if symbols_info:
                    tracked = set()
                    cfg_sym = self.config.get("symbol") or self.config.get("symbols")
                    if cfg_sym:
                        if isinstance(cfg_sym, list):
                            tracked.update(str(s).strip().upper() for s in cfg_sym)
                        else:
                            tracked.update(s.strip().upper() for s in str(cfg_sym).split(",") if s.strip())
                    ea_sym = self.dd.get("ea_account_info", {}).get(self.account_id, {}).get("symbol")
                    if ea_sym:
                        tracked.add(str(ea_sym).strip().upper())

                    new_cache = {}
                    for sym in symbols_info:
                        try:
                            # SymbolInfo ToString() returns garbage like '0 0 MARKET'
                            # The real name is in Ex sub-object or Currency
                            sym_name = None
                            ex = getattr(sym, 'Ex', None)
                            if ex:
                                # One-time: log Ex properties
                                if not getattr(self, '_ex_props_logged', False):
                                    try:
                                        ex_props = [a for a in dir(ex) if not a.startswith('_')]
                                        # Log actual VALUES of name-related properties
                                        name_vals = {}
                                        for prop in ['symbol', 'SymbolAsString', 'description', 'currency', 'margin_currency', 'source']:
                                            try:
                                                name_vals[prop] = str(getattr(ex, prop, '?'))
                                            except Exception:
                                                pass
                                        try:
                                            name_vals['get_SymbolAsString()'] = str(ex.get_SymbolAsString())
                                        except Exception:
                                            pass
                                        logger.info("[%s] SymbolInfo.Ex name values: %s", self.account_id, name_vals)
                                    except Exception:
                                        pass
                                    self._ex_props_logged = True
                                sym_name = (
                                    getattr(ex, 'SymbolAsString', None) or
                                    getattr(ex, 'symbol', None) or
                                    getattr(ex, 'Symbol', None) or
                                    getattr(ex, 'Name', None) or
                                    getattr(ex, 'description', None)
                                )
                            if not sym_name:
                                sym_name = getattr(sym, 'Currency', None)
                            if not sym_name:
                                try:
                                    sym_name = sym.ToString()
                                except Exception:
                                    sym_name = str(sym)
                            sym_name = str(sym_name).strip().upper()
                            if not sym_name or ' ' in sym_name:
                                continue  # Skip garbage names like '0 0 MARKET'
                            if not _is_forex_or_tracked(sym_name, tracked):
                                continue  # Skip non-forex CFDs and commodities
                            entry = {
                                "swap_long": float(getattr(sym, 'SwapLong', 0)),
                                "swap_short": float(getattr(sym, 'SwapShort', 0)),
                            }
                            new_cache[sym_name] = entry
                        except Exception:
                            continue
                    if new_cache:
                        self._symbol_cache = new_cache
                        if not getattr(self, '_cache_sample_logged', False):
                            sample = {k: v for i, (k, v) in enumerate(new_cache.items()) if i < 3}
                            logger.info("[%s] _symbol_cache populated: %d symbols, sample: %s",
                                        self.account_id, len(new_cache), sample)
                            self._cache_sample_logged = True
        except Exception as e:
            logger.warning("[%s] Error in MT4 _push_account_info: %s", self.account_id, e, exc_info=True)


        self.dd["ea_heartbeats"][self.account_id] = time.time()

    def _push_positions(self):
        """Push open position tickets into ea_account_info."""
        if not self._client:
            return
        try:
            info = self.dd["ea_account_info"].get(self.account_id, {})
            # Get open orders from the client
            orders = self._get_open_orders()
            # Filter to only include active market positions (exclude pending limit/stop orders)
            active_types = ('buy', 'sell', '0', '1', 'op_buy', 'op_sell', 'position_type_buy', 'position_type_sell')
            
            tickets = [o['Ticket'] for o in orders if str(o.get('Type', '')).lower() in active_types]
            if logger.isEnabledFor(logging.DEBUG):
                raw_types = [str(o.get('Type', '')) for o in orders]
                logger.debug("[%s] MT4 _push_positions raw_types: %s -> %d tickets", self.account_id, raw_types, len(tickets))
            
            info["open_tickets"] = tickets
            info["positions"] = len(tickets)
            # Aggregate PnL, swap, and lots for Accounts tab display
            # Use equity - balance as PnL (always in deposit currency,
            # matching what the terminal shows).  Summing individual position
            # Profit fields is unreliable: the .NET API can return them in
            # the quote currency (e.g. CHF for USDCHF on a EUR account).
            bal = info.get("balance")
            eq  = info.get("equity")
            if bal is not None and eq is not None and eq > 0 and bal > 0:
                # equity - balance matches what the MT4 terminal displays as floating P&L
                # (already includes swap). Do NOT subtract credit — the terminal does not.
                info["total_pnl"] = round(eq - bal, 2)
            else:
                # Fallback: try AccountProfit, then sum of position Profits
                try:
                    ap = getattr(self._client, 'AccountProfit', None)
                    info["total_pnl"] = float(ap) if ap is not None else sum(o.get('Profit', 0) for o in orders)
                except Exception:
                    info["total_pnl"] = sum(o.get('Profit', 0) for o in orders)
            info["total_swap"] = sum(o.get('Swap', 0) for o in orders)
            # Signed lots: buy = positive, sell = negative
            _buy_types = ('buy', '0', 'op_buy')
            info["total_lots"] = round(
                sum(o.get('Lots', 0) if str(o.get('Type', '')).lower() in _buy_types
                    else -o.get('Lots', 0)
                    for o in orders), 2)
            # Per-instrument lots breakdown
            _lbi = {}
            for o in orders:
                sym = o.get('Symbol', 'Unknown')
                lots = o.get('Lots', 0)
                if sym not in _lbi:
                    _lbi[sym] = {"buy": 0, "sell": 0}
                if str(o.get('Type', '')).lower() in _buy_types:
                    _lbi[sym]["buy"] = round(_lbi[sym]["buy"] + lots, 2)
                else:
                    _lbi[sym]["sell"] = round(_lbi[sym]["sell"] + lots, 2)
            info["lots_by_instrument"] = _lbi

            # Per-instrument swap breakdown
            _sbi = {}
            for o in orders:
                sym = o.get('Symbol', 'Unknown')
                swap = o.get('Swap', 0.0)
                _sbi[sym] = round(_sbi.get(sym, 0.0) + swap, 2)
            info["swap_by_instrument"] = _sbi
            # Store position details for cycle age tracking
            pos_details = []
            for o in orders:
                oe = None
                ot = o.get('OpenTime', '')
                if ot:
                    oe = _parse_open_time(ot)
                pos_details.append({
                    "ticket": o['Ticket'],
                    "symbol": o.get('Symbol', ''),
                    "comment": o.get('Comment', ''),
                    "open_epoch": oe,
                    "lots": float(o.get('Lots', 0.0) or 0.0),
                    "open_price": float(o.get('OpenPrice', 0.0) or 0.0),
                    "swap": float(o.get('Swap', 0.0) or 0.0),
                })
            info["position_details"] = pos_details
            info["positions_unknown"] = False
            info["connected"] = True
            info["online"] = True
            info["last_update"] = time.time()
            self.dd["ea_account_info"][self.account_id] = info
        except Exception as e:
            logger.error("[%s] Push positions error: %s", self.account_id, e)

    def _get_open_orders(self):
        """Get list of open orders from QuoteClient as plain Python dicts.
        All .NET attribute access happens inside _clr_lock to prevent
        concurrent pythonnet CLR corruption."""
        if not self._client:
            return []
        try:
            if hasattr(self._client, 'GetOpenedOrders'):
                with _clr_lock:
                    raw_orders = list(self._client.GetOpenedOrders())
                    # Materialize all .NET attributes into pure Python dicts
                    result = []
                    for o in raw_orders:
                        result.append({
                            'Ticket': _normalize_ticket(getattr(o, 'Ticket', 0)),
                            'Symbol': str(getattr(o, 'Symbol', '')),
                            'Type': str(getattr(o, 'Type', '')),
                            'Lots': float(getattr(o, 'Lots', 0)) / self.lot_divisor,
                            'Comment': str(getattr(o, 'Comment', '')),
                            'OpenPrice': float(getattr(o, 'OpenPrice', 0)),
                            'OpenTimeRaw': getattr(o, 'OpenTime', None),
                            'OpenTime': str(getattr(o, 'OpenTime', '')),
                            'TakeProfit': float(getattr(o, 'TakeProfit', getattr(o, 'Tp', getattr(o, 'Takeprofit', 0)))),
                            'StopLoss': float(getattr(o, 'StopLoss', getattr(o, 'Sl', getattr(o, 'Stoploss', 0)))),
                            'Profit': float(getattr(o, 'Profit', 0)),
                            'Swap': float(getattr(o, 'Swap', 0)),
                        })
                    return result
            return []
        except Exception as e:
            logger.error("[%s] Get open orders error: %s", self.account_id, e)
            return []

    def get_positions_for_import(self, pair_filter="", comment_filter=""):
        """Get open positions in import-compatible format."""
        positions = []
        try:
            orders = self._get_open_orders()
            if orders and not getattr(self, '_import_attrs_logged', False):
                self._import_attrs_logged = True
                logger.info("[%s] MT4 order keys: %s", self.account_id, list(orders[0].keys()))
            for o in orders:
                symbol = o['Symbol'].upper()
                if pair_filter and not (symbol.startswith(pair_filter.upper()) or pair_filter.upper().startswith(symbol)):
                    continue
                comment = o['Comment']
                if comment_filter:
                    raw_parts = [c.strip() for c in comment_filter.split(",")]
                    match_blank = any(cp.lower() in ("<blank>", "blank", '""', "''") or cp == "" for cp in raw_parts)
                    parts = [cp for cp in raw_parts if cp and cp.lower() not in ("<blank>", "blank", '""', "''")]
                    if not ((match_blank and not comment.strip()) or (parts and any(cp in comment for cp in parts))):
                        continue
                side = "buy" if o['Type'].lower() in ('buy', '0', 'op_buy') else "sell"
                oe = _parse_open_time(o.get('OpenTimeRaw') or o.get('OpenTime')) if (o.get('OpenTimeRaw') or o.get('OpenTime')) else None
                positions.append({
                    "ticket": o['Ticket'],
                    "symbol": symbol,
                    "lots": o['Lots'],
                    "side": side,
                    "comment": comment,
                    "open_price": o['OpenPrice'],
                    "open_time": o['OpenTime'],
                    "open_epoch": oe,
                })
            logger.info("[%s] Import: found %d positions (pair=%s comment=%s)",
                        self.account_id, len(positions), pair_filter, comment_filter)
            if positions:
                sample = positions[0]
                logger.info("[%s] Import sample pos: ticket=%s lots=%s side=%s open_time=%r open_epoch=%s",
                            self.account_id, sample.get('ticket'), sample.get('lots'), sample.get('side'), sample.get('open_time'), sample.get('open_epoch'))
        except Exception as e:
            logger.error("[%s] get_positions_for_import error: %s", self.account_id, e)
        return positions

    def _confirm_closed_tickets(self, prev_tickets):
        """Query recent MT4 order history to verify if previously open tickets were closed on broker."""
        if not prev_tickets or not self._client or not self._connected:
            return False
        try:
            from datetime import datetime as _dt, timedelta as _td
            now_utc = _dt.utcnow()
            from_ts = now_utc - _td(hours=24)
            to_ts = now_utc + _td(hours=24)
            _heartbeat_sem.acquire()
            try:
                with _clr_lock:
                    raw_orders = list(self._client.DownloadOrderHistory(from_ts, to_ts))
            finally:
                _heartbeat_sem.release()
            closed_tickets = set()
            for o in raw_orders:
                ticket = _normalize_ticket(getattr(o, 'Ticket', getattr(o, 'Order', getattr(o, 'TicketId', 0))))
                if ticket:
                    closed_tickets.add(ticket)
                    closed_tickets.add(str(ticket))
                    if str(ticket).isdigit():
                        closed_tickets.add(int(ticket))
            for t in prev_tickets:
                norm_t = _normalize_ticket(t)
                if norm_t in closed_tickets or str(norm_t) in closed_tickets or (str(norm_t).isdigit() and int(norm_t) in closed_tickets):
                    logger.info("[%s] MT4 _confirm_closed_tickets: confirmed ticket %s closed in history!", self.account_id, norm_t)
                    return True
        except Exception as e:
            logger.debug("[%s] Error checking MT4 closed tickets history: %s", self.account_id, e)
        return False

    def get_deal_history(self, from_ts, to_ts, fee_keywords=None, **kwargs):
        """Retrieve closed deal history from the MT4 server and compute PnL totals.

        Uses QuoteClient.DownloadOrderHistory(from, to) to fetch closed orders
        directly from the broker, bypassing the need for an EA.

        Args:
            from_ts: Start timestamp (Unix epoch, UTC).
            to_ts:   End timestamp (Unix epoch, UTC).
            fee_keywords: List of strings to match against order Comment
                          for fee identification (e.g. ["Holding Fee"]).

        Returns:
            dict with keys: pnl (float), swap (float), fees (float), deal_count (int),
            or None on failure.
        """
        if not self._connected or not self._client:
            logger.warning("[%s] get_deal_history: not connected", self.account_id)
            return None
        if _is_batch_connecting:
            logger.info("[%s] Deferring deal history download until batch connection completes", self.account_id)
            return None
        if fee_keywords is None:
            fee_keywords = []
        exclude_balance = kwargs.get("exclude_balance", True)
        # comment_filters_kw: list of substrings; if non-empty, only trade deals whose
        # comment contains at least one string are counted (fee deals bypass this check).
        comment_filters_kw = [str(c) for c in kwargs.get("comment_filters", []) if str(c).strip()]
        try:
            import System
            from datetime import datetime as _dt, timezone as _tz

            # Convert Unix timestamps to .NET DateTime (server time).
            # Pad ±3 hours as recommended by mtapi docs — servers may not
            # interpret the range precisely.
            from_dt = _dt.fromtimestamp(from_ts, tz=_tz.utc)
            to_dt = _dt.fromtimestamp(to_ts, tz=_tz.utc)
            pad_h = 3
            net_from = System.DateTime(from_dt.year, from_dt.month, from_dt.day,
                                       from_dt.hour, from_dt.minute, from_dt.second).AddHours(-pad_h)
            net_to = System.DateTime(to_dt.year, to_dt.month, to_dt.day,
                                     to_dt.hour, to_dt.minute, to_dt.second).AddHours(pad_h)

            logger.info("[%s] Downloading MT4 order history %s → %s (padded ±%dh)",
                        self.account_id, from_dt.strftime("%Y-%m-%d"), to_dt.strftime("%Y-%m-%d"), pad_h)

            # Serialize .NET access — prevent CLR corruption
            _heartbeat_sem.acquire()
            try:
                with _clr_lock:
                    raw_orders = list(self._client.DownloadOrderHistory(net_from, net_to))
            finally:
                _heartbeat_sem.release()

            # Materialize into Python and compute totals
            total_pnl = 0.0
            total_swap = 0.0
            total_fees = 0.0
            deal_count = 0
            by_symbol = {}  # { "EURUSD": {"pnl": 0.0, "lots": 0.0} }
            _lot_diag = None  # first-order lots attribute dump, routed back via app.logger

            # Uppercase fee keywords for case-insensitive matching
            fee_kw_upper = [kw.upper() for kw in fee_keywords if kw]
            for bkw in ("FEE", "STORAGE FEE", "HOLDING FEE"):
                if bkw not in fee_kw_upper:
                    fee_kw_upper.append(bkw)

            deals_list = []

            for o in raw_orders:
                try:
                    with _clr_lock:
                        ticket = _normalize_ticket(getattr(o, 'Ticket', 0))
                        profit = float(getattr(o, 'Profit', 0))
                        swap = float(getattr(o, 'Swap', 0))
                        commission = float(getattr(o, 'Commission', 0) or 0)
                        taxes = float(getattr(o, 'Taxes', 0) or 0)
                        fee = float(getattr(o, 'Fee', 0) or 0)
                        comment = str(getattr(o, 'Comment', ''))
                        otype = str(getattr(o, 'Type', '')).lower()
                        close_time_raw = getattr(o, 'CloseTime', None)
                        open_time_raw = getattr(o, 'OpenTime', None)
                        sym = str(getattr(o, 'Symbol', '') or '').upper().strip()
                        open_price = float(getattr(o, 'OpenPrice', 0) or 0)
                        close_price = float(getattr(o, 'ClosePrice', 0) or 0)
                        sl_val = float(getattr(o, 'StopLoss', 0) or 0)
                        tp_val = float(getattr(o, 'TakeProfit', 0) or 0)
                        lots = float(getattr(o, 'Lots', getattr(o, 'Volume', getattr(o, 'CloseVolume', getattr(o, 'OpenVolume', 0)))) or 0) / self.lot_divisor
                        
                        if lots == 0 and otype in ('buy', 'sell', '0', '1', 'op_buy', 'op_sell'):
                            try:
                                diag = {'Lots': str(getattr(o, 'Lots', '__N/A')),
                                        'Volume': str(getattr(o, 'Volume', '__N/A')),
                                        'CloseVolume': str(getattr(o, 'CloseVolume', '__N/A')),
                                        'OpenVolume': str(getattr(o, 'OpenVolume', '__N/A')),
                                        'Symbol': str(getattr(o, 'Symbol', '?')),
                                        'Profit': str(getattr(o, 'Profit', '?')),
                                        'Type': str(getattr(o, 'Type', '?')),
                                        '__all__': ','.join(a for a in dir(o) if not a.startswith('_'))[:300],
                                        }
                                _lot_diag = diag
                            except Exception:
                                _lot_diag = {'error': 'diag_failed'}

                    # Filter by close time within exact [from_ts, to_ts] range
                    if close_time_raw:
                        close_epoch = _parse_open_time(close_time_raw)
                        if close_epoch:
                            in_range = (from_ts <= close_epoch <= to_ts) or \
                                       (from_ts <= close_epoch + 25200 <= to_ts) or \
                                       (from_ts <= close_epoch + 21600 <= to_ts) or \
                                       (from_ts <= close_epoch + 28800 <= to_ts)
                            if not in_range:
                                continue  # Outside requested range

                    # Identify type of operation
                    is_trade = otype in ('buy', 'sell', '0', '1', 'op_buy', 'op_sell')
                    is_balance = otype in ('balance', '6', 'op_balance', 'credit', '7', 'op_credit')

                    if is_trade:
                        # Apply comment filter if active (fee deals bypass this check)
                        if comment_filters_kw and not any(cf in comment for cf in comment_filters_kw):
                            continue  # skip deals not matching any comment filter
                        total_pnl += profit
                        total_swap += swap
                        total_fees += commission + taxes + fee
                        deal_count += 1
                        
                        if sym:
                            entry = by_symbol.setdefault(sym, {"pnl": 0.0, "lots": 0.0})
                            entry["pnl"] += profit
                            entry["lots"] += lots

                        deals_list.append({
                            "ticket": ticket,
                            "symbol": sym,
                            "type": otype,
                            "lots": round(lots, 2),
                            "open_price": open_price,
                            "close_price": close_price,
                            "open_time": str(open_time_raw or ""),
                            "close_time": str(close_time_raw or ""),
                            "profit": round(profit, 2),
                            "swap": round(swap, 2),
                            "commission": round(commission + taxes + fee, 2),
                            "taxes": round(taxes, 2),
                            "comment": comment,
                            "sl": sl_val,
                            "tp": tp_val,
                            "is_fee": False,
                            "fee_type": "trade",
                        })
                    else:
                        comment_upper = comment.upper()
                        is_fee = any(kw in comment_upper for kw in fee_kw_upper) or ('FEE' in otype.upper()) or ('CHARGE' in otype.upper())
                        if is_fee:
                            fee_amount = profit + commission + taxes + fee
                            total_fees += fee_amount
                            deal_count += 1
                            fee_sym = extract_fee_symbol(comment, sym)
                            if fee_sym:
                                entry = by_symbol.setdefault(fee_sym, {"pnl": 0.0, "lots": 0.0, "fees": 0.0})
                                entry.setdefault("fees", 0.0)
                                entry["fees"] += fee_amount
                            is_storage = "STORAGE" in comment_upper
                            deals_list.append({
                                "ticket": ticket,
                                "symbol": fee_sym,
                                "type": otype,
                                "lots": 0.0,
                                "open_price": 0.0,
                                "close_price": 0.0,
                                "open_time": str(open_time_raw or ""),
                                "close_time": str(close_time_raw or ""),
                                "profit": round(profit, 2),
                                "swap": 0.0,
                                "commission": round(commission + taxes + fee, 2),
                                "taxes": round(taxes, 2),
                                "comment": comment,
                                "sl": 0.0,
                                "tp": 0.0,
                                "is_fee": True,
                                "fee_type": "storage_fee" if is_storage else "fee",
                            })
                        elif not exclude_balance:
                            deals_list.append({
                                "ticket": ticket,
                                "symbol": sym or "",
                                "type": otype,
                                "lots": 0.0,
                                "open_price": 0.0,
                                "close_price": 0.0,
                                "open_time": str(open_time_raw or ""),
                                "close_time": str(close_time_raw or ""),
                                "profit": round(profit, 2),
                                "swap": 0.0,
                                "commission": round(commission + taxes + fee, 2),
                                "taxes": round(taxes, 2),
                                "comment": comment,
                                "sl": 0.0,
                                "tp": 0.0,
                                "is_fee": False,
                                "fee_type": "balance",
                            })

                except Exception as e:
                    logger.warning("[%s] Error processing history order: %s", self.account_id, e)
                    continue

            # Build per-symbol breakdown: hedge_lots = raw_lots / 2 (1 buy + 1 sell = 1 hedge lot)
            by_symbol_final = {}
            for sym, v in by_symbol.items():
                hedge_lots = round(v["lots"] / 2.0, 2)
                by_symbol_final[sym] = {
                    "pnl": round(v["pnl"], 2),
                    "hedge_lots": hedge_lots,
                    "pnl_per_lot": round(v["pnl"] / hedge_lots, 2) if hedge_lots > 0 else 0.0,
                    "fees": round(v.get("fees", 0.0), 2),
                }


            result = {
                "pnl": round(total_pnl, 2),
                "swap": round(total_swap, 2),
                "fees": round(total_fees, 2),
                "deal_count": deal_count,
                "by_symbol": by_symbol_final,
                "deals": deals_list,
                "_lot_diag": _lot_diag,  # routed to app.logger by trade_dashboard.py
            }
            if comment_filters_kw:
                logger.info("[%s] MT4 comment filter active: %s", self.account_id, comment_filters_kw)
            logger.info("[%s] MT4 deal history: %d raw orders, %d closed deals → pnl=%.2f swap=%.2f fees=%.2f pairs=%d",
                        self.account_id, len(raw_orders), deal_count,
                        result["pnl"], result["swap"], result["fees"], len(by_symbol_final))
            return result
            return result

        except Exception as e:
            logger.error("[%s] get_deal_history error: %s", self.account_id, e)
            return None

    def _on_quote(self, sender, args):
        """Handle incoming quote from MT4 server."""
        if not _mt4_init_gate.is_set():
            return  # Suppress during connection init to prevent CLR crash
        try:
            info = self.dd["ea_account_info"].get(self.account_id, {})
            symbol = str(args.Symbol).upper() if hasattr(args, 'Symbol') else ""
            target = (info.get("symbol") or "").upper()
            # Case-insensitive match, also handle broker suffixes
            if symbol and target and (symbol.startswith(target) or target.startswith(symbol)):
                info["bid"] = float(args.Bid)
                info["ask"] = float(args.Ask)
                info["quote_symbol"] = target
                if info["bid"] > 0 and info["ask"] > 0:
                    pip_mult = 1000 if "JPY" in target else 100000
                    info["spread"] = round((info["ask"] - info["bid"]) * pip_mult, 1)
                info["last_update"] = time.time()
                self.dd["ea_account_info"][self.account_id] = info
                self.dd["ea_heartbeats"][self.account_id] = time.time()
                _quote_wakeup.set()  # Wake command loop immediately
        except Exception as e:
            logger.error("[%s] Quote event error: %s", self.account_id, e)

    def _on_order_update(self, sender, args):
        """Handle order update from MT4 server.
        IMPORTANT: This runs on a .NET thread pool thread. Do NOT call
        any .NET iteration (GetOpenedOrders, SymbolsInfo, etc.) here —
        pythonnet's tp_iternext corrupts the CLR (0x80131506).
        Instead, set a flag so the heartbeat loop does the refresh."""
        if not _mt4_init_gate.is_set():
            return
        self._order_update_pending.set()

    def _on_disconnect(self, sender, args):
        """Handle disconnection from MT4 server.
        Sets flag so the heartbeat loop will trigger reconnect."""
        if not _mt4_init_gate.is_set():
            return  # Suppress during connection init to prevent CLR crash
        logger.warning("[%s] Disconnected from MT4 server (event callback) — will auto-reconnect", self.account_id)
        self._connected = False

    def send_market_order(self, symbol, side, lots, session_id="", comment=""):
        """Send a market order. Returns (success, ticket, price) or (False, 0, 0)."""
        if not self._connected or not self._order_client:
            logger.error("[%s] MT4 send_market_order blocked: connected=%s order_client=%s",
                         self.account_id, self._connected, 
                         type(self._order_client).__name__ if self._order_client else None)
            return False, 0, 0

        try:
            from TradingAPI.MT4Server import Op, PlacedType
            import System

            op = Op.Buy if side.lower() == "buy" else Op.Sell

            # Get current price — prefer GetQuote for the EXACT symbol
            # (ea_account_info bid/ask can be stale or from a different symbol)
            price = 0.0
            try:
                quote = self._client.GetQuote(symbol)
                if quote:
                    price = float(quote.Ask) if side.lower() == "buy" else float(quote.Bid)
            except Exception:
                pass
            if price <= 0:
                ea_info = self.dd["ea_account_info"].get(self.account_id, {})
                if side.lower() == "buy":
                    price = ea_info.get("ask", 0.0) or 0.0
                else:
                    price = ea_info.get("bid", 0.0) or 0.0

            if price <= 0:
                logger.error("[%s] Cannot get price for %s (no cached quotes)", self.account_id, symbol)
                return False, 0, 0

            slippage = int(self.config.get("slippage", 3))
            magic = int(self.config.get("magic_number", 777888))

            logger.info("[%s] Sending %s %s %.2f lots @ %.5f comment=%s",
                        self.account_id, side, symbol, lots, price, comment)

            order = self._order_client.OrderSend(
                symbol, op, lots, price, slippage,
                0.0,  # SL
                0.0,  # TP
                comment,
                magic,
                System.DateTime.MaxValue,  # Expiration
                PlacedType.Default
            )

            if order and order.Ticket > 0:
                ticket = _normalize_ticket(order.Ticket)
                fill_price = float(order.OpenPrice)
                logger.info("[%s] FILLED: ticket=%d %s %s %.2f @ %.5f",
                            self.account_id, ticket, side, symbol, lots, fill_price)

                # Report fill to dashboard
                self._report_result(session_id, "filled", ticket,
                                    fill_price=fill_price, quote_price=price, lots=lots)
                return True, ticket, fill_price
            else:
                logger.error("[%s] OrderSend returned no ticket", self.account_id)
                self._report_result(session_id, "error", 0, detail="OrderSend returned no ticket")
                return False, 0, 0

        except Exception as e:
            logger.error("[%s] OrderSend error: %s", self.account_id, e)
            self._report_result(session_id, "error", 0, detail=str(e))
            return False, 0, 0

    def close_position(self, ticket, symbol, side, lots, session_id="", comment=""):
        """Close a specific position by ticket."""
        if not self._connected or not self._order_client:
            return False

        try:
            from TradingAPI.MT4Server import Op

            ticket = int(ticket)

            # Get current price for close — prefer GetQuote for the EXACT symbol
            # (ea_account_info bid/ask can be stale or from a different symbol)
            price = 0.0
            try:
                quote = self._client.GetQuote(symbol)
                if quote:
                    price = float(quote.Bid) if side.lower() == "buy" else float(quote.Ask)
            except Exception:
                pass
            if price <= 0:
                ea_info = self.dd["ea_account_info"].get(self.account_id, {})
                if side.lower() == "buy":
                    price = ea_info.get("bid", 0.0) or 0.0
                else:
                    price = ea_info.get("ask", 0.0) or 0.0

            slippage = int(self.config.get("slippage", 3))

            logger.info("[%s] Closing ticket=%d %s %.2f lots @ %.5f",
                        self.account_id, ticket, symbol, lots, price)

            # OrderClose(symbol, ticket, lots, price, slippage)
            result = self._order_client.OrderClose(symbol, ticket, lots, price, slippage)

            if result:
                # Try to get actual close price from the closed order
                actual_close_price = price
                try:
                    orders = self._order_client.GetClosedOrders(symbol)
                    if orders:
                        for o in orders:
                            if hasattr(o, 'Ticket') and int(o.Ticket) == ticket:
                                if hasattr(o, 'ClosePrice'):
                                    actual_close_price = float(o.ClosePrice)
                                break
                except Exception:
                    pass  # Fallback to request price
                logger.info("[%s] CLOSED: ticket=%d @ %.5f (quote=%.5f)", self.account_id, ticket, actual_close_price, price)
                self._report_result(session_id, "rollback_closed" if session_id else "closed",
                                    ticket, fill_price=actual_close_price, quote_price=price, lots=lots)
                return True
            else:
                logger.error("[%s] OrderClose failed for ticket=%d", self.account_id, ticket)
                self._report_result(session_id, "error", ticket, detail="OrderClose failed")
                return False

        except Exception as e:
            logger.error("[%s] OrderClose error: %s", self.account_id, e)
            self._report_result(session_id, "error", ticket, detail=str(e))
            return False

    def modify_position_tp(self, ticket, symbol, side, lots, tp, sl=None, price=None):
        """Modify the TakeProfit (and optionally StopLoss) of an open position.
        Used by CLOSE-LIMIT mode to set a passive TP instead of a market close."""
        if not self._connected or not self._order_client:
            logger.error("[%s] MT4 modify_position_tp blocked: not connected", self.account_id)
            return False, "Not connected"
        try:
            from TradingAPI.MT4Server import Op
            import System
            ticket = int(ticket)
            op = Op.Buy if side.lower() == "buy" else Op.Sell
            sl_val = float(sl) if sl is not None else 0.0
            tp_val = float(tp) if tp is not None else 0.0
            target_price = float(price) if price is not None else 0.0
            # For MT4 OrderModify: price is the open price of the position (0 = use current)
            result = self._order_client.OrderModify(
                ticket, symbol, op, lots, target_price,
                sl_val, tp_val,
                System.DateTime.MaxValue
            )
            if result:
                logger.info("[%s] MT4 position modified: ticket=%d price=%.5f tp=%.5f", self.account_id, ticket, target_price, tp_val)
                return True, ticket
            else:
                logger.error("[%s] MT4 OrderModify returned False for ticket=%d", self.account_id, ticket)
                return False, "OrderModify returned False"
        except Exception as e:
            logger.error("[%s] MT4 modify_position_tp error: %s", self.account_id, e)
            return False, str(e)

    def modify_limit_price(self, ticket, symbol, side, lots, price):
        """Modify the entry price of a pending limit order."""
        return self.modify_position_tp(ticket, symbol, side, lots, tp=None, sl=None, price=price)

    def delete_pending_order(self, ticket):
        """Delete/cancel a pending limit order on MT4."""
        if not self._connected or not self._order_client:
            return False, "Not connected"
        try:
            ticket_val = int(ticket)
            if hasattr(self._order_client, "OrderDelete"):
                with _clr_lock:
                    res = self._order_client.OrderDelete(ticket_val)
                logger.info("[%s] MT4 pending order deleted: ticket=%s res=%s", self.account_id, ticket, res)
                return True, "Deleted"
        except Exception as e:
            logger.error("[%s] MT4 delete_pending_order error: %s", self.account_id, e)
            return False, str(e)
        return False, "OrderDelete not available"

    def get_closed_ticket_price(self, ticket, symbol=""):
        """Get the actual close execution price of a closed position by ticket."""
        if not self._connected or not self._order_client:
            return None
        try:
            with _clr_lock:
                orders = self._order_client.GetClosedOrders(symbol) if hasattr(self._order_client, 'GetClosedOrders') else None
                if orders:
                    for o in orders:
                        t = getattr(o, 'Ticket', 0)
                        if int(t) == int(ticket):
                            cp = getattr(o, 'ClosePrice', None)
                            if cp is not None and float(cp) > 0:
                                return float(cp)
        except Exception as e:
            logger.debug("[%s] MT4 get_closed_ticket_price error for %s: %s", self.account_id, ticket, e)
        return None

    def get_ticket_executed_prices(self, ticket, symbol=""):
        """Return (open_price, close_price) actual execution prices for a ticket from broker history.
        Either value may be None if not found. Prefers closed order history; falls back to open positions."""
        open_price = None
        close_price = None
        if not self._connected or not self._order_client:
            return open_price, close_price
        try:
            with _clr_lock:
                orders = self._order_client.GetClosedOrders(symbol) if hasattr(self._order_client, 'GetClosedOrders') else None
                if orders:
                    for o in orders:
                        t = getattr(o, 'Ticket', 0)
                        if int(t) == int(ticket):
                            op = getattr(o, 'OpenPrice', None)
                            cp = getattr(o, 'ClosePrice', None)
                            if op is not None and float(op) > 0:
                                open_price = float(op)
                            if cp is not None and float(cp) > 0:
                                close_price = float(cp)
                            break
        except Exception as e:
            logger.debug("[%s] MT4 get_ticket_executed_prices error for %s: %s", self.account_id, ticket, e)
        # If close_price not found in history, check open positions for open_price
        if open_price is None:
            try:
                open_orders = self._get_open_orders() or []
                for o in open_orders:
                    if int(o.get('Ticket', 0)) == int(ticket):
                        op = o.get('OpenPrice')
                        if op and float(op) > 0:
                            open_price = float(op)
                        break
            except Exception as e:
                logger.debug("[%s] MT4 get_ticket_executed_prices (open pos) error for %s: %s", self.account_id, ticket, e)
        return open_price, close_price

    def send_limit_order(self, symbol, side, lots, price, limit_type, session_id="", comment=""):
        """Send a pending limit order (BuyLimit/SellLimit).
        Used by OPEN-LIMIT mode."""
        if not self._connected or not self._order_client:
            logger.error("[%s] MT4 send_limit_order blocked: not connected", self.account_id)
            return False, 0, 0
        try:
            from TradingAPI.MT4Server import Op
            import System
            if limit_type.lower() in ("buylimit", "buy_limit"):
                op = Op.BuyLimit
            else:
                op = Op.SellLimit
            slippage = int(self.config.get("slippage", 3))
            magic = int(self.config.get("magic_number", 777888))
            logger.info("[%s] MT4 Sending %s %s %.2f lots @ %.5f (limit)", self.account_id, limit_type, symbol, lots, price)
            order = self._order_client.OrderSend(
                symbol, op, lots, float(price), slippage,
                0.0, 0.0, comment, magic,
                System.DateTime.MinValue, None
            )
            if order and order.Ticket > 0:
                ticket = _normalize_ticket(order.Ticket)
                logger.info("[%s] MT4 LIMIT PLACED: ticket=%d %s %s %.2f @ %.5f", self.account_id, ticket, limit_type, symbol, lots, price)
                self._report_result(session_id, "limit_placed", ticket, fill_price=float(price), quote_price=float(price))

                # ── Background fill-watcher (MT4 Direct Version) ─────────────────
                _pending_ticket = ticket
                _watch_symbol = symbol
                _watch_lots = float(lots)
                _watch_side = side.lower()

                def _watch_limit_fill():
                    import time as _time
                    _timeout = 86400  # watch for up to 24h
                    _start = _time.time()
                    _poll_interval = 2.0
                    logger.info("[%s] LIMIT-WATCH: watching ticket=%d for fill (symbol=%s side=%s lots=%.2f)",
                                self.account_id, _pending_ticket, _watch_symbol, _watch_side, _watch_lots)
                    _prev_positions = set()
                    while _time.time() - _start < _timeout:
                        _time.sleep(_poll_interval)
                        if not self._connected or not self._client:
                            return
                        try:
                            with _clr_lock:
                                orders = self._get_open_orders()
                            still_pending = any(
                                o.get('Ticket') and int(o['Ticket']) == _pending_ticket
                                for o in orders
                            )
                            if still_pending:
                                _prev_positions = set(
                                    int(o['Ticket']) for o in orders
                                    if o.get('Ticket') and o.get('Type') in ('Buy', 'Sell', 0, 1)
                                )
                                continue

                            # Pending order gone — find the new filled position
                            sym_upper = _watch_symbol.upper().replace(".", "")
                            new_ticket = 0
                            new_price = price
                            
                            # 1. Exact match (MT4 reuses order ticket for position)
                            for o in orders:
                                if not o.get('Ticket'):
                                    continue
                                t = int(o['Ticket'])
                                if t == _pending_ticket:
                                    new_ticket = t
                                    new_price = float(o.get('OpenPrice') or o.get('PriceOpen') or price)
                                    break
                                    
                            # 2. Fuzzy match fallback
                            if new_ticket == 0:
                                for o in orders:
                                    if not o.get('Ticket'):
                                        continue
                                    t = int(o['Ticket'])
                                    if t == _pending_ticket:
                                        continue
                                    o_sym = str(o.get('Symbol', '') or o.get('symbol', '')).upper().replace(".", "")
                                    if sym_upper not in o_sym and o_sym not in sym_upper:
                                        continue
                                    o_lots = float(o.get('Lots') or o.get('Volume') or 0)
                                    if abs(o_lots - _watch_lots) > _watch_lots * 0.01 + 0.001:
                                        continue
                                    new_ticket = t
                                    new_price = float(o.get('OpenPrice') or o.get('PriceOpen') or price)
                                    break

                            if new_ticket == 0:
                                for o in orders:
                                    if not o.get('Ticket'):
                                        continue
                                    o_sym = str(o.get('Symbol', '') or o.get('symbol', '')).upper().replace(".", "")
                                    if sym_upper in o_sym or o_sym in sym_upper:
                                        t = int(o['Ticket'])
                                        if t != _pending_ticket and t not in _prev_positions:
                                            new_ticket = t
                                            new_price = float(o.get('OpenPrice') or o.get('PriceOpen') or price)
                                            break

                            if new_ticket > 0:
                                logger.info("[%s] LIMIT-WATCH: FILLED! pending=%d -> position=%d @ %.5f",
                                            self.account_id, _pending_ticket, new_ticket, new_price)
                                self._report_result(session_id, "filled", new_ticket,
                                                    fill_price=new_price, quote_price=new_price)
                            else:
                                logger.warning("[%s] LIMIT-WATCH: pending=%d gone but no new position found",
                                               self.account_id, _pending_ticket)
                                self._report_result(session_id, "filled", _pending_ticket,
                                                    fill_price=price, quote_price=price)
                            return
                        except Exception as _e:
                            logger.debug("[%s] LIMIT-WATCH poll error: %s", self.account_id, _e)
                            continue

                import threading as _threading
                _t = _threading.Thread(target=_watch_limit_fill, daemon=True,
                                       name=f"LimitWatch-{self.account_id}-{ticket}")
                _t.start()
                # ─────────────────────────────────────────────────────────────────

                return True, ticket, float(price)
            else:
                logger.error("[%s] MT4 limit OrderSend returned no ticket", self.account_id)
                self._report_result(session_id, "error", 0, detail="MT4 limit OrderSend returned no ticket")
                return False, 0, 0
        except Exception as e:
            logger.error("[%s] MT4 send_limit_order error: %s", self.account_id, e)
            self._report_result(session_id, "error", 0, detail=str(e))
            return False, 0, 0

    def _report_result(self, session_id, status, ticket, detail="", fill_price=0, quote_price=0, lots=0):
        """Report trade result back to dashboard (same as EA's trade_result)."""
        try:
            import requests
            # Post to dashboard's trade_result endpoint internally
            # Instead of HTTP, we can call the handler directly via dashboard_data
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
            else:
                logger.warning("[%s] No report_trade_result function available", self.account_id)
        except Exception as e:
            logger.error("[%s] Report result error: %s", self.account_id, e)

    def get_symbol_info(self, symbol):
        """Get bid/ask/spread for a symbol.
        Reads from _symbol_cache (polled from SymbolsInfo during _push_account_info).
        CLR-safe: pure Python dict read."""
        sym_upper = symbol.upper()
        cached = self._symbol_cache.get(sym_upper)
        if cached:
            return dict(cached)
        return None

    def get_quote_direct(self, symbol):
        """Get a live bid/ask for *any* symbol via CLR GetQuote.
        Slower than get_symbol_info (hits the .NET API) but works even
        if the symbol is not in SymbolsInfo / Market Watch.
        Returns {bid, ask, spread} or None."""
        if not self._connected or not self._client:
            return None
        if not _mt4_init_gate.is_set():
            return None
        # Try original symbol, then with lowercase extension (e.g. USDCHF.B -> USDCHF.b)
        variants = [symbol]
        if '.' in symbol:
            base, ext = symbol.rsplit('.', 1)
            lc = base + '.' + ext.lower()
            if lc != symbol:
                variants.append(lc)
        for sym_try in variants:
            try:
                with _clr_lock:
                    quote = self._client.GetQuote(sym_try)
                    if quote:
                        bid = float(quote.Bid)
                        ask = float(quote.Ask)
                        if not getattr(self, '_quote_direct_logged', False):
                            q_attrs = {}
                            for attr in dir(quote):
                                if not attr.startswith('_'):
                                    try:
                                        q_attrs[attr] = str(getattr(quote, attr, '?'))[:60]
                                    except Exception:
                                        pass
                            logger.info("[%s] get_quote_direct(%s) bid=%.6f ask=%.6f attrs=%s",
                                        self.account_id, sym_try, bid, ask, q_attrs)
                            self._quote_direct_logged = True
                        if bid > 0 and ask > 0:
                            pip_mult = 1000 if "JPY" in symbol.upper() else 100000
                            spd = round((ask - bid) * pip_mult, 1)
                            return {"bid": bid, "ask": ask, "spread": spd}
                    else:
                        if sym_try == variants[-1]:
                            logger.warning("[%s] get_quote_direct(%s) returned None/empty", self.account_id, sym_try)
            except Exception as e:
                if sym_try == variants[-1]:
                    now = time.time()
                    last_err_ts = getattr(self, '_last_quote_err_ts', {}).get(sym_try, 0)
                    if now - last_err_ts > 60:
                        logger.warning("[%s] get_quote_direct(%s) error: %s (throttled 60s)", self.account_id, sym_try, e)
                        if not hasattr(self, '_last_quote_err_ts'):
                            self._last_quote_err_ts = {}
                        self._last_quote_err_ts[sym_try] = now
        return None

    def get_swap_rates(self, symbols):
        """Get swap long/short rates for a list of symbols.
        Returns dict: {symbol: {swap_long, swap_short}} or empty dict."""
        result = {}
        if not self._client or not self._connected:
            return result
        # Try _symbol_cache first (populated by _push_account_info on command loop thread)
        cache = getattr(self, '_symbol_cache', {})
        if cache:
            symbols_lookup = {s.upper(): s for s in symbols}
            for sym_upper, original_name in symbols_lookup.items():
                cached = cache.get(sym_upper)
                if cached:
                    result[original_name] = {
                        "swap_long": cached.get("swap_long", 0),
                        "swap_short": cached.get("swap_short", 0),
                    }
            if result:
                return result
        # Fallback: try SymbolsInfo with CLR lock (only works from some threads)
        try:
            with _clr_lock:
                symbols_info = self._client.SymbolsInfo
                if symbols_info:
                    symbols_upper = {s.upper(): s for s in symbols}
                    for sym_obj in symbols_info:
                        try:
                            sym_name = str(getattr(sym_obj, 'Name', None) or getattr(sym_obj, 'Symbol', None) or '').upper()
                            if sym_name in symbols_upper:
                                original = symbols_upper[sym_name]
                                sl = float(getattr(sym_obj, 'SwapLong', 0))
                                ss = float(getattr(sym_obj, 'SwapShort', 0))
                                result[original] = {"swap_long": sl, "swap_short": ss}
                        except Exception:
                            continue
                    if result:
                        return result
        except Exception:
            pass
        # Last resort: GetQuote per symbol (no swap data, returns 0s)
        try:
            with _clr_lock:
                for sym in symbols:
                    try:
                        quote = self._client.GetQuote(sym)
                        if quote:
                            result[sym] = {"swap_long": 0, "swap_short": 0}
                    except Exception:
                        continue
        except Exception as e:
            logger.error("[%s] get_swap_rates CLR error: %s", self.account_id, e)
        return result

    def subscribe_symbol(self, symbol):
        """Ensure the symbol is watched (update ea_account_info with it)."""
        info = self.dd["ea_account_info"].get(self.account_id, {})
        info["symbol"] = symbol
        self.dd["ea_account_info"][self.account_id] = info
        if self._client and self._connected:
            try:
                target = symbol
                if hasattr(self._client, 'Symbols'):
                    syms = self._client.Symbols
                    keys = syms if isinstance(syms, (list, tuple)) else getattr(getattr(self._client, 'Symbols', None), 'Infos', {})
                    if keys:
                        for k in keys:
                            k_str = str(k)
                            if k_str.upper() == symbol.upper() or k_str.upper().startswith(symbol.upper()) or symbol.upper().startswith(k_str.upper()):
                                target = k_str
                                break
                self._client.Subscribe(target)
            except Exception:
                pass
        # Update QuoteBuffer target symbol so C# filters correctly
        if _quote_buffer is not None:
            try:
                _quote_buffer.SetTargetSymbol(self.account_id, symbol)
            except Exception:
                pass
        # Push latest quote for this symbol
        sym_info = self.get_symbol_info(symbol)
        if sym_info:
            # Only update non-None values to avoid clearing existing data
            for k, v in sym_info.items():
                if v is not None:
                    info[k] = v


# ─── MT5 Direct Account ────────────────────────────────────────────────────
class MT5DirectAccount:
    """
    Wraps mtapi.mt5.MT5API.
    Same interface as MT4DirectAccount but for MT5 brokers.
    """

    def __init__(self, account_id, config, dashboard_data):
        self.account_id = str(account_id)
        self.config = config
        self.dd = dashboard_data
        self.label = config.get("label", f"MT5-{account_id}")
        self.conn_type = "mt5_direct"
        self.lot_divisor = config.get("lot_divisor", 1.0)

        self._client = None  # MT5API instance
        self._connected = False
        self._running = False
        self._lock = threading.Lock()
        self._quote_thread = None
        self._last_error = None
        self._events_subscribed = False
        self._order_update_pending = threading.Event()  # Flag for deferred order refresh

        # Batch fill tracking: prevents multiple concurrent fill-watchers from
        # claiming the same new position ticket when a batch of limits fills at once.
        self._claimed_fill_tickets = set()
        self._claimed_fill_lock = threading.Lock()

        # Auto-reconnect state
        self._reconnect_delay = RECONNECT_BASE_DELAY
        self._reconnect_attempt = 0

        # Per-symbol quote cache — populated by _push_account_info (CLR-safe thread),
        # read by get_symbol_info (Flask thread, no CLR calls)
        self._symbol_cache = {}  # {"USDCHF": {"bid": ..., "ask": ..., "spread": ...}}
        self._partial_read_count = 0
        self._empty_reads = 0

    @property
    def connected(self):
        return self._connected

    def _subscribe_events(self):
        """Subscribe to .NET events via C# QuoteBuffer shim.
        All handlers run as pure .NET delegates — no pythonnet dispatch."""
        if self._events_subscribed or not self._client or not self._connected:
            return
        global _quote_buffer
        if _quote_buffer is not None:
            try:
                target = (self.dd.get("ea_account_info", {}).get(self.account_id, {}).get("symbol", "") or "")
                _quote_buffer.SubscribeMT5(self._client, self.account_id, target)
                self._events_subscribed = True
                logger.info("[%s] MT5 Events subscribed via C# QuoteBuffer (symbol=%s)", self.account_id, target)
            except Exception as e:
                logger.warning("[%s] Failed to subscribe via QuoteBuffer: %s", self.account_id, e)
        else:
            logger.info("[%s] QuoteBuffer not available — polling-only mode", self.account_id)

    def _unsubscribe_events(self):
        """Unsubscribe .NET event handlers. Safe to call multiple times."""
        if not self._events_subscribed or not self._client:
            return
        # Remove from QuoteBuffer FIRST (C# side) — this stops new callbacks
        # from being dispatched before we touch the .NET event list, preventing
        # the CLR access violation from concurrent OnQuote dispatch.
        global _quote_buffer
        if _quote_buffer is not None:
            try:
                _quote_buffer.RemoveAccount(self.account_id)
            except Exception:
                pass
        # Brief yield so any in-flight C# callback completes before we
        # modify the delegate list.
        time.sleep(0.05)
        try:
            self._client.OnQuote -= self._on_quote
        except Exception:
            pass
        try:
            self._client.OnOrderUpdate -= self._on_order_update
        except Exception:
            pass
        self._events_subscribed = False

    def _deferred_subscribe(self):
        """Subscribe .NET events via C# QuoteBuffer.
        With QuoteBuffer handling events natively in C#, no deferral needed."""
        if self._connected and self._running:
            try:
                if self._client and hasattr(self._client, 'ProcessServerMessagesInThread') and not self._client.ProcessServerMessagesInThread:
                    self._client.ProcessServerMessagesInThread = True
                    logger.info("[%s] MT5 ProcessServerMessagesInThread enabled", self.account_id)
            except Exception as pmt_err:
                logger.warning("[%s] Could not set ProcessServerMessagesInThread: %s", self.account_id, pmt_err)
            self._subscribe_events()
            logger.info("[%s] MT5 Events subscribed (immediate via QuoteBuffer)", self.account_id)

    def start(self):
        """Connect to the MT5 server."""
        self._last_error = None
        # Mark running BEFORE attempting connect so the heartbeat thread
        # always starts — it handles auto-reconnect on failure.
        self._running = True
        if not _load_clr():
            self._last_error = (
                "pythonnet CLR failed to initialize — check server logs for details. "
                "Ensure .NET 8 Runtime is installed: "
                "https://aka.ms/dotnet/8.0/dotnet-runtime-win-x64.exe"
            )
            logger.error("[%s] Cannot start — %s", self.account_id, self._last_error)
            return False


        try:
            from mtapi.mt5 import MT5API

            login = int(self.config["login"])
            password = str(self.config["password"])
            server = str(self.config["server"])
            port = int(self.config.get("port", 443))
            connect_timeout_sec = int(self.config.get("connect_timeout_sec", 60))

            logger.info("[%s] Connecting to MT5 server %s:%d ...", self.account_id, server, port)
            # Per-server lock: accounts on DIFFERENT broker servers connect in parallel.
            # Accounts on the SAME server still serialize (shared MT5API internal buffers).
            # Per-account gate: suppresses only THIS account's heartbeat during connect.
            _server_lock = _get_mt5_server_lock(server)
            with _server_lock:
                _mt5_gate_enter(self.account_id)
                logger.info("[%s] Gate entered for connection init (server lock: %s)", self.account_id, server)

                # Tear down any previous client under the connect lock with the gate closed
                self._cleanup_for_reconnect()

                time.sleep(1)  # Settle for .NET thread pool to drain callbacks

                logger.info("[%s] Creating MT5API object (under lock)...", self.account_id)
                self._client = MT5API(login, password, server, port)
                logger.info("[%s] MT5API object created", self.account_id)

                # Enable background thread for processing server messages BEFORE Connect().
                # This is required so incoming AccountInfo packets from the broker are
                # dispatched immediately; without it, Connect() hangs with "waiting account info".
                # UseConnectTask is left at its DEFAULT (True / ConnectInTask path) — setting it
                # False causes "waiting account info" timeouts on DUKA/FP/FXV brokers.
                # The Orbex ConnectLock race (2nd/3rd account on same server) is handled instead
                # by the 10-second settle delay in _run_mt5_for_server between same-server accounts.
                try:
                    self._client.ProcessServerMessagesInThread = True
                    logger.info("[%s] ProcessServerMessagesInThread set to True", self.account_id)
                except Exception as pmt_err:
                    logger.warning("[%s] Could not set ProcessServerMessagesInThread: %s", self.account_id, pmt_err)

                try:
                    # ConnectTimeout: overall timeout across all cluster members (60s)
                    self._client.ConnectTimeout = connect_timeout_sec * 1000
                    self._client.ExecutionTimeout = 45000
                    logger.info("[%s] ConnectTimeout set to %dms", self.account_id, connect_timeout_sec * 1000)
                except Exception as cto_err:
                    logger.warning("[%s] Could not set ConnectTimeout: %s", self.account_id, cto_err)

                try:
                    def _prog_handler(sender, args):
                        p = getattr(args, 'Progress', args)
                        m = getattr(args, 'Message', '')
                        logger.info("[%s] Connect progress: %s %s", self.account_id, p, m)
                    self._client.OnConnectProgress += _prog_handler
                except Exception as cpe:
                    logger.debug("[%s] Could not hook OnConnectProgress: %s", self.account_id, cpe)

                if self._client is None:
                    self._last_error = "MT5API constructor returned None — .NET resources may not have been fully released. Try again."
                    logger.error("[%s] %s", self.account_id, self._last_error)
                    _mt5_gate_exit(self.account_id)
                    return False

                # Run Connect() with a timeout — it sometimes hangs forever.
                # Use a daemon thread so a hung Connect() doesn't block all
                # other accounts from proceeding through the serialization lock.
                connect_result = [None]  # [exception_or_None]
                def _do_connect():
                    try:
                        self._client.Connect()
                    except Exception as ex:
                        connect_result[0] = ex

                join_timeout = connect_timeout_sec + 4
                logger.info("[%s] Calling Connect() (%ds timeout)...", self.account_id, join_timeout)
                ct = threading.Thread(target=_do_connect, daemon=True)
                ct.start()
                ct.join(timeout=join_timeout)

                if ct.is_alive():
                    logger.warning("[%s] Connect() timed out after %ds — will retry later", self.account_id, join_timeout)
                    self._last_error = f"MT5 Connect() timed out after {join_timeout}s"
                    self._connected = False
                    # Tear down the stuck client's .NET resources to prevent
                    # orphaned thread pool work items from causing AccessViolationException
                    stuck = self._client
                    self._client = None
                    try:
                        stuck.Disconnect()
                    except Exception:
                        pass
                    try:
                        if hasattr(stuck, 'Dispose'):
                            stuck.Dispose()
                    except Exception:
                        pass
                    # Let the server session cleanly close before allowing retries
                    time.sleep(3)
                elif connect_result[0] is not None:
                    logger.error("[%s] Connect() raised: %s", self.account_id, connect_result[0])
                    self._last_error = f"MT5 Connect() error: {connect_result[0]}"
                    self._connected = False
                    
                    # DO NOT call Disconnect() on an exception-failed MT5API object!
                    # Doing so triggers a fatal CLR System.AccessViolationException crash.
                    # We simply orphan it to the garbage collector and wait briefly for TCP teardown.
                    self._client = None
                    time.sleep(3)
                else:
                    _is_connected = self._client.Connected

                    if _is_connected:
                        _bal = 0.0
                        try:
                            acct = getattr(self._client, 'Account', None)
                            if acct:
                                _bal = float(getattr(acct, 'Balance', 0) or 0)
                        except Exception:
                            pass
                        logger.info("[%s] Connected! Balance: %.2f Equity: %.2f",
                                    self.account_id,
                                    _bal,
                                    float(self._client.AccountEquity) if hasattr(self._client, 'AccountEquity') else 0)

                        # Register for callback management first, then do the
                        # definitive data push.
                        _register_account(self)

                        # Active-wait for BOTH Account.Balance AND AccountEquity
                        # to be non-zero before pushing (pure property check, no order queries).
                        _acct_wait_deadline = time.time() + 3.0
                        _acct_bal = 0.0
                        _acct_eq = 0.0
                        while time.time() < _acct_wait_deadline:
                            try:
                                _acct_obj = getattr(self._client, 'Account', None)
                                _acct_bal = float(getattr(_acct_obj, 'Balance', 0) or 0) if _acct_obj else 0.0
                                _acct_eq  = float(getattr(self._client, 'AccountEquity', 0) or 0)
                                if _acct_bal != 0.0 and _acct_eq != 0.0:
                                    break
                            except Exception:
                                pass
                            time.sleep(0.2)
                        _elapsed = round(3.0 - max(0.0, _acct_wait_deadline - time.time()), 2)
                        logger.info("[%s] Account data ready after ~%.1fs (bal=%.2f eq=%.2f) — pushing",
                                    self.account_id, _elapsed, _acct_bal, _acct_eq)

                        # Single definitive push — Account.Balance is now populated
                        self._push_account_info()
                        # Defer position queries during batch connect to avoid CPU starvation
                        if not _is_batch_connecting:
                            self._push_positions()
                        self._connected = True

                        logger.info("[%s] Post-connect push done (balance=%.2f equity=%.2f pnl=%.2f)",
                                    self.account_id,
                                    self.dd["ea_account_info"].get(self.account_id, {}).get("balance") or 0,
                                    self.dd["ea_account_info"].get(self.account_id, {}).get("equity") or 0,
                                    self.dd["ea_account_info"].get(self.account_id, {}).get("total_pnl") or 0)
                    else:
                        self._last_error = "MT5 Connection failed — check server/login/password"
                        logger.error("[%s] %s", self.account_id, self._last_error)

                # Brief settle before releasing lock
                time.sleep(0.5)

                # Exit per-account gate — settle complete, heartbeat for this account may resume
                _mt5_gate_exit(self.account_id)
                logger.info("[%s] Gate exited (heartbeat may resume)", self.account_id)

            # If not in batch connect, subscribe events and start heartbeat immediately.
            # During batch connect, this is deferred to after the entire batch finishes
            # so early-connected accounts don't consume CPU while later accounts connect.
            if not _is_batch_connecting:
                if self._connected:
                    self._deferred_subscribe()

                if self._quote_thread is None or not self._quote_thread.is_alive():
                    self._quote_thread = threading.Thread(
                        target=self._heartbeat_loop, daemon=True,
                        name=f"MT5Direct-{self.account_id}")
                    self._quote_thread.start()

            return self._connected
        except Exception as e:
            self._last_error = str(e)
            logger.error("[%s] MT5 Connection error: %s", self.account_id, e)
            self._connected = False
            # Ensure heartbeat thread runs for auto-reconnect even after exceptions
            self._running = True
            if self._quote_thread is None or not self._quote_thread.is_alive():
                self._quote_thread = threading.Thread(
                    target=self._heartbeat_loop, daemon=True,
                    name=f"MT5Direct-{self.account_id}")
                self._quote_thread.start()
            # Make sure gate is exited even on error
            try:
                _mt5_gate_exit(self.account_id)
            except Exception:
                pass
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
        """Disconnect from the MT5 server."""
        self._running = False
        self._set_disconnected_state()
        _unregister_account(self)
        # Wait for heartbeat thread to exit before tearing down .NET objects
        if self._quote_thread and self._quote_thread.is_alive():
            self._quote_thread.join(timeout=5)
        self._quote_thread = None
        # Properly tear down .NET client to prevent CLR corruption on reconnect
        self._cleanup_for_reconnect()
        # Brief settle delay to let .NET GC release resources before any reconnect
        time.sleep(1)
        logger.info("[%s] MT5 Disconnected", self.account_id)

    def _heartbeat_loop(self):
        """Safety-net sync: re-push account info and positions every 30s.
        Persists through disconnections — triggers reconnect with backoff."""
        # Brief random stagger (0-2s) to desynchronize heartbeat threads
        time.sleep(_random.uniform(0, 2))
        while self._running:
            try:
                if self._connected:
                    # Skip .NET calls while batch connect is running or THIS account is mid-Connect().
                    # With per-server locks, other accounts connecting to different servers
                    # no longer block this heartbeat — only our own connect does.
                    if _is_batch_connecting or _mt5_account_is_connecting(self.account_id):
                        time.sleep(2)
                        continue
                    # Check if an order update callback set the pending flag
                    if self._order_update_pending.is_set():
                        self._order_update_pending.clear()
                        _heartbeat_sem.acquire()
                        try:
                            self._push_account_info()
                            self._push_positions()
                        finally:
                            _heartbeat_sem.release()
                        continue
                    # Throttle concurrent .NET API calls across all accounts
                    _heartbeat_sem.acquire()
                    try:
                        self._push_account_info()
                        self._push_positions()
                    finally:
                        _heartbeat_sem.release()
                    # Check if connection silently died
                    if not self._check_connection():
                        continue
                    # Sleep in short increments — polling every 5s
                    for _ in range(5):
                        if self._order_update_pending.is_set() or not self._running:
                            break
                        # Check C# QuoteBuffer for order updates
                        if _quote_buffer is not None:
                            try:
                                if _quote_buffer.CheckAndClearOrderUpdate(self.account_id):
                                    self._order_update_pending.set()
                                    break
                            except Exception:
                                pass
                        time.sleep(1)
                else:
                    # Disconnected — attempt reconnect with backoff
                    self._set_disconnected_state()
                    self._attempt_reconnect()
            except Exception as e:
                logger.error("[%s] MT5 Heartbeat error: %s", self.account_id, e)
                if not self._check_connection():
                    continue
                time.sleep(30)

    def _check_connection(self):
        """Check if still connected; if not, mark as disconnected."""
        try:
            if self._client and self._client.Connected:
                return True
        except Exception:
            pass
        if self._connected:
            logger.warning("[%s] MT5 Connection lost (detected by heartbeat)", self.account_id)
            self._set_disconnected_state()
        return False

    def _attempt_reconnect(self):
        """Try to reconnect with exponential backoff."""
        if not self._running:
            return
        # Do NOT reconnect while the startup batch is still connecting other
        # accounts — the CLR cannot safely handle concurrent connect+cleanup.
        if _is_batch_connecting:
            logger.debug("[%s] MT5 Reconnect deferred — batch connect in progress", self.account_id)
            time.sleep(5)  # prevent tight spin-loop while batch is running
            return
        self._reconnect_attempt += 1
        # Per-account stagger so failed accounts don't all collide on _mt5_connect_lock at the same second
        stagger = (abs(hash(self.account_id)) % 30) / 10.0 + 0.5
        delay = self._reconnect_delay + stagger
        logger.info("[%s] MT5 Attempting reconnect (attempt #%d, waiting %.1fs)...",
                    self.account_id, self._reconnect_attempt, delay)
        # Sleep in small increments so we can exit quickly if stopped
        for _ in range(int(delay * 2)):
            if not self._running:
                return
            time.sleep(0.5)
        if not self._running:
            return
        try:
            # start() safely handles cleanup under _mt_connect_lock with gate closed
            if not self._running:
                return
            ok = self.start()
            if ok:
                logger.info("[%s] MT5 Reconnected successfully after %d attempt(s)",
                            self.account_id, self._reconnect_attempt)
                self._reconnect_delay = RECONNECT_BASE_DELAY
                self._reconnect_attempt = 0
            else:
                logger.warning("[%s] MT5 Reconnect failed: %s", self.account_id, self._last_error)
                self._reconnect_delay = min(delay * RECONNECT_BACKOFF, RECONNECT_MAX_DELAY)
        except Exception as e:
            logger.error("[%s] MT5 Reconnect error: %s", self.account_id, e)
            self._reconnect_delay = min(delay * RECONNECT_BACKOFF, RECONNECT_MAX_DELAY)

    def _cleanup_for_reconnect(self):
        """Tear down stale .NET client objects before reconnecting."""
        self._unsubscribe_events()
        # Let CLR settle after event removal before calling Disconnect —
        # prevents a final OnDisconnect callback from racing a torn event list.
        time.sleep(0.2)
        try:
            if self._client:
                try:
                    self._client.Disconnect()
                except Exception:
                    pass
                try:
                    if hasattr(self._client, 'Dispose'):
                        self._client.Dispose()
                except Exception:
                    pass
        except Exception:
            pass
        self._client = None

    def _push_account_info(self):
        """Push account data into ea_account_info."""
        if not self._client:
            return
        # Get or create info dict — store immediately so partial updates aren't lost
        info = self.dd["ea_account_info"].get(self.account_id, {})
        self.dd["ea_account_info"][self.account_id] = info
        info["conn_type"] = "mt5_direct"

        # Account properties — MT5 API uses different property names than MT4
        # Direct client properties: AccountEquity, AccountFreeMargin, AccountMargin, AccountProfit
        for prop, attr in [("equity", "AccountEquity"), ("free_margin", "AccountFreeMargin"),
                           ("margin", "AccountMargin")]:
            try:
                val = getattr(self._client, attr, None)
                if val is not None:
                    info[prop] = float(val)
            except Exception:
                pass

        # Try direct AccountBalance / AccountProfit properties first — these are
        # available immediately after Connect() returns, unlike the Account
        # sub-object (Account.Balance) which is populated asynchronously via a
        # server data packet that arrives with a short delay.  This is the root
        # cause of MT5 not showing PnL immediately on connect while MT4 does.
        for prop, attr in [("balance", "AccountBalance"), ("leverage", "AccountLeverage"),
                           ("credit", "AccountCredit")]:
            try:
                val = getattr(self._client, attr, None)
                if val is not None:
                    info[prop] = int(val) if prop == "leverage" else float(val)
            except Exception:
                pass
        # MT5 API exposes AccountCurrency directly (e.g. "USD", "EUR")
        try:
            cur = getattr(self._client, "AccountCurrency", None)
            if cur is not None:
                s = str(cur).strip().upper()
                if len(s) == 3 and s.isalpha():
                    info["account_currency"] = s
        except Exception:
            pass

        # Account sub-object properties: Balance, Leverage (may be populated with a
        # delay after connect — only overwrite if we have a non-zero value so we
        # don't clobber the direct-property values with zeros)
        try:
            acct = self._client.Account if hasattr(self._client, 'Account') else None
            if acct:
                # Debug: log account sub-object properties once
                if not getattr(self, '_acct_props_logged', False):
                    try:
                        acct_attrs = [a for a in dir(acct) if not a.startswith('_')]
                        logger.info("[%s] MT5 Account sub-object attrs: %s", self.account_id, acct_attrs)
                        self._acct_props_logged = True
                    except Exception:
                        pass
                for prop, attr in [("balance", "Balance"), ("leverage", "Leverage")]:
                    try:
                        val = getattr(acct, attr, None)
                        # Only overwrite if sub-object has a meaningful (non-zero) value
                        # — avoids clobbering the direct-property value with a
                        # transient zero while the account packet is in-flight.
                        if val is not None and float(val) != 0.0:
                            info[prop] = int(val) if prop == "leverage" else float(val)
                    except Exception:
                        pass

                # Detect netting mode via Account.TradeMode.
                # MT5 TradeMode: 0=Demo hedge, 1=Contest/Netting, 2=Real hedge, etc.
                # The canonical netting value is ACCOUNT_TRADE_MODE_NETTING = 1,
                # but some brokers use 0 for netting on demo — so we also check
                # the string representation for 'netting'.
                try:
                    trade_mode = getattr(acct, 'TradeMode', None)
                    if trade_mode is not None:
                        tm_str = str(trade_mode).lower()
                        is_netting = ('netting' in tm_str) or (str(trade_mode) == '1')
                        prev_netting = info.get('netting_mode', None)
                        info['netting_mode'] = is_netting
                        if prev_netting != is_netting:
                            logger.info("[%s] MT5 netting_mode=%s (TradeMode=%s)",
                                        self.account_id, is_netting, trade_mode)
                except Exception:
                    pass
        except Exception:
            pass

        # Statement identity fields & metadata (always push, with or without AccountRec)
        try:
            # login: numeric login from config, MT5API.User, or Account.Login
            login_val = self.config.get("login") or getattr(self._client, "User", None) or (getattr(acct, "Login", None) if acct else None)
            if login_val is not None:
                info["login"] = str(login_val).strip()

            # server: ServerName or config
            srv = str(getattr(self._client, "ServerName", "") or self.config.get("server", "")).strip()
            if srv:
                info["server"] = srv

            # company / broker: AccountCompanyName from MT5API, or config
            comp = getattr(self._client, "AccountCompanyName", None) or self.config.get("company") or self.config.get("broker")
            if comp and str(comp).strip():
                info["company"] = str(comp).strip()
                info["broker"] = str(comp).strip()

            # account owner name: config first, then UserName from MT5 AccountRec
            cfg_owner = self.config.get("account_name") or self.config.get("name")
            if cfg_owner:
                info["account_name"] = str(cfg_owner).strip()
                info["name"] = str(cfg_owner).strip()
            else:
                uname = getattr(acct, "UserName", None) if acct else None
                if uname and str(uname).strip():
                    info["account_name"] = str(uname).strip()
                    info["name"] = str(uname).strip()

            # margin_type and trade_mode
            info["margin_type"] = "Netting" if info.get("netting_mode") else "Hedge"
            acct_type_str = str(getattr(acct, "Type", "") if acct else "").lower()
            if "demo" in acct_type_str or "demo" in str(self.config.get("server", "")).lower():
                info["trade_mode"] = "demo"
            else:
                info["trade_mode"] = "real"
        except Exception:
            pass


        # Push quote data for subscribed symbol — prefer C# buffer
        target_symbol = info.get("symbol", "")
        if target_symbol:
            quote_ok = False
            # Method 0: C# QuoteBuffer (real-time, zero .NET calls from Python)
            if _quote_buffer is not None:
                try:
                    qb_quote = _quote_buffer.GetQuote(self.account_id)
                    if qb_quote is not None:
                        info["bid"] = float(qb_quote.Bid)
                        info["ask"] = float(qb_quote.Ask)
                        info["quote_symbol"] = target_symbol.upper()
                        info["spread"] = float(qb_quote.Spread)
                        quote_ok = True
                except Exception:
                    pass
            # Method 1: GetQuote polling (fallback)
            if not quote_ok:
                try:
                    quote = self._client.GetQuote(target_symbol)
                    if quote:
                        info["bid"] = float(quote.Bid)
                        info["ask"] = float(quote.Ask)
                        info["quote_symbol"] = target_symbol.upper()
                        if info["bid"] > 0 and info["ask"] > 0:
                            pair = target_symbol.upper()
                            pip_mult = 1000 if "JPY" in pair else 100000
                            info["spread"] = round((info["ask"] - info["bid"]) * pip_mult, 1)
                except Exception:
                    pass  # Quote not available yet

        # Cache ALL symbols from MT5 Symbols.Infos (dictionary keyed by symbol name)
        try:
            symbols_obj = getattr(self._client, 'Symbols', None)
            if symbols_obj:
                infos = getattr(symbols_obj, 'Infos', None)
                if infos and hasattr(infos, 'Keys'):
                    tracked = set()
                    cfg_sym = self.config.get("symbol") or self.config.get("symbols")
                    if cfg_sym:
                        if isinstance(cfg_sym, list):
                            tracked.update(str(s).strip().upper() for s in cfg_sym)
                        else:
                            tracked.update(s.strip().upper() for s in str(cfg_sym).split(",") if s.strip())
                    ea_sym = self.dd.get("ea_account_info", {}).get(self.account_id, {}).get("symbol")
                    if ea_sym:
                        tracked.add(str(ea_sym).strip().upper())

                    new_cache = {}
                    try:
                        for sym_name in infos.Keys:
                            try:
                                sn_upper = str(sym_name).strip().upper()
                                if not sn_upper:
                                    continue
                                # Skip non-forex and non-tracked symbols (eliminates 900+ stock CFDs)
                                if not _is_forex_or_tracked(sn_upper, tracked):
                                    continue
                                # Swap data is in GetGroup, NOT in Infos values
                                sl = 0.0
                                ss = 0.0
                                try:
                                    grp = symbols_obj.GetGroup(sym_name)
                                    if grp:
                                        sl = float(getattr(grp, 'SwapLong', 0) or 0)
                                        ss = float(getattr(grp, 'SwapShort', 0) or 0)
                                except Exception:
                                    pass
                                entry = {"swap_long": sl, "swap_short": ss}
                                new_cache[sn_upper] = entry
                            except Exception:
                                continue
                    except Exception:
                        pass
                    if new_cache:
                        self._symbol_cache = new_cache
                        if not getattr(self, '_cache_sample_logged', False):
                            # Show FX pairs in sample, not stocks
                            fx_sample = {k: v for k, v in new_cache.items()
                                         if len(k) == 6 and k.isalpha() and (v['swap_long'] != 0 or v['swap_short'] != 0)}
                            sample = dict(list(fx_sample.items())[:3]) if fx_sample else dict(list(new_cache.items())[:3])
                            logger.info("[%s] MT5 _symbol_cache populated: %d symbols, fx_swap_sample: %s",
                                        self.account_id, len(new_cache), sample)
                            self._cache_sample_logged = True
        except Exception as e:
            logger.warning("[%s] Error in MT5 _push_account_info: %s", self.account_id, e, exc_info=True)


        # Check if direct properties are stale (async update delay after connection)
        # If equity equals balance, but there are open positions, override with calculated values
        try:
            _eq = info.get("equity", 0.0)
            _bal = info.get("balance", 0.0)
            if _eq == _bal and _eq > 0:
                _orders = self._get_open_orders()
                if _orders:
                    _calc_profit = sum(o.get('Profit', 0.0) + o.get('Swap', 0.0) for o in _orders)
                    if _calc_profit != 0.0:
                        info["equity"] = _bal + _calc_profit
                        # If we have margin, free margin is equity - margin
                        _margin = info.get("margin", 0.0)
                        info["free_margin"] = info["equity"] - _margin
        except Exception:
            pass

        if self._connected:
            info["connected"] = True
            info["online"] = True
        info["last_update"] = time.time()
        self.dd["ea_heartbeats"][self.account_id] = time.time()

    def _confirm_closed_tickets(self, prev_tickets):
        """Query recent MT5 order/deal history to verify if previously open tickets were closed on broker."""
        if not prev_tickets or not self._client or not self._connected:
            return False
        try:
            from datetime import datetime as _dt, timedelta as _td
            now_utc = _dt.utcnow()
            from_ts = now_utc - _td(hours=24)
            to_ts = now_utc + _td(hours=24)
            _heartbeat_sem.acquire()
            try:
                with _clr_lock:
                    if hasattr(self._client, 'DownloadOrderHistoryTimeout'):
                        try:
                            self._client.DownloadOrderHistoryTimeout = 10000
                        except Exception:
                            pass
                    hist = self._client.DownloadOrderHistory(from_ts, to_ts)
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

                    if hist is not None:
                        if hasattr(hist, 'Orders') and hist.Orders:
                            for o in hist.Orders:
                                for attr in ('Ticket', 'Id', 'PositionId'):
                                    _add_ticket(getattr(o, attr, 0))
                        if hasattr(hist, 'InternalDeals') and hist.InternalDeals:
                            for d in hist.InternalDeals:
                                d_dir = str(getattr(d, 'Direction', '')).lower()
                                if d_dir == 'in' or d_dir.endswith('.in'):
                                    continue
                                for attr in ('PositionTicket', 'TicketNumber', 'OrderTicket', 'Ticket'):
                                    _add_ticket(getattr(d, attr, 0))
                        if not hasattr(hist, 'Orders') and not hasattr(hist, 'InternalDeals'):
                            for o in list(hist):
                                for attr in ('Ticket', 'Order', 'TicketId', 'PositionId'):
                                    _add_ticket(getattr(o, attr, 0))
            finally:
                _heartbeat_sem.release()
            for t in prev_tickets:
                norm_t = _normalize_ticket(t)
                if (
                    t in closed_tickets
                    or str(t) in closed_tickets
                    or (str(t).isdigit() and int(t) in closed_tickets)
                    or norm_t in closed_tickets
                    or str(norm_t) in closed_tickets
                ):
                    logger.info("[%s] _confirm_closed_tickets: confirmed ticket %s closed in history!", self.account_id, t)
                    return True
        except Exception as e:
            logger.debug("[%s] Error checking closed tickets history: %s", self.account_id, e)
        return False

    def _push_positions(self):
        """Push open position tickets into ea_account_info."""
        if not self._client or not self._connected:
            return
        try:
            info = self.dd["ea_account_info"].get(self.account_id, {})
            # Get open orders from the client
            orders = self._get_open_orders()
            # Filter to only include active market positions (exclude pending limit/stop orders)
            active_types = ('buy', 'sell', '0', '1', 'op_buy', 'op_sell', 'position_type_buy', 'position_type_sell')
            
            tickets = [o['Ticket'] for o in orders if str(o.get('Type', '')).lower() in active_types]
            if logger.isEnabledFor(logging.DEBUG):
                raw_types = [str(o.get('Type', '')) for o in orders]
                logger.debug("[%s] MT5 _push_positions raw_types: %s -> %d tickets", self.account_id, raw_types, len(tickets))
            
            # Zero-drop debounce guard: if we previously had N positions and now see 0,
            # require order history confirmation (or 10 consecutive zero reads) before accepting 0 positions.
            prev_tickets = info.get("open_tickets")
            history_confirmed_zero = None
            if prev_tickets and len(prev_tickets) > 0 and len(tickets) == 0:
                history_confirmed_zero = self._confirm_closed_tickets(prev_tickets)
                if history_confirmed_zero:
                    logger.info("[%s] _push_positions: closed ticket confirmed in order history — immediately confirming zero positions!", self.account_id)
                    self._empty_reads = 10
                else:
                    self._empty_reads += 1
                    if self._empty_reads < 10:
                        logger.warning(
                            "[%s] _push_positions: 0 orders returned but had %d open — "
                            "order history does not confirm closure (%d/10 polls). "
                            "Holding previous tickets to prevent false cascade.",
                            self.account_id, len(prev_tickets), self._empty_reads
                        )
                        return
                    logger.info(
                        "[%s] _push_positions: 0 orders persisted over 10 polls without order history confirmation — accepting 0 positions.",
                        self.account_id
                    )
            else:
                self._empty_reads = 0

            # ── PARTIAL-READ DROP GUARD ───────────────────────────────────────
            # Detect when the MT5 API returns a suspiciously smaller position
            # list than previously known (e.g. truncated IEnumerable during broker reset).
            if prev_tickets and len(prev_tickets) > 4:
                drop_count = len(prev_tickets) - len(tickets)
                drop_ratio = drop_count / len(prev_tickets)
                if drop_ratio > 0.15:
                    if len(tickets) == 0:
                        confirmed = (
                            history_confirmed_zero
                            if history_confirmed_zero is not None
                            else self._confirm_closed_tickets(prev_tickets)
                        )
                        if confirmed:
                            logger.info("[%s] _push_positions: zero positions confirmed via order history — bypassing drop guard", self.account_id)
                        elif self._empty_reads >= 10:
                            logger.info("[%s] _push_positions: zero positions already confirmed over %d polls — bypassing drop guard", self.account_id, self._empty_reads)
                        else:
                            self._partial_read_count += 1
                            if self._partial_read_count < 10:
                                logger.warning(
                                    "[%s] _push_positions: zero positions without order history confirmation — "
                                    "holding drop guard (poll %d/10) to prevent false liquidation.",
                                    self.account_id, self._partial_read_count
                                )
                                return
                            logger.info("[%s] _push_positions: zero positions persisted over 10 polls — accepting 0 positions", self.account_id)
                    else:
                        self._partial_read_count += 1
                        if self._partial_read_count < 3:
                            logger.warning(
                                "[%s] _push_positions: PARTIAL-READ DROP GUARD triggered — "
                                "prev=%d tickets, now=%d tickets (drop=%.0f%%, poll %d/3). "
                                "Likely broker session reset or truncated IEnumerable. "
                                "Skipping open_tickets update to prevent false cascade.",
                                self.account_id, len(prev_tickets), len(tickets), drop_ratio * 100, self._partial_read_count
                            )
                            return
                        logger.info("[%s] _push_positions: position drop > 15%% confirmed over 3 polls — updating open_tickets to %d",
                                    self.account_id, len(tickets))

            self._partial_read_count = 0


            info["open_tickets"] = tickets
            info["positions"] = len(tickets)
            # Aggregate PnL — use AccountProfit as the PRIMARY source.
            # It is a live direct property on MT5API, always in deposit currency,
            # and is correct as soon as the server delivers account data.
            # equity-balance is kept as fallback only: AccountEquity can lag
            # behind on first push (ProcessServerMessagesInThread async delivery)
            # causing a transient pnl=0 if equity hasn't been updated yet.
            try:
                ap = getattr(self._client, 'AccountProfit', None)
                if ap is not None:
                    info["total_pnl"] = round(float(ap), 2)
                else:
                    bal = info.get("balance")
                    eq  = info.get("equity")
                    if bal is not None and eq is not None and eq > 0 and bal > 0:
                        info["total_pnl"] = round(eq - bal, 2)
                    else:
                        info["total_pnl"] = round(sum(o.get('Profit', 0) for o in orders), 2)
            except Exception:
                info["total_pnl"] = round(sum(o.get('Profit', 0) for o in orders), 2)
            info["total_swap"] = sum(o.get('Swap', 0) for o in orders)
            # Signed lots: buy = positive, sell = negative
            _buy_types = ('buy', '0', 'op_buy')
            info["total_lots"] = round(
                sum(o.get('Lots', 0) if str(o.get('Type', '')).lower() in _buy_types
                    else -o.get('Lots', 0)
                    for o in orders), 2)
            # Per-instrument lots breakdown
            _lbi = {}
            for o in orders:
                sym = o.get('Symbol', 'Unknown')
                lots = o.get('Lots', 0)
                if sym not in _lbi:
                    _lbi[sym] = {"buy": 0, "sell": 0}
                if str(o.get('Type', '')).lower() in _buy_types:
                    _lbi[sym]["buy"] = round(_lbi[sym]["buy"] + lots, 2)
                else:
                    _lbi[sym]["sell"] = round(_lbi[sym]["sell"] + lots, 2)
            info["lots_by_instrument"] = _lbi

            # Per-instrument swap breakdown
            _sbi = {}
            for o in orders:
                sym = o.get('Symbol', 'Unknown')
                swap = o.get('Swap', 0.0)
                _sbi[sym] = round(_sbi.get(sym, 0.0) + swap, 2)
            info["swap_by_instrument"] = _sbi
            # Store position details for cycle age tracking
            pos_details = []
            for o in orders:
                oe = None
                ot = o.get('OpenTime', '')
                if ot:
                    oe = _parse_open_time(ot)
                pos_details.append({
                    "ticket": o['Ticket'],
                    "symbol": o.get('Symbol', ''),
                    "comment": o.get('Comment', ''),
                    "open_epoch": oe,
                    "lots": float(o.get('Lots', 0.0) or 0.0),
                    "open_price": float(o.get('OpenPrice', 0.0) or 0.0),
                    "swap": float(o.get('Swap', 0.0) or 0.0),
                })
            info["position_details"] = pos_details
            info["positions_unknown"] = False
            info["connected"] = True
            info["online"] = True
            info["last_update"] = time.time()
            self.dd["ea_account_info"][self.account_id] = info
        except Exception as e:
            logger.error("[%s] MT5 Push positions error: %s", self.account_id, e)

    def _get_open_orders(self):
        """Get list of open positions from MT5API as plain Python dicts.
        All .NET attribute access happens inside _clr_lock to prevent
        concurrent pythonnet CLR corruption."""
        if not self._client:
            return []
        try:
            # Log available attrs once for diagnostics
            if not getattr(self, '_client_attrs_logged', False):
                self._client_attrs_logged = True
                try:
                    with _clr_lock:
                        relevant = [a for a in dir(self._client)
                                    if any(k in a.lower() for k in ('order', 'position', 'trade', 'open'))]
                    logger.info("[%s] MT5 client attrs: %s", self.account_id, relevant)
                except Exception:
                    pass

            # MT5: try Positions / OpenedPositions / GetPositions first (open trades)
            for attr in ('Positions', 'OpenedPositions', 'GetPositions',
                         'GetOpenedOrders', 'Orders'):
                if not hasattr(self._client, attr):
                    continue
                try:
                    with _clr_lock:
                        raw = getattr(self._client, attr)
                        # pythonnet MethodObject: try calling first, then iterating
                        raw_list = None
                        try:
                            raw_list = list(raw())
                        except Exception:
                            try:
                                raw_list = list(raw)
                            except Exception:
                                pass
                        if raw_list is not None:  # [] is valid (0 positions) — do NOT fall through
                            # Materialize all .NET attributes into pure Python dicts
                            result = []
                            for o in raw_list:
                                result.append({
                                    'Ticket': _normalize_ticket(getattr(o, 'Ticket', getattr(o, 'Id', 0))),
                                    'Symbol': str(getattr(o, 'Symbol', '')),
                                    'Type': str(getattr(o, 'Type', getattr(o, 'PositionType', getattr(o, 'OrderType', '')))),
                                    'Lots': float(getattr(o, 'Lots', getattr(o, 'Volume', 0))) / self.lot_divisor,
                                    'Comment': str(getattr(o, 'Comment', '')),
                                    'OpenPrice': float(getattr(o, 'OpenPrice', getattr(o, 'PriceOpen', 0))),
                                    'OpenTimeRaw': getattr(o, 'OpenTime', getattr(o, 'TimeCreate', None)),
                                    'OpenTime': str(getattr(o, 'OpenTime', getattr(o, 'TimeCreate', ''))),
                                    'TakeProfit': float(getattr(o, 'TakeProfit', getattr(o, 'Tp', getattr(o, 'PriceTP', 0)))),
                                    'StopLoss': float(getattr(o, 'StopLoss', getattr(o, 'Sl', getattr(o, 'PriceSL', 0)))),
                                    'Profit': float(getattr(o, 'Profit', 0)),
                                    'Swap': float(getattr(o, 'Swap', 0)),
                                })
                            logger.info("[%s] MT5 %s returned %d items", self.account_id, attr, len(result))
                            return result
                except Exception as e:
                    logger.warning("[%s] MT5 %s failed: %s", self.account_id, attr, e)
            return []
        except Exception as e:
            logger.error("[%s] MT5 Get open orders error: %s", self.account_id, e)
            return []

    def _get_pending_orders(self):
        """Get list of pending orders (limits/stops) from MT5API.
        In MT5, pending orders are separate from open positions."""
        if not self._client:
            return []
        try:
            # 'Orders' typically contains the pending orders in MT5API
            for attr in ('Orders', 'GetOpenedOrders'):
                if not hasattr(self._client, attr):
                    continue
                try:
                    with _clr_lock:
                        raw = getattr(self._client, attr)
                        raw_list = None
                        try:
                            raw_list = list(raw())
                        except Exception:
                            try:
                                raw_list = list(raw)
                            except Exception:
                                pass
                        if raw_list is not None:
                            result = []
                            for o in raw_list:
                                d = {}
                                for p in dir(o):
                                    if not p.startswith('_'):
                                        try:
                                            d[p] = getattr(o, p)
                                        except Exception:
                                            pass
                                if d.get('Ticket'):
                                    result.append(d)
                            return result
                except Exception as e:
                    logger.debug("[%s] MT5 _get_pending_orders attr %s failed: %s", self.account_id, attr, e)
            return []
        except Exception as e:
            logger.error("[%s] MT5 Get pending orders error: %s", self.account_id, e)
            return []

    def get_positions_for_import(self, pair_filter="", comment_filter=""):
        """Get open positions in import-compatible format."""
        positions = []
        try:
            orders = self._get_open_orders()
            if orders and not getattr(self, '_import_attrs_logged', False):
                self._import_attrs_logged = True
                logger.info("[%s] MT5 order keys: %s", self.account_id, list(orders[0].keys()))
            for o in orders:
                symbol = o['Symbol'].upper()
                if pair_filter and not (symbol.startswith(pair_filter.upper()) or pair_filter.upper().startswith(symbol)):
                    continue
                comment = o['Comment']
                if comment_filter:
                    raw_parts = [c.strip() for c in comment_filter.split(",")]
                    match_blank = any(cp.lower() in ("<blank>", "blank", '""', "''") or cp == "" for cp in raw_parts)
                    parts = [cp for cp in raw_parts if cp and cp.lower() not in ("<blank>", "blank", '""', "''")]
                    if not ((match_blank and not comment.strip()) or (parts and any(cp in comment for cp in parts))):
                        continue
                otype = o['Type'].lower()
                side = "buy" if otype in ('buy', '0', 'position_type_buy') else "sell"
                oe = _parse_open_time(o.get('OpenTimeRaw') or o.get('OpenTime')) if o.get('OpenTimeRaw') or o.get('OpenTime') else None
                positions.append({
                    "ticket": o['Ticket'],
                    "symbol": symbol,
                    "lots": o['Lots'],
                    "side": side,
                    "comment": comment,
                    "open_price": o['OpenPrice'],
                    "open_time": o['OpenTime'],
                    "open_epoch": oe,
                })
            logger.info("[%s] MT5 Import: found %d positions (pair=%s comment=%s)",
                        self.account_id, len(positions), pair_filter, comment_filter)
            if positions:
                sample = positions[0]
                logger.info("[%s] MT5 Import sample pos: ticket=%s lots=%s side=%s open_time=%r open_epoch=%s",
                            self.account_id, sample.get('ticket'), sample.get('lots'), sample.get('side'), sample.get('open_time'), sample.get('open_epoch'))
        except Exception as e:
            logger.error("[%s] MT5 get_positions_for_import error: %s", self.account_id, e)
        return positions

    def get_deal_history(self, from_ts, to_ts, fee_keywords=None, **kwargs):
        """Retrieve closed deal history from the MT5 server and compute PnL totals.

        Uses the two-step MT5 flow:
          1. MT5API.RequestHistory(from, to)  — triggers async download on server
          2. MT5API.GetHistoryOrders(from, to) — retrieves cached results

        Uses a poll-retry approach between the two calls for responsiveness.

        Args:
            from_ts: Start timestamp (Unix epoch, UTC).
            to_ts:   End timestamp (Unix epoch, UTC).
            fee_keywords: List of strings to match against deal Comment
                          for fee identification (e.g. ["Holding Fee"]).

        Returns:
            dict with keys: pnl (float), swap (float), fees (float), deal_count (int),
            or None on failure.
        """
        if not self._connected or not self._client:
            logger.warning("[%s] MT5 get_deal_history: not connected", self.account_id)
            return None
        if _is_batch_connecting:
            logger.info("[%s] MT5 Deferring deal history download until batch connection completes", self.account_id)
            return None
        if fee_keywords is None:
            fee_keywords = []
        exclude_balance = kwargs.get("exclude_balance", True)
        # comment_filters_kw: list of substrings; if non-empty, only trade deals whose
        # comment contains at least one string are counted (fee deals bypass this check).
        comment_filters_kw = [str(c) for c in kwargs.get("comment_filters", []) if str(c).strip()]
        try:
            import System
            from datetime import datetime as _dt, timezone as _tz


            # Convert Unix timestamps to .NET DateTime.
            # Pad ±3 hours for reliability (same as MT4).
            from_dt = _dt.fromtimestamp(from_ts, tz=_tz.utc)
            to_dt = _dt.fromtimestamp(to_ts, tz=_tz.utc)
            pad_h = 3
            net_from = System.DateTime(from_dt.year, from_dt.month, from_dt.day,
                                       from_dt.hour, from_dt.minute, from_dt.second).AddHours(-pad_h)
            net_to = System.DateTime(to_dt.year, to_dt.month, to_dt.day,
                                     to_dt.hour, to_dt.minute, to_dt.second).AddHours(pad_h)

            logger.info("[%s] Requesting MT5 order history %s → %s (padded ±%dh)",
                        self.account_id, from_dt.strftime("%Y-%m-%d"), to_dt.strftime("%Y-%m-%d"), pad_h)

            # DownloadOrderHistory returns an OrderHistoryEventArgs object.
            # Access .Orders on the result to get the actual collection.
            raw_orders = []

            logger.info("[%s] MT5 using DownloadOrderHistory → Orders", self.account_id)
            _heartbeat_sem.acquire()
            try:
                with _clr_lock:
                    # Set timeout if available (default may be too short)
                    if hasattr(self._client, 'DownloadOrderHistoryTimeout'):
                        try:
                            self._client.DownloadOrderHistoryTimeout = 15000  # 15s
                        except Exception:
                            pass
                    result = self._client.DownloadOrderHistory(net_from, net_to)
                    # result is OrderHistoryEventArgs — extract .Orders
                    if result is not None:
                        if hasattr(result, 'Orders') and result.Orders is not None:
                            raw_orders = list(result.Orders)
                            logger.info("[%s] MT5 DownloadOrderHistory: %d orders from .Orders",
                                        self.account_id, len(raw_orders))
                        else:
                            # Log all attributes for diagnostics
                            result_attrs = [a for a in dir(result) if not a.startswith('_')]
                            logger.warning("[%s] MT5 DownloadOrderHistory result has no .Orders — attrs: %s",
                                           self.account_id, result_attrs[:20])
                    else:
                        logger.warning("[%s] MT5 DownloadOrderHistory returned None", self.account_id)
            finally:
                _heartbeat_sem.release()

            logger.info("[%s] MT5 history: got %d orders", self.account_id, len(raw_orders))

            if not raw_orders:
                logger.warning("[%s] MT5 history: no orders returned", self.account_id)
                return {"pnl": 0.0, "swap": 0.0, "fees": 0.0, "deal_count": 0}

            # Compute totals
            total_pnl = 0.0
            total_swap = 0.0
            total_fees = 0.0
            deal_count = 0
            fee_kw_upper = [kw.upper() for kw in fee_keywords if kw]
            for bkw in ("FEE", "STORAGE FEE", "HOLDING FEE"):
                if bkw not in fee_kw_upper:
                    fee_kw_upper.append(bkw)
            by_symbol = {}  # { "EURUSD": {"pnl": 0.0, "lots": 0.0} }


            # Diagnostic: dump first order's attributes to debug filtering
            if raw_orders:
                o0 = raw_orders[0]
                with _clr_lock:
                    attrs = {}
                    for attr in ('Ticket', 'Id', 'OrderId', 'Profit', 'Swap', 'Commission',
                                 'Comment', 'Type', 'DealType', 'OrderType', 'State',
                                 'CloseTime', 'TimeCreate', 'OpenTime', 'Symbol',
                                 'Volume', 'Lots', 'ClosePrice', 'OpenPrice'):
                        try:
                            v = getattr(o0, attr, '__MISSING__')
                            if v != '__MISSING__':
                                attrs[attr] = str(v)
                        except Exception:
                            pass
                    # Also dump all .NET properties
                    try:
                        all_attrs = [a for a in dir(o0) if not a.startswith('_')]
                        attrs['__all_attrs__'] = ','.join(all_attrs[:40])
                    except Exception:
                        pass
                logger.info("[%s] MT5 history order[0] diagnostic: %s", self.account_id, attrs)

            deals_list = []

            for o in raw_orders:
                try:
                    with _clr_lock:
                        ticket = _normalize_ticket(getattr(o, 'Ticket', getattr(o, 'Id', 0)))
                        profit = float(getattr(o, 'Profit', 0))
                        swap = float(getattr(o, 'Swap', 0))
                        commission = float(getattr(o, 'Commission', 0) or 0)
                        fee = float(getattr(o, 'Fee', 0) or 0)
                        comment = str(getattr(o, 'Comment', ''))
                        deal_type = str(getattr(o, 'DealType', getattr(o, 'Type', ''))).lower()
                        close_time_raw = getattr(o, 'CloseTime', getattr(o, 'TimeCreate', None))
                        open_time_raw = getattr(o, 'OpenTime', None)
                        sym = str(getattr(o, 'Symbol', '') or '').upper().strip()
                        open_price = float(getattr(o, 'OpenPrice', getattr(o, 'Price', 0)) or 0)
                        close_price = float(getattr(o, 'ClosePrice', getattr(o, 'Price', 0)) or 0)
                        sl_val = float(getattr(o, 'StopLoss', 0) or 0)
                        tp_val = float(getattr(o, 'TakeProfit', 0) or 0)
                        lots = float(getattr(o, 'Volume', None) or getattr(o, 'Lots', 0) or 0) / self.lot_divisor

                    # Filter by close time within exact [from_ts, to_ts] range
                    if close_time_raw:
                        close_epoch = _parse_open_time(close_time_raw)
                        if close_epoch:
                            in_range = (from_ts <= close_epoch <= to_ts) or \
                                       (from_ts <= close_epoch + 25200 <= to_ts) or \
                                       (from_ts <= close_epoch + 21600 <= to_ts) or \
                                       (from_ts <= close_epoch + 28800 <= to_ts)
                            if not in_range:
                                continue

                    # Identify type of operation
                    is_trade = ('buy' in deal_type) or ('sell' in deal_type)
                    is_balance = ('balance' in deal_type) or ('credit' in deal_type) or deal_type in ('2', '3')

                    if is_trade:
                        # Apply comment filter if active (fee deals bypass this check)
                        if comment_filters_kw and not any(cf in comment for cf in comment_filters_kw):
                            continue  # skip deals not matching any comment filter
                        total_pnl += profit
                        total_swap += swap
                        total_fees += commission + fee
                        deal_count += 1
                        
                        if sym:
                            entry = by_symbol.setdefault(sym, {"pnl": 0.0, "lots": 0.0})
                            entry["pnl"] += profit
                            entry["lots"] += lots

                        deals_list.append({
                            "ticket": ticket,
                            "symbol": sym,
                            "type": deal_type,
                            "lots": round(lots, 2),
                            "open_price": open_price,
                            "close_price": close_price,
                            "open_time": str(open_time_raw or ""),
                            "close_time": str(close_time_raw or ""),
                            "profit": round(profit, 2),
                            "swap": round(swap, 2),
                            "commission": round(commission + fee, 2),
                            "taxes": 0.0,
                            "comment": comment,
                            "sl": sl_val,
                            "tp": tp_val,
                            "is_fee": False,
                            "fee_type": "trade",
                        })
                    else:
                        comment_upper = comment.upper()
                        is_fee = any(kw in comment_upper for kw in fee_kw_upper) or ('fee' in deal_type) or ('charge' in deal_type)
                        if is_fee:
                            fee_amount = profit + commission + fee
                            total_fees += fee_amount
                            deal_count += 1
                            fee_sym = extract_fee_symbol(comment, sym)
                            if fee_sym:
                                entry = by_symbol.setdefault(fee_sym, {"pnl": 0.0, "lots": 0.0, "fees": 0.0})
                                entry.setdefault("fees", 0.0)
                                entry["fees"] += fee_amount
                            is_storage = "STORAGE" in comment_upper
                            deals_list.append({
                                "ticket": ticket,
                                "symbol": fee_sym,
                                "type": deal_type,
                                "lots": 0.0,
                                "open_price": 0.0,
                                "close_price": 0.0,
                                "open_time": str(open_time_raw or ""),
                                "close_time": str(close_time_raw or ""),
                                "profit": round(profit, 2),
                                "swap": 0.0,
                                "commission": round(commission + fee, 2),
                                "taxes": 0.0,
                                "comment": comment,
                                "sl": 0.0,
                                "tp": 0.0,
                                "is_fee": True,
                                "fee_type": "storage_fee" if is_storage else "fee",
                            })
                        elif not exclude_balance:
                            deals_list.append({
                                "ticket": ticket,
                                "symbol": sym or "",
                                "type": deal_type,
                                "lots": 0.0,
                                "open_price": 0.0,
                                "close_price": 0.0,
                                "open_time": str(open_time_raw or ""),
                                "close_time": str(close_time_raw or ""),
                                "profit": round(profit, 2),
                                "swap": 0.0,
                                "commission": round(commission + fee, 2),
                                "taxes": 0.0,
                                "comment": comment,
                                "sl": 0.0,
                                "tp": 0.0,
                                "is_fee": False,
                                "fee_type": "balance",
                            })

                except Exception as e:
                    logger.warning("[%s] Error processing MT5 history deal: %s", self.account_id, e)
                    continue

            # Build per-symbol breakdown: hedge_lots = raw_lots / 2 (1 buy + 1 sell = 1 hedge lot)
            by_symbol_final = {}
            for sym, v in by_symbol.items():
                hedge_lots = round(v["lots"] / 2.0, 2)
                by_symbol_final[sym] = {
                    "pnl": round(v["pnl"], 2),
                    "hedge_lots": hedge_lots,
                    "pnl_per_lot": round(v["pnl"] / hedge_lots, 2) if hedge_lots > 0 else 0.0,
                    "fees": round(v.get("fees", 0.0), 2),
                }


            result = {
                "pnl": round(total_pnl, 2),
                "swap": round(total_swap, 2),
                "fees": round(total_fees, 2),
                "deal_count": deal_count,
                "by_symbol": by_symbol_final,
                "deals": deals_list,
            }
            if comment_filters_kw:
                logger.info("[%s] MT5 comment filter active: %s", self.account_id, comment_filters_kw)
            logger.info("[%s] MT5 deal history: %d raw, %d closed deals → pnl=%.2f swap=%.2f fees=%.2f pairs=%d",
                        self.account_id, len(raw_orders), deal_count,
                        result["pnl"], result["swap"], result["fees"], len(by_symbol_final))
            return result

        except Exception as e:
            logger.error("[%s] MT5 get_deal_history error: %s", self.account_id, e)
            return None

    def get_closed_ticket_price(self, ticket, symbol=""):
        """Get the actual close execution price of a closed position by ticket."""
        if not self._connected or not self._client:
            return None
        try:
            from datetime import datetime, timedelta
            now = datetime.now()
            net_from = now - timedelta(days=2)
            net_to = now + timedelta(hours=2)
            with _clr_lock:
                if hasattr(self._client, 'DownloadOrderHistoryTimeout'):
                    try:
                        self._client.DownloadOrderHistoryTimeout = 10000
                    except Exception:
                        pass
                result = self._client.DownloadOrderHistory(net_from, net_to)
                raw_orders = list(result.Orders) if (result and hasattr(result, 'Orders') and result.Orders) else []
                target_t = int(ticket)
                for o in raw_orders:
                    t = _normalize_ticket(getattr(o, 'Ticket', getattr(o, 'Id', 0)))
                    pos_id = _normalize_ticket(getattr(o, 'PositionId', 0))
                    if t == target_t or pos_id == target_t:
                        cp = getattr(o, 'ClosePrice', getattr(o, 'PriceClose', getattr(o, 'Price', None)))
                        if cp is not None and float(cp) > 0:
                            return float(cp)
        except Exception as e:
            logger.debug("[%s] MT5 get_closed_ticket_price error for %s: %s", self.account_id, ticket, e)
        return None

    def get_ticket_executed_prices(self, ticket, symbol=""):
        """Return (open_price, close_price) actual execution prices for a ticket from broker history.
        Either value may be None if not found. Uses DownloadOrderHistory for MT5 deal/order records."""
        open_price = None
        close_price = None
        if not self._connected or not self._client:
            return open_price, close_price
        try:
            from datetime import datetime, timedelta
            now = datetime.now()
            net_from = now - timedelta(days=2)
            net_to = now + timedelta(hours=2)
            with _clr_lock:
                if hasattr(self._client, 'DownloadOrderHistoryTimeout'):
                    try:
                        self._client.DownloadOrderHistoryTimeout = 10000
                    except Exception:
                        pass
                result = self._client.DownloadOrderHistory(net_from, net_to)
                raw_orders = list(result.Orders) if (result and hasattr(result, 'Orders') and result.Orders) else []
                target_t = int(ticket)
                for o in raw_orders:
                    t = _normalize_ticket(getattr(o, 'Ticket', getattr(o, 'Id', 0)))
                    pos_id = _normalize_ticket(getattr(o, 'PositionId', 0))
                    if t == target_t or pos_id == target_t:
                        op = getattr(o, 'OpenPrice', getattr(o, 'PriceOpen', None))
                        cp = getattr(o, 'ClosePrice', getattr(o, 'PriceClose', getattr(o, 'Price', None)))
                        if op is not None:
                            try:
                                if float(op) > 0:
                                    open_price = float(op)
                            except (TypeError, ValueError):
                                pass
                        if cp is not None:
                            try:
                                if float(cp) > 0:
                                    close_price = float(cp)
                            except (TypeError, ValueError):
                                pass
                        break
        except Exception as e:
            logger.debug("[%s] MT5 get_ticket_executed_prices error for %s: %s", self.account_id, ticket, e)
        # If open_price still not found, check live open positions
        if open_price is None:
            try:
                open_orders = self._get_open_orders() or []
                for o in open_orders:
                    if int(o.get('Ticket', 0)) == int(ticket):
                        op = o.get('OpenPrice')
                        if op and float(op) > 0:
                            open_price = float(op)
                        break
            except Exception as e:
                logger.debug("[%s] MT5 get_ticket_executed_prices (open pos) error for %s: %s", self.account_id, ticket, e)
        return open_price, close_price

    def _on_quote(self, quote):
        """Handle incoming quote from MT5 server."""
        if not _mt5_init_gate.is_set():
            return  # Suppress during connection init to prevent CLR crash
        try:
            info = self.dd["ea_account_info"].get(self.account_id, {})
            symbol = str(quote.Symbol).upper() if hasattr(quote, 'Symbol') else ""
            target = (info.get("symbol") or "").upper()
            # Case-insensitive match, handle broker suffixes
            if symbol and target and (symbol.startswith(target) or target.startswith(symbol)):
                bid = float(quote.Bid) if hasattr(quote, 'Bid') else None
                ask = float(quote.Ask) if hasattr(quote, 'Ask') else None
                if bid and ask:
                    info["bid"] = bid
                    info["ask"] = ask
                    info["quote_symbol"] = target
                    pip_mult = 1000 if "JPY" in target else 100000
                    info["spread"] = round((ask - bid) * pip_mult, 1)
                    info["last_update"] = time.time()
                    self.dd["ea_account_info"][self.account_id] = info
                    self.dd["ea_heartbeats"][self.account_id] = time.time()
                    _quote_wakeup.set()  # Wake command loop immediately
        except Exception as e:
            logger.error("[%s] MT5 Quote event error: %s", self.account_id, e)

    def _on_order_update(self, update):
        """Handle order update from MT5 server.
        IMPORTANT: This runs on a .NET thread pool thread. Do NOT call
        any .NET iteration here — set flag for heartbeat loop instead."""
        if not _mt5_init_gate.is_set():
            return
        self._order_update_pending.set()

    # ── Async trade helpers ──────────────────────────────────────────────
    _request_id_counter = 0
    _request_id_lock = threading.Lock()

    def _next_request_id(self):
        """Generate a unique request ID for OrderSendAsync / OrderCloseAsync."""
        with MT5DirectAccount._request_id_lock:
            MT5DirectAccount._request_id_counter += 1
            return MT5DirectAccount._request_id_counter

    def _discover_async_methods(self):
        """One-time .NET introspection of async trade methods.
        Logs all available OrderSendAsync / OrderCloseAsync overloads
        so we can diagnose signature mismatches from the logs."""
        if getattr(self, '_async_methods_logged', False):
            return
        self._async_methods_logged = True
        try:
            with _clr_lock:
                client_type = self._client.GetType()
                methods = client_type.GetMethods()
                for m in methods:
                    name = str(m.Name)
                    if 'ordersend' in name.lower() or 'orderclose' in name.lower() or 'getid' in name.lower():
                        params = m.GetParameters()
                        param_str = ", ".join(f"{p.ParameterType.Name} {p.Name}" for p in params)
                        logger.info("[%s] MT5-API method: %s(%s) -> %s",
                                    self.account_id, name, param_str, m.ReturnType.Name)
        except Exception as e:
            logger.warning("[%s] MT5 introspection failed: %s", self.account_id, e)

    def send_market_order(self, symbol, side, lots, session_id="", comment=""):
        """Send a market order. Returns (success, ticket, price).

        Strategy:
          1. Fire-and-forget OrderSendAsync (dispatches immediately)
          2. Simultaneously: threaded OrderSend (sync, captures exact error)
          3. Poll _get_open_orders() for up to 60s to detect the fill
        """
        if not self._connected or not self._client:
            return False, 0, 0

        try:
            from mtapi.mt5 import OrderType, PlacedType, Expiration, FillPolicy, TradeType
            import System
            import threading

            # ── Pre-trade diagnostics ──
            try:
                diag = {}
                for attr in ('IsTradeAllowed', 'IsTradeDisableOnServer', 'IsTradeSession',
                             'ExecutionTimeout', 'MarginLevel', 'AccountEquity',
                             'AccountFreeMargin', 'AccountMargin', 'AccountProfit'):
                    try:
                        v = getattr(self._client, attr, '__N/A__')
                        if v != '__N/A__':
                            diag[attr] = str(v)
                    except Exception:
                        pass
                logger.info("[%s] MT5 PRE-TRADE diagnostics: %s", self.account_id, diag)
            except Exception as diag_err:
                logger.warning("[%s] MT5 diagnostics error: %s", self.account_id, diag_err)

            # ── Increase ExecutionTimeout ──
            # Default is 30000ms which causes "Trade timeout" on opens.
            # The server responds to closes within ~7s but opens take longer.
            try:
                old_timeout = getattr(self._client, 'ExecutionTimeout', 0)
                self._client.ExecutionTimeout = 120000  # 120s
                logger.info("[%s] MT5 ExecutionTimeout: %s -> 120000ms",
                            self.account_id, old_timeout)
            except Exception as to_err:
                logger.warning("[%s] Could not set ExecutionTimeout: %s",
                               self.account_id, to_err)

            # ── Get price (real-time first, fallback to cache) ──
            price = 0.0
            # Method 1: CLR GetQuote — real-time broker query (CLR-safe: command loop thread)
            try:
                quote = self._client.GetQuote(symbol)
                if quote:
                    price = float(quote.Ask) if side.lower() == "buy" else float(quote.Bid)
            except Exception:
                pass

            # Method 2: _symbol_cache — polled from SymbolsInfo (fallback)
            if price <= 0:
                sym_info = self.get_symbol_info(symbol)
                if sym_info:
                    price = sym_info["ask"] if side.lower() == "buy" else sym_info["bid"]

            # Method 3: ea_account_info — subscribed symbol data (last resort)
            if price <= 0:
                ea_info = self.dd["ea_account_info"].get(self.account_id, {})
                price = ea_info.get("ask", 0.0) if side.lower() == "buy" else ea_info.get("bid", 0.0)
                price = price or 0.0

            if price <= 0:
                logger.error("[%s] Cannot get price for %s", self.account_id, symbol)
                return False, 0, 0

            order_type = OrderType.Buy if side.lower() == "buy" else OrderType.Sell
            magic = int(self.config.get("magic_number", 777888))
            slippage = int(self.config.get("slippage", 3))
            fill_val = int(self.config.get("fill_policy", 3))

            logger.info("[%s] MT5 Sending %s %s %.2f lots @ %.5f comment=%s",
                        self.account_id, side, symbol, lots, price, comment)

            # ── Snapshot existing tickets so we can detect new fills ──
            existing_tickets = set()
            try:
                orders = self._get_open_orders()
                existing_tickets = {o['Ticket'] for o in orders if o.get('Ticket')}
            except Exception:
                pass

            # ── Event callbacks (diagnostic only — do NOT break poll) ──
            def _on_progress(*args):
                try:
                    logger.info("[%s] OnOrderProgress (open): %s", self.account_id, args)
                except Exception:
                    pass

            def _on_order_update(*args):
                try:
                    logger.info("[%s] OnOrderUpdate (open): %s", self.account_id, args)
                except Exception:
                    pass

            try:
                self._client.OnOrderProgress += _on_progress
            except Exception:
                pass
            try:
                self._client.OnOrderUpdate += _on_order_update
            except Exception:
                pass

            # ── Introspect once to log available signatures ──
            self._discover_async_methods()

            # ── Build order parameters ──
            fp = FillPolicy(fill_val)
            # DLL default is TradeType.Transfer — NOT MarketExecution!
            # Using MarketExecution(3) caused silent broker rejection.
            try:
                tt = TradeType.Transfer
                logger.info("[%s] Using TradeType.Transfer (DLL default)", self.account_id)
            except Exception:
                trade_val = int(self.config.get("trade_type", 0))
                tt = TradeType(trade_val)
                logger.info("[%s] TradeType.Transfer not found, using TradeType(%d)",
                            self.account_id, trade_val)
            try:
                exp = Expiration(System.Int32(0))
            except Exception:
                exp = Expiration()

            # One-time enum introspection
            if not getattr(self, '_enums_logged', False):
                self._enums_logged = True
                try:
                    fp_members = {str(k): int(v) for k, v in
                                  {n: FillPolicy.__dict__.get(n)
                                   for n in dir(FillPolicy)
                                   if not n.startswith('_')}.items()
                                  if isinstance(v, int)}
                except Exception:
                    fp_members = {}
                try:
                    # Try to get all FillPolicy values
                    fp_members2 = {}
                    for i in range(10):
                        try:
                            fp_members2[str(FillPolicy(i))] = i
                        except Exception:
                            pass
                    if fp_members2:
                        fp_members = fp_members2
                except Exception:
                    pass
                try:
                    tt_members = {}
                    for i in range(10):
                        try:
                            tt_members[str(TradeType(i))] = i
                        except Exception:
                            pass
                except Exception:
                    tt_members = {}
                logger.info("[%s] MT5 FillPolicy enum: %s", self.account_id, fp_members)
                logger.info("[%s] MT5 TradeType enum: %s", self.account_id, tt_members)

                # Try to get symbol execution info from GetMarketWatch
                try:
                    mw = self._client.GetMarketWatch()
                    if mw:
                        for sym in mw:
                            if str(getattr(sym, 'Name', '')).upper() == symbol.upper():
                                sym_attrs = {}
                                for a in dir(sym):
                                    if not a.startswith('_'):
                                        try:
                                            sym_attrs[a] = str(getattr(sym, a))
                                        except Exception:
                                            pass
                                logger.info("[%s] MT5 Symbol %s info: %s",
                                            self.account_id, symbol, sym_attrs)
                                break
                except Exception as mw_err:
                    logger.warning("[%s] GetMarketWatch failed: %s",
                                   self.account_id, mw_err)

            logger.info("[%s] MT5 order params: type=%s fill=%s(%d) trade=%s "
                        "dev=%d magic=%d",
                        self.account_id, order_type, fp, fill_val, tt,
                        slippage, magic)

            # ── Threaded sync OrderSend (with 120s ExecutionTimeout) ──
            sync_result = [None]  # [Order or None]
            sync_error = [None]   # [str or None]
            sync_done = threading.Event()
            # Cancellation flag: set True when the poll loop gives up (timeout or
            # early fill detected via GetOpenedOrders). The bg thread checks this
            # before storing sync_result so a late-arriving OrderSend response
            # cannot race with a retry and produce a ghost position.
            _bg_cancelled = [False]

            def _bg_sync_open():
                try:
                    logger.info("[%s] OrderSend (sync thread) starting...",
                                self.account_id)
                    result = self._client.OrderSend(
                        symbol, float(lots), float(price), order_type,
                        0.0, 0.0, System.UInt64(slippage), comment or "",
                        System.Int64(magic), fp, tt,
                        0.0, exp, System.Int64(0), PlacedType.Manually
                    )
                    if result:
                        ticket_val = 0
                        result_attrs = {}
                        try:
                            for a in dir(result):
                                if not a.startswith('_'):
                                    try:
                                        result_attrs[a] = str(getattr(result, a))
                                    except Exception:
                                        pass
                        except Exception:
                            pass
                        try:
                            ticket_val = int(getattr(result, 'Ticket',
                                                     getattr(result, 'Id', 0)))
                        except Exception:
                            pass
                        logger.info("[%s] OrderSend (sync) returned: ticket=%s attrs=%s",
                                    self.account_id, ticket_val, result_attrs)
                        if ticket_val > 0:
                            if _bg_cancelled[0]:
                                # Poll loop already timed out and reported error/filled via
                                # GetOpenedOrders — suppress this late callback to prevent
                                # a ghost position being opened for the SAME cycle step.
                                logger.warning(
                                    "[%s] OrderSend (sync) late response SUPPRESSED "
                                    "(poll loop already resolved): ticket=%s",
                                    self.account_id, ticket_val)
                            else:
                                sync_result[0] = result
                    else:
                        logger.warning("[%s] OrderSend (sync) returned None/empty",
                                       self.account_id)
                except Exception as sync_err:
                    err_str = str(sync_err)
                    sync_error[0] = err_str
                    logger.error("[%s] OrderSend (sync) FAILED: %s",
                                 self.account_id, err_str)
                    # Dump full .NET exception chain
                    try:
                        if hasattr(sync_err, 'InnerException') and sync_err.InnerException:
                            logger.error("[%s] OrderSend InnerException: %s",
                                         self.account_id, sync_err.InnerException)
                        if hasattr(sync_err, 'clsException'):
                            logger.error("[%s] OrderSend .NET Exception: %s",
                                         self.account_id, sync_err.clsException)
                    except Exception:
                        pass
                finally:
                    sync_done.set()

            threading.Thread(target=_bg_sync_open, daemon=True,
                             name=f"MT5-SyncOpen-{self.account_id}").start()

            # ── Poll for new position (event-driven, up to 60s) ──
            _confirm_start = time.time()
            _confirm_timeout = 60  # total seconds
            _poll_count = 0
            while (time.time() - _confirm_start) < _confirm_timeout:
                # Wait for OnOrderUpdate event instead of blind sleep
                self._order_update_pending.clear()
                self._order_update_pending.wait(timeout=0.5)
                _poll_count += 1

                # Check if sync thread got a result
                if sync_done.is_set() and sync_result[0]:
                    try:
                        ticket_val = int(getattr(sync_result[0], 'Ticket',
                                                 getattr(sync_result[0], 'Id', 0)))
                        if ticket_val > 0:
                            fill_price = float(getattr(sync_result[0], 'OpenPrice',
                                                       getattr(sync_result[0], 'PriceOpen', price)))
                            logger.info("[%s] MT5 FILLED (sync): ticket=%d %s %s "
                                        "%.2f @ %.5f after %.1fs",
                                        self.account_id, ticket_val, side, symbol,
                                        lots, fill_price, time.time() - _confirm_start)
                            _bg_cancelled[0] = True  # prevent bg thread double-report
                            self._unsubscribe_open_events(_on_progress, _on_order_update)
                            self._report_result(session_id, "filled", ticket_val,
                                                fill_price=fill_price, quote_price=price, lots=lots)
                            return True, ticket_val, fill_price
                    except Exception:
                        pass

                # Check if sync thread failed with a meaningful error
                if sync_done.is_set() and sync_error[0] and (time.time() - _confirm_start) > 5:
                    pass

                # Poll GetOpenedOrders for new tickets
                try:
                    orders = self._get_open_orders()
                    current_tickets = {o['Ticket'] for o in orders if o.get('Ticket')}
                    new_tickets = current_tickets - existing_tickets
                    if new_tickets:
                        new_ticket = list(new_tickets)[0]
                        new_order = next(
                            (o for o in orders if o['Ticket'] == new_ticket), None)
                        fill_price = (new_order.get('OpenPrice', price)
                                      if new_order else price)
                        logger.info("[%s] MT5 FILLED (event-driven): ticket=%d %s %s "
                                    "%.2f @ %.5f after %d polls (%.1fs)",
                                    self.account_id, new_ticket, side, symbol,
                                    lots, fill_price, _poll_count,
                                    time.time() - _confirm_start)
                        _bg_cancelled[0] = True  # prevent bg thread double-report
                        self._unsubscribe_open_events(_on_progress, _on_order_update)
                        self._report_result(session_id, "filled", new_ticket,
                                            fill_price=fill_price, quote_price=price, lots=lots)
                        return True, new_ticket, fill_price
                except Exception:
                    pass

            # ── Unsubscribe callbacks ──
            self._unsubscribe_open_events(_on_progress, _on_order_update)

            # ── Final check ──
            try:
                orders = self._get_open_orders()
                current_tickets = {o['Ticket'] for o in orders if o.get('Ticket')}
                new_tickets = current_tickets - existing_tickets
                if new_tickets:
                    new_ticket = list(new_tickets)[0]
                    new_order = next(
                        (o for o in orders if o['Ticket'] == new_ticket), None)
                    fill_price = (new_order.get('OpenPrice', price)
                                  if new_order else price)
                    logger.info("[%s] MT5 FILLED (final check): ticket=%d",
                                self.account_id, new_ticket)
                    _bg_cancelled[0] = True  # prevent bg thread double-report
                    self._report_result(session_id, "filled", new_ticket,
                                        fill_price=fill_price, quote_price=price, lots=lots)
                    return True, new_ticket, fill_price
            except Exception:
                pass

            # Log the sync error if we have one
            if sync_error[0]:
                logger.error("[%s] MT5 Open FAILED — sync error was: %s",
                             self.account_id, sync_error[0])

            logger.error("[%s] MT5 Open: no new position after 60s", self.account_id)
            # Set cancelled BEFORE reporting error so the bg thread (which may still
            # be running its blocking OrderSend) cannot race and call _report_result
            # a second time after the retry is already dispatched.
            _bg_cancelled[0] = True
            self._report_result(session_id, "error", 0,
                                detail="OrderSend timed out — no new position")
            return False, 0, 0

        except Exception as e:
            logger.error("[%s] MT5 send_market_order error: %s", self.account_id, e)
            self._report_result(session_id, "error", 0, detail=str(e))
            return False, 0, 0

    def _unsubscribe_open_events(self, on_progress, on_order_update):
        """Helper to unsubscribe event callbacks."""
        try:
            self._client.OnOrderProgress -= on_progress
        except Exception:
            pass
        try:
            self._client.OnOrderUpdate -= on_order_update
        except Exception:
            pass

    def close_position(self, ticket, symbol, side, lots, session_id="", comment=""):
        """Close a specific position by ticket.

        Uses OrderCloseAsync (non-blocking) as the primary path to bypass
        MarketCloseWaiter timeouts. Falls back to threaded sync OrderSend
        (with closeByTicket) if async is unavailable.
        Confirms the close by polling _get_open_orders().
        """
        if not self._connected or not self._client:
            return False

        try:
            import System
            import threading
            import time as _time
            from mtapi.mt5 import OrderType, PlacedType, FillPolicy, TradeType, Expiration

            ticket = int(ticket)
            slippage = int(self.config.get("slippage", 3))
            magic = int(self.config.get("magic_number", 0))
            fill_val = int(self.config.get("fill_policy", 3))
            trade_val = int(self.config.get("trade_type", 3))

            # Close direction = OPPOSITE of position direction
            if side.lower() == "buy":
                close_type = OrderType.Sell
            else:
                close_type = OrderType.Buy

            # Position type (the type we're closing, NOT the close direction)
            pos_type = OrderType.Buy if side.lower() == "buy" else OrderType.Sell

            # Get price for close — MUST use the actual instrument's quote,
            # not ea_account_info which only tracks the subscribed symbol.
            close_price = 0.0
            try:
                sym_info = self.get_symbol_info(symbol)
                if sym_info:
                    close_price = (sym_info["bid"] if side.lower() == "buy"
                                   else sym_info["ask"])
            except Exception:
                pass
            if close_price <= 0:
                # Fallback: ea_info ONLY if the position symbol matches subscribed symbol
                ea_info = self.dd["ea_account_info"].get(self.account_id, {})
                subscribed = ea_info.get("symbol", "").upper()
                if subscribed and subscribed == symbol.upper():
                    if side.lower() == "buy":
                        close_price = ea_info.get("bid", 0.0) or 0.0
                    else:
                        close_price = ea_info.get("ask", 0.0) or 0.0

            fp = FillPolicy(fill_val)

            logger.info("[%s] MT5 Closing: ticket=%d %s %s %.2f lots @ %.5f "
                        "(close_type=%s, fill=%s)",
                        self.account_id, ticket, symbol, side, lots,
                        close_price, close_type, fp)

            # ── OnOrderProgress callback (diagnostic only) ──
            def _on_progress(*args):
                """Callback fired by mtapi when order execution progresses."""
                try:
                    logger.info("[%s] OnOrderProgress (close): %s",
                                self.account_id, args)
                except Exception:
                    pass

            try:
                self._client.OnOrderProgress += _on_progress
            except Exception as sub_err:
                logger.warning("[%s] Could not subscribe to OnOrderProgress: %s",
                               self.account_id, sub_err)

            # ── Introspect once ──
            self._discover_async_methods()

            # ── Close via OrderCloseAsync (fire-and-forget) ──
            # Switched from OrderCloseAsyncTask (which blocks on MarketCloseWaiter)
            # to OrderCloseAsync for robustness. Confirmation via position poll.
            # Signature (from .NET reflection):
            #   OrderCloseAsync(Int32 requestId, Int64 ticket, String symbol,
            #                   Double price, Double lots, OrderType type,
            #                   UInt64 deviation, FillPolicy fillPolicy,
            #                   Int64 expertId, String comment,
            #                   Int64 closeByTicket, PlacedType placedType) -> Void
            req_id = self._next_request_id()
            logger.info("[%s] OrderCloseAsync: reqId=%d ticket=%d symbol=%s "
                        "price=%.5f lots=%.2f type=%s dev=%d fill=%s",
                        self.account_id, req_id, ticket, symbol,
                        close_price, lots, pos_type, slippage, fp)

            try:
                self._client.OrderCloseAsync(
                    System.Int32(req_id),
                    System.Int64(ticket),
                    symbol,
                    float(close_price),
                    float(lots),
                    pos_type,
                    System.UInt64(slippage),
                    fp,
                    System.Int64(magic),
                    comment or "",
                    System.Int64(0),
                    PlacedType.Manually,
                )
                logger.info("[%s] OrderCloseAsync dispatched OK (reqId=%d)",
                            self.account_id, req_id)
            except Exception as async_err:
                logger.error("[%s] OrderCloseAsync failed: %s", self.account_id, async_err)
                # Fallback: threaded sync OrderClose
                def _bg_sync_close():
                    try:
                        result = self._client.OrderClose(
                            System.Int64(ticket),
                            symbol,
                            float(close_price),
                            float(lots),
                            pos_type,
                            System.UInt64(slippage),
                            fp,
                            System.Int64(magic),
                            comment or "",
                            System.Int64(0),
                            PlacedType.Manually,
                        )
                        logger.info("[%s] OrderClose (sync fallback) result: %s",
                                    self.account_id, result)
                    except Exception as sync_err:
                        logger.error("[%s] OrderClose (sync fallback) error: %s",
                                     self.account_id, sync_err)
                threading.Thread(target=_bg_sync_close, daemon=True,
                                 name=f"MT5-SyncClose-{self.account_id}").start()

            # ── Poll for position disappearance (event-driven, up to 30s) ──
            # 30s gives slow brokers enough time to confirm without timing out and
            # triggering the external exec_retry_close path, which can race with a
            # delayed close confirmation and produce a duplicate open order.
            _confirm_start = time.time()
            _confirm_timeout = 30  # total seconds (was 15)
            _poll_count = 0
            while (time.time() - _confirm_start) < _confirm_timeout:
                # Wait for OnOrderUpdate event instead of blind sleep
                # Clear first so we catch the NEXT event, not a stale one
                self._order_update_pending.clear()
                self._order_update_pending.wait(timeout=0.5)
                _poll_count += 1

                # Poll GetOpenedOrders to check if position gone
                try:
                    orders = self._get_open_orders()
                    still_open = any(
                        o.get('Ticket') and int(o['Ticket']) == ticket
                        for o in orders
                    )
                    if not still_open:
                        logger.info("[%s] MT5 CLOSED (event-driven): "
                                    "ticket=%d after %d polls (%.1fs)",
                                    self.account_id, ticket, _poll_count,
                                    time.time() - _confirm_start)
                        self._report_result(
                            session_id,
                            "rollback_closed" if session_id else "closed",
                            ticket, fill_price=close_price, quote_price=close_price, lots=lots)
                        try:
                            self._client.OnOrderProgress -= _on_progress
                        except Exception:
                            pass
                        return True
                except Exception:
                    pass

            # ── Unsubscribe callback ──
            try:
                self._client.OnOrderProgress -= _on_progress
            except Exception:
                pass

            # ── Final check ──
            try:
                orders = self._get_open_orders()
                still_open = any(
                    o.get('Ticket') and int(o['Ticket']) == ticket
                    for o in orders)
                if not still_open:
                    logger.info("[%s] MT5 CLOSED (final check): ticket=%d",
                                self.account_id, ticket)
                    self._report_result(
                        session_id,
                        "rollback_closed" if session_id else "closed",
                        ticket, fill_price=close_price, quote_price=close_price, lots=lots)
                    return True
            except Exception:
                pass

            logger.error("[%s] MT5 Close: ticket=%d still open after 45s",
                         self.account_id, ticket)
            self._report_result(session_id, "error", ticket,
                                detail="Close sent but position still open after 45s")
            return False

        except Exception as e:
            err_str = str(e)
            logger.error("[%s] MT5 Close error: %s", self.account_id, err_str)
            if "already been closed" in err_str.lower():
                logger.info("[%s] Position %d already closed",
                            self.account_id, ticket)
                self._report_result(session_id, "closed", ticket, fill_price=0)
                return True
            self._report_result(session_id, "error", ticket, detail=err_str)
            return False

    def modify_position_tp(self, ticket, symbol, side, lots, tp, sl=None, price=None):
        """Modify the TakeProfit (and optionally StopLoss) of an open position.
        Used by CLOSE-LIMIT mode to set a passive TP instead of a market close."""
        if not self._connected or not self._client:
            logger.error("[%s] MT5 modify_position_tp blocked: not connected", self.account_id)
            return False, "Not connected"
        try:
            from mtapi.mt5 import OrderType, Expiration
            import System
            ticket = int(ticket)
            order_type = OrderType.Buy if side.lower() == "buy" else OrderType.Sell
            sl_val = float(sl) if sl is not None else 0.0
            tp_val = float(tp) if tp is not None else 0.0
            
            # Get current price for the modify call if a new price wasn't specified
            if price is not None:
                target_price = float(price)
            else:
                quote = self._client.GetQuote(symbol)
                target_price = float(quote.Bid if order_type == OrderType.Buy else quote.Ask) if quote else 0.0
                
            self._client.OrderModify(
                System.Int64(ticket), symbol, float(lots), target_price, order_type,
                sl_val, tp_val, System.Int64(0), 0.0, Expiration(), ""
            )
            logger.info("[%s] MT5 position modified: ticket=%d price=%.5f tp=%.5f", self.account_id, ticket, target_price, tp_val)
            return True, ticket
        except Exception as e:
            logger.error("[%s] MT5 modify_position_tp error: %s", self.account_id, e)
            return False, str(e)

    def modify_limit_price(self, ticket, symbol, side, lots, price):
        """Modify the entry price of a pending limit order."""
        return self.modify_position_tp(ticket, symbol, side, lots, tp=None, sl=None, price=price)

    def delete_pending_order(self, ticket):
        """Delete/cancel a pending limit order on MT5."""
        if not self._connected or not self._client:
            return False, "Not connected"
        try:
            import System
            ticket_val = System.Int64(int(ticket))
            if hasattr(self._client, "OrderDelete"):
                with _clr_lock:
                    self._client.OrderDelete(ticket_val)
                logger.info("[%s] MT5 pending order deleted: ticket=%s", self.account_id, ticket)
                return True, "Deleted"
        except Exception as e:
            logger.error("[%s] MT5 delete_pending_order error: %s", self.account_id, e)
            return False, str(e)
        return False, "OrderDelete not available"

    def send_limit_order(self, symbol, side, lots, price, limit_type, session_id="", comment=""):
        """Send a pending limit order (BuyLimit/SellLimit).
        Used by OPEN-LIMIT mode."""
        if not self._connected or not self._client:
            logger.error("[%s] MT5 send_limit_order blocked: not connected", self.account_id)
            return False, 0, 0
        try:
            from mtapi.mt5 import OrderType, FillPolicy
            import System
            if limit_type.lower() in ("buylimit", "buy_limit"):
                order_type = OrderType.BuyLimit
            else:
                order_type = OrderType.SellLimit
            magic = int(self.config.get("magic_number", 777888))
            logger.info("[%s] MT5 Sending %s %s %.2f lots @ %.5f (limit)", self.account_id, limit_type, symbol, lots, price)
            policies = [FillPolicy.ImmediateOrCancel, FillPolicy.FillOrKill, FillPolicy.FlashFill, FillPolicy.Any]

            # Snapshot all current open/pending tickets BEFORE this limit is placed.
            # The watcher uses this to identify which tickets are genuinely new, even if
            # the limit order fills instantly before the first watcher poll.
            try:
                with _clr_lock:
                    _snap = self._get_open_orders()
                _pre_batch_tickets = set(int(o['Ticket']) for o in _snap if o.get('Ticket'))
            except Exception:
                _pre_batch_tickets = set()

            order = None
            last_ex = None
            for fp in policies:
                try:
                    order = self._client.OrderSend(
                        symbol, float(lots), float(price), order_type,
                        0.0, 0.0, System.Int64(1000), comment, System.Int64(magic), fp
                    )
                    break
                except Exception as ex:
                    last_ex = ex
                    continue
            if order and order.Ticket > 0:
                ticket = _normalize_ticket(order.Ticket)
                logger.info("[%s] MT5 LIMIT PLACED: ticket=%d %s %s %.2f @ %.5f", self.account_id, ticket, limit_type, symbol, lots, price)
                self._report_result(session_id, "limit_placed", ticket, fill_price=float(price), quote_price=float(price))

                # ── Background fill-watcher ──────────────────────────────────────
                # MT5 executes the pending order asynchronously when market hits it.
                # Poll every 2s for the pending order to disappear, then report "filled"
                # with the new position ticket. This is the ONLY reliable detection path
                # for cycle_limit fills — broker strips comments so auto-heal can't match.
                _pending_ticket = ticket
                _watch_symbol = symbol
                _watch_lots = float(lots)
                _watch_side = side.lower()

                def _watch_limit_fill():
                    import time as _time
                    _timeout = 86400  # watch for up to 24h
                    _start = _time.time()
                    _poll_interval = 2.0
                    logger.info("[%s] LIMIT-WATCH: watching ticket=%d for fill (symbol=%s side=%s lots=%.2f) pre_snap=%d tickets",
                                self.account_id, _pending_ticket, _watch_symbol, _watch_side, _watch_lots, len(_pre_batch_tickets))
                    _prev_positions = set()
                    while _time.time() - _start < _timeout:
                        _time.sleep(_poll_interval)
                        if not self._connected or not self._client:
                            logger.warning("[%s] LIMIT-WATCH: disconnected — stopping watcher for ticket=%d",
                                           self.account_id, _pending_ticket)
                            return
                        try:
                            with _clr_lock:
                                orders = self._get_open_orders()
                                pending_orders = self._get_pending_orders()
                            # Check if pending order is still there (in the pending orders list)
                            still_pending = any(
                                o.get('Ticket') and int(o['Ticket']) == _pending_ticket
                                for o in pending_orders
                            )
                            if still_pending:
                                # Still waiting — continue polling
                                _prev_positions = set(
                                    int(o['Ticket']) for o in orders
                                    if o.get('Ticket') and o.get('Type') in (None, 'Buy', 'Sell', 0, 1)
                                )
                                continue

                            # Pending order gone — find the new filled position
                            logger.info("[%s] LIMIT-WATCH: pending ticket=%d gone — searching for filled position",
                                        self.account_id, _pending_ticket)
                            # Get current positions and find new ones matching symbol/lots/side
                            sym_upper = _watch_symbol.upper().replace(".", "")
                            new_ticket = 0
                            new_price = price

                            # Use a lock-guarded claimed-ticket set to atomically prevent
                            # multiple concurrent watchers from claiming the same position
                            # when a batch of limits all fill at the same time.
                            with self._claimed_fill_lock:
                                # 1. Exact match (MT5 Hedging/Netting often reuses ticket)
                                for o in orders:
                                    if not o.get('Ticket'):
                                        continue
                                    t = int(o['Ticket'])
                                    if t == _pending_ticket:
                                        new_ticket = t
                                        new_price = float(o.get('OpenPrice') or o.get('PriceOpen') or price)
                                        self._claimed_fill_tickets.add(t)
                                        break
                                
                                # 2. Fuzzy match fallback
                                if new_ticket == 0:
                                    for o in orders:
                                        if not o.get('Ticket'):
                                            continue
                                        t = int(o['Ticket'])
                                        if t == _pending_ticket:
                                            continue
                                        if t in self._claimed_fill_tickets:
                                            continue  # Already claimed by another watcher
                                        o_sym = str(o.get('Symbol', '') or o.get('symbol', '')).upper().replace(".", "")
                                        if sym_upper not in o_sym and o_sym not in sym_upper:
                                            continue
                                        o_lots = float(o.get('Lots') or o.get('Volume') or 0)
                                        if abs(o_lots - _watch_lots) > _watch_lots * 0.01 + 0.001:
                                            continue
                                        # Atomically claim this ticket
                                        new_ticket = t
                                        new_price = float(o.get('OpenPrice') or o.get('PriceOpen') or price)
                                        self._claimed_fill_tickets.add(t)
                                        break

                                # 3. Safest broad fallback
                                if new_ticket == 0:
                                    # Fallback: newest unclaimed position on this symbol that didn't exist before the batch
                                    for o in orders:
                                        if not o.get('Ticket'):
                                            continue
                                        o_sym = str(o.get('Symbol', '') or o.get('symbol', '')).upper().replace(".", "")
                                        if sym_upper in o_sym or o_sym in sym_upper:
                                            t = int(o['Ticket'])
                                            if t != _pending_ticket and t not in _pre_batch_tickets and t not in self._claimed_fill_tickets:
                                                new_ticket = t
                                                new_price = float(o.get('OpenPrice') or o.get('PriceOpen') or price)
                                                self._claimed_fill_tickets.add(t)
                                                break

                            if new_ticket > 0:
                                logger.info("[%s] LIMIT-WATCH: FILLED! pending=%d -> position=%d @ %.5f",
                                            self.account_id, _pending_ticket, new_ticket, new_price)
                                self._report_result(session_id, "filled", new_ticket,
                                                    fill_price=new_price, quote_price=new_price)
                            else:
                                # Order filled but couldn't find unclaimed position — report with original ticket
                                logger.warning("[%s] LIMIT-WATCH: pending=%d gone but no unclaimed position found — reporting fill with original ticket",
                                               self.account_id, _pending_ticket)
                                self._report_result(session_id, "filled", _pending_ticket,
                                                    fill_price=price, quote_price=price)
                            return  # Done watching
                        except Exception as _e:
                            logger.debug("[%s] LIMIT-WATCH poll error: %s", self.account_id, _e)
                            continue
                    logger.warning("[%s] LIMIT-WATCH: timed out watching ticket=%d", self.account_id, _pending_ticket)

                import threading as _threading
                _t = _threading.Thread(target=_watch_limit_fill, daemon=True,
                                       name=f"LimitWatch-{self.account_id}-{ticket}")
                _t.start()
                # ─────────────────────────────────────────────────────────────────

                return True, ticket, float(price)
            else:
                err = str(last_ex) if last_ex else "OrderSend returned no ticket"
                logger.error("[%s] MT5 limit OrderSend failed: %s", self.account_id, err)
                self._report_result(session_id, "error", 0, detail=err)
                return False, 0, 0
        except Exception as e:
            logger.error("[%s] MT5 send_limit_order error: %s", self.account_id, e)
            self._report_result(session_id, "error", 0, detail=str(e))
            return False, 0, 0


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
            logger.error("[%s] MT5 Report result error: %s", self.account_id, e)

    def get_symbol_info(self, symbol):
        """Get bid/ask/spread for a symbol.
        Reads from _symbol_cache (polled from SymbolsInfo during _push_account_info).
        CLR-safe: pure Python dict read."""
        sym_upper = symbol.upper()
        cached = self._symbol_cache.get(sym_upper)
        if cached:
            return dict(cached)
        return None

    def get_quote_direct(self, symbol):
        """Get a live bid/ask for *any* symbol via CLR GetQuote.
        Slower than get_symbol_info (hits the .NET API) but works even
        if the symbol is not in SymbolsInfo / Market Watch.
        Returns {bid, ask, spread} or None."""
        if not self._connected or not self._client:
            return None
        if not _mt5_init_gate.is_set():
            return None
        try:
            with _clr_lock:
                quote = self._client.GetQuote(symbol)
                if quote:
                    bid = float(quote.Bid)
                    ask = float(quote.Ask)
                    if bid > 0 and ask > 0:
                        pip_mult = 1000 if "JPY" in symbol.upper() else 100000
                        spd = round((ask - bid) * pip_mult, 1)
                        return {"bid": bid, "ask": ask, "spread": spd}
        except Exception:
            pass
        return None

    def get_swap_rates(self, symbols):
        """Get swap long/short rates for a list of symbols.
        Returns dict: {symbol: {swap_long, swap_short}} or empty dict."""
        result = {}
        if not self._client or not self._connected:
            return result
        # Try _symbol_cache first
        cache = getattr(self, '_symbol_cache', {})
        if cache:
            symbols_lookup = {s.upper(): s for s in symbols}
            for sym_upper, original_name in symbols_lookup.items():
                cached = cache.get(sym_upper)
                if cached:
                    result[original_name] = {
                        "swap_long": cached.get("swap_long", 0),
                        "swap_short": cached.get("swap_short", 0),
                    }
            if result:
                return result
        # Fallback: query CLR directly per symbol
        try:
            for sym in symbols:
                try:
                    quote = self._client.GetQuote(sym)
                    if not quote:
                        continue
                    if not getattr(self, '_swap_props_logged', False):
                        props = [a for a in dir(quote) if not a.startswith('_')]
                        logger.info("[%s] MT5 GetQuote(%s) properties: %s", self.account_id, sym, props)
                        self._swap_props_logged = True
                    sl = getattr(quote, 'SwapLong', None) or getattr(quote, 'SwapBuy', None)
                    ss = getattr(quote, 'SwapShort', None) or getattr(quote, 'SwapSell', None)
                    if sl is not None or ss is not None:
                        result[sym] = {
                            "swap_long": float(sl) if sl is not None else 0,
                            "swap_short": float(ss) if ss is not None else 0,
                        }
                    else:
                        result[sym] = {"swap_long": 0, "swap_short": 0}
                except Exception as e:
                    logger.debug("[%s] MT5 GetQuote(%s) swap failed: %s", self.account_id, sym, e)
        except Exception as e:
            logger.error("[%s] MT5 get_swap_rates CLR error: %s", self.account_id, e)
        return result

    def subscribe_symbol(self, symbol):
        """Subscribe to a symbol for quote updates."""
        info = self.dd["ea_account_info"].get(self.account_id, {})
        info["symbol"] = symbol
        self.dd["ea_account_info"][self.account_id] = info
        if self._client and self._connected:
            try:
                target = symbol
                syms_obj = getattr(self._client, 'Symbols', None)
                infos = getattr(syms_obj, 'Infos', None) if syms_obj else None
                if infos and hasattr(infos, 'Keys'):
                    for k in infos.Keys:
                        k_str = str(k)
                        if k_str.upper() == symbol.upper() or k_str.upper().startswith(symbol.upper()) or symbol.upper().startswith(k_str.upper()):
                            target = k_str
                            break
                self._client.Subscribe(target)
            except Exception:
                pass
        # Update QuoteBuffer target symbol so C# filters correctly
        global _quote_buffer
        if _quote_buffer is not None:
            try:
                _quote_buffer.SetTargetSymbol(self.account_id, symbol)
            except Exception:
                pass
        sym_info = self.get_symbol_info(symbol)
        if sym_info:
            # Only update non-None values to avoid clearing existing data
            for k, v in sym_info.items():
                if v is not None:
                    info[k] = v


# ─── MT Direct Manager ─────────────────────────────────────────────────────
class MTDirectManager:
    """
    Manages all MT4/MT5 Direct connections.
    Follows the same pattern as FixAccountManager.
    """

    CONFIG_FILE = "mt_direct_accounts.json"

    def __init__(self, dashboard_data, config_dir="."):
        self.dd = dashboard_data
        self.config_path = os.path.join(config_dir, self.CONFIG_FILE)
        self.accounts = {}  # account_id -> MT4DirectAccount | MT5DirectAccount
        self._running = False
        self._command_thread = None
        self._lock = threading.Lock()

    def load_config(self, force_connect_all=False):
        """Load Direct accounts from config file."""
        if not os.path.exists(self.config_path):
            logger.info("No MT Direct config file found at %s", self.config_path)
            return
        try:
            with open(self.config_path, "r") as f:
                configs = json.load(f)
            for acct_id, config in configs.items():
                self.add_account(acct_id, config, save=False, auto_connect=False)
            # Persist any inferred types (e.g. mt5 from account_id) back to config.
            # IMPORTANT: save_config() is called AFTER the full loop so a partial
            # failure mid-loop cannot write a truncated account list to disk.
            if self.accounts:
                self.save_config()
            logger.info("Loaded %d MT Direct account(s) from config", len(configs))
            # Dual-batch connect: MT4 and MT5 connect concurrently in separate threads,
            # while maintaining strict serialization within each platform.
            # Fast MT5 brokers connect first; heavy-catalog brokers connect last.
            def _batch_connect():
                global _is_batch_connecting
                _is_batch_connecting = True
                _batch_connect_done.clear()  # Block all alert/query loops until batch finishes
                try:
                    to_connect = [aid for aid, cfg in configs.items()
                                  if force_connect_all or cfg.get("auto_connect_start", True)]

                    mt4_to_connect = []
                    mt5_to_connect = []
                    for aid in to_connect:
                        acct = self.accounts.get(aid)
                        if isinstance(acct, MT5DirectAccount):
                            mt5_to_connect.append(aid)
                        elif isinstance(acct, MT4DirectAccount):
                            mt4_to_connect.append(aid)
                        else:
                            cfg = configs.get(aid, {})
                            mtype = cfg.get("type", "").lower()
                            if not mtype:
                                mtype = "mt5" if "MT5" in aid.upper() else "mt4"
                            if mtype == "mt5":
                                mt5_to_connect.append(aid)
                            else:
                                mt4_to_connect.append(aid)

                    # Smart sorting for MT5: fast/light brokers first, heavy catalog brokers last
                    def _mt5_priority_key(aid):
                        aid_u = aid.upper()
                        # Heavy catalog brokers connect last (rank 100) — need 120s timeout
                        for heavy in ("MEX", "RKX", "FP", "DUKA", "ICMARKET"):
                            if heavy in aid_u:
                                return 100
                        # Light / fast catalog brokers connect first (rank 10)
                        for light in ("ORB", "FXV", "CXM", "BB", "DERIV", "IFX"):
                            if light in aid_u:
                                return 10
                        return 50  # standard/other

                    mt5_to_connect.sort(key=_mt5_priority_key)

                    logger.info("Batch connecting %d account(s) in parallel (%d MT4, %d MT5)...",
                                len(to_connect), len(mt4_to_connect), len(mt5_to_connect))
                    if mt5_to_connect:
                        logger.info("MT5 connect queue: %s", mt5_to_connect)

                    failed_mt4 = []
                    failed_mt5 = []

                    def _run_mt4():
                        for i, aid in enumerate(mt4_to_connect):
                            try:
                                logger.info("[%s] MT4 batch connect %d/%d...", aid, i + 1, len(mt4_to_connect))
                                ok, err = self.connect_account(aid)
                                if ok:
                                    logger.info("[%s] MT4 batch connect succeeded", aid)
                                else:
                                    logger.warning("[%s] MT4 batch connect failed: %s", aid, err)
                                    failed_mt4.append(aid)
                            except Exception as e:
                                logger.error("[%s] MT4 batch connect error: %s", aid, e)
                                failed_mt4.append(aid)

                    def _run_mt5_for_server(server_key, aids_for_server):
                        """Connect all accounts on the same broker server, serially.
                        Multiple calls run in parallel for DIFFERENT servers.

                        Orbex (and possibly other brokers) throttle the AccountInfo response
                        for the 2nd/3rd login from the same IP while the first session's
                        initial data load is still in progress server-side. The TCP handshake
                        and login succeed instantly, but the AccountInfo packet doesn't arrive
                        for 60+ seconds. Waiting after the 1st account successfully connects
                        gives the broker server time to finish internal housekeeping so the
                        next session's AccountInfo packet is delivered within ConnectTimeout.
                        """
                        for i, aid in enumerate(aids_for_server):
                            try:
                                if i > 0:
                                    # Wait for the broker server to finish its internal
                                    # session setup for the previous account before the
                                    # next login attempts to receive AccountInfo.
                                    # 30s is enough for Orbex — the Round 2 retry
                                    # (which always succeeds) starts ~70s after account 1,
                                    # so 30s puts us well into the safe window.
                                    logger.info(
                                        "[%s] Waiting 30s for broker server %s to finish "
                                        "session setup before next login...",
                                        aid, server_key)
                                    time.sleep(30)
                                logger.info("[%s] MT5 batch connect (server=%s, %d/%d)...",
                                            aid, server_key, i + 1, len(aids_for_server))
                                ok, err = self.connect_account(aid)
                                if ok:
                                    logger.info("[%s] MT5 batch connect succeeded", aid)
                                else:
                                    logger.warning("[%s] MT5 batch connect failed: %s", aid, err)
                                    failed_mt5.append(aid)
                            except Exception as e:
                                logger.error("[%s] MT5 batch connect error: %s", aid, e)
                                failed_mt5.append(aid)


                    # Group MT5 accounts by server — different servers connect in parallel,
                    # same-server accounts stay serial (shared MT5API internal buffers).
                    mt5_by_server: dict = {}
                    for aid in mt5_to_connect:
                        acct = self.accounts.get(aid)
                        srv = ""
                        if acct:
                            srv = str(acct.config.get("server", "")).lower().strip()
                        elif aid in configs:
                            srv = str(configs[aid].get("server", "")).lower().strip()
                        if not srv:
                            srv = "__unknown__"
                        mt5_by_server.setdefault(srv, []).append(aid)

                    logger.info("MT5 batch: %d server group(s): %s",
                                len(mt5_by_server),
                                {k: len(v) for k, v in mt5_by_server.items()})

                    threads = []
                    if mt4_to_connect:
                        t4 = threading.Thread(target=_run_mt4, daemon=True, name="BatchMT4")
                        threads.append(t4)
                        t4.start()
                    for srv_key, srv_aids in mt5_by_server.items():
                        t5 = threading.Thread(
                            target=_run_mt5_for_server,
                            args=(srv_key, srv_aids),
                            daemon=True,
                            name=f"BatchMT5-{srv_key[:20]}")
                        threads.append(t5)
                        t5.start()
                        # NOTE: Do NOT stagger thread starts here. Staggering allows
                        # already-connected accounts' CmdHandler.RunAsync tasks to fill
                        # the .NET ThreadPool, starving later accounts' packet-processing
                        # tasks so GotAccountInfo never gets set within ConnectTimeout.
                        # All server groups must start simultaneously so their CmdHandlers
                        # compete equally for ThreadPool workers from the start.

                    for t in threads:
                        t.join()

                    all_failed = failed_mt4 + failed_mt5
                    MAX_ROUNDS = 3
                    round_num = 1
                    while all_failed and round_num < MAX_ROUNDS:
                        round_num += 1
                        logger.info("Batch connect round %d: retrying %d failed account(s): %s",
                                    round_num, len(all_failed), all_failed)
                        # Wait for .NET GC to collect failed MT5API objects before retry
                        time.sleep(8)
                        retry_mt4 = [a for a in all_failed if a in mt4_to_connect]
                        retry_mt5 = [a for a in all_failed if a in mt5_to_connect]
                        failed_mt4 = []
                        failed_mt5 = []
                        retry_threads = []

                        if retry_mt4:
                            def _run_retry_mt4():
                                for aid in retry_mt4:
                                    try:
                                        ok, err = self.connect_account(aid)
                                        if not ok:
                                            failed_mt4.append(aid)
                                    except Exception:
                                        failed_mt4.append(aid)
                            t4 = threading.Thread(target=_run_retry_mt4, daemon=True, name="BatchMT4-Retry")
                            retry_threads.append(t4)
                            t4.start()

                        retry_mt5_by_srv = {}
                        for aid in retry_mt5:
                            acct = self.accounts.get(aid)
                            srv = str(acct.config.get("server", "")).lower().strip() if acct else "__unknown__"
                            if not srv:
                                srv = "__unknown__"
                            retry_mt5_by_srv.setdefault(srv, []).append(aid)

                        for srv_key, srv_aids in retry_mt5_by_srv.items():
                            t5 = threading.Thread(
                                target=_run_mt5_for_server,
                                args=(srv_key, srv_aids),
                                daemon=True,
                                name=f"BatchMT5-Retry-{srv_key[:20]}")
                            retry_threads.append(t5)
                            t5.start()

                        for t in retry_threads:
                            t.join()
                        all_failed = failed_mt4 + failed_mt5

                    if all_failed:
                        logger.warning("Batch connect: %d account(s) permanently failed after %d rounds — heartbeats will keep retrying: %s",
                                       len(all_failed), MAX_ROUNDS, all_failed)
                    else:
                        logger.info("Batch connect complete — all %d account(s) connected", len(to_connect))

                    # Initial clean position push for all connected accounts before clearing batch flag
                    logger.info("Batch connect: synchronizing initial positions for all connected accounts...")
                    for aid in to_connect:
                        acct = self.accounts.get(aid)
                        if acct and getattr(acct, '_connected', False):
                            try:
                                with _heartbeat_sem:
                                    acct._push_positions()
                            except Exception as pe:
                                logger.warning("[%s] Initial position sync error: %s", aid, pe)
                finally:
                    _is_batch_connecting = False
                    _batch_connect_done.set()  # Unblock all alert/query loops
                    logger.info("Batch connect ended — activating background event subscriptions and heartbeats...")

                # Post-batch activation: start QuoteBuffer and heartbeat loops for all accounts
                for aid in to_connect:
                    acct = self.accounts.get(aid)
                    if not acct:
                        continue
                    try:
                        if getattr(acct, '_connected', False):
                            if hasattr(acct, '_client') and acct._client:
                                if hasattr(acct._client, 'ProcessServerMessagesInThread'):
                                    try:
                                        acct._client.ProcessServerMessagesInThread = True
                                    except Exception:
                                        pass
                            acct._deferred_subscribe()
                        # Always start heartbeat thread so it can monitor or auto-reconnect
                        if getattr(acct, '_quote_thread', None) is None or not acct._quote_thread.is_alive():
                            acct._quote_thread = threading.Thread(
                                target=acct._heartbeat_loop, daemon=True,
                                name=f"{acct.__class__.__name__}-{aid}")
                            acct._quote_thread.start()
                    except Exception as act_e:
                        logger.warning("[%s] Post-batch activation error: %s", aid, act_e)

            threading.Thread(target=_batch_connect, daemon=True,
                             name="BatchConnect").start()
        except Exception as e:
            logger.error("Failed to load MT Direct config: %s", e)

    def save_config(self):
        """Save Direct accounts to config file atomically."""
        if not self.accounts:
            if os.path.exists(self.config_path) and os.path.getsize(self.config_path) > 10:
                logger.warning("MTDirectManager.save_config: self.accounts is empty, refusing to overwrite non-empty %s", self.config_path)
                return
        configs = {}
        for acct_id, account in self.accounts.items():
            configs[acct_id] = account.config
        try:
            import tempfile, shutil
            dir_name = os.path.dirname(self.config_path)
            # Auto-backup: snapshot current file to .bak before overwriting.
            # This ensures a one-step manual recovery is always available without
            # touching production configs.
            bak_path = self.config_path + ".bak"
            if os.path.exists(self.config_path) and os.path.getsize(self.config_path) > 10:
                try:
                    shutil.copy2(self.config_path, bak_path)
                except Exception as bak_e:
                    logger.warning("MTDirectManager.save_config: failed to write backup: %s", bak_e)
            # Create a temp file in the same directory to ensure it's on the same drive (required for atomic rename)
            with tempfile.NamedTemporaryFile('w', dir=dir_name, delete=False, suffix='.tmp') as tf:
                json.dump(configs, tf, indent=2)
                temp_name = tf.name
            try:
                os.replace(temp_name, self.config_path)
            except Exception:
                if os.path.exists(temp_name):
                    os.unlink(temp_name)
                raise
        except Exception as e:
            logger.error("Failed to save MT Direct config: %s", e)

    def add_account(self, account_id, config, save=True, auto_connect=True):
        """Add a new MT Direct account."""
        with self._lock:
            if account_id in self.accounts:
                logger.warning("MT Direct account %s already exists", account_id)
                return False

            mt_type = config.get("type", "").lower()
            if not mt_type:
                # Infer from account_id (e.g. "DEMO-MT5-52769010")
                mt_type = "mt5" if "MT5" in account_id.upper() else "mt4"
                config["type"] = mt_type  # Persist so it's saved to config
            if mt_type == "mt5":
                account = MT5DirectAccount(account_id, config, self.dd)
            else:
                account = MT4DirectAccount(account_id, config, self.dd)

            self.accounts[account_id] = account

        if save:
            self.save_config()

        if auto_connect:
            threading.Thread(target=account.start, daemon=True,
                             name=f"MTDirect-Start-{account_id}").start()
        return True

    def remove_account(self, account_id):
        """Stop and remove a Direct account."""
        with self._lock:
            account = self.accounts.pop(account_id, None)
        if account:
            account.stop()
            # Clean up stale data from dashboard dicts
            self.dd.get("ea_account_info", {}).pop(account_id, None)
            self.dd.get("ea_heartbeats", {}).pop(account_id, None)
            self.save_config()
            return True
        return False

    def connect_account(self, account_id):
        """Connect a specific account. Synchronous — waits for result."""
        account = self.accounts.get(account_id)
        if not account:
            return False, "Account not found"
        ok = account.start()
        if ok:
            return True, None
        return False, account._last_error or "Connection failed (unknown error)"

    def disconnect_account(self, account_id):
        """Disconnect a specific account."""
        account = self.accounts.get(account_id)
        if not account:
            return False
        account.stop()
        return True

    def get_status(self):
        """Get status of all Direct accounts."""
        result = {}
        for acct_id, acct in self.accounts.items():
            info = self.dd["ea_account_info"].get(acct_id, {})
            result[acct_id] = {
                "label": acct.label,
                "group_label": acct.config.get("group_label", acct.label),
                "type": acct.conn_type,
                "connected": acct.connected,
                "balance": info.get("balance") if acct.connected else None,
                "equity": info.get("equity") if acct.connected else None,
                "margin": info.get("margin") if acct.connected else None,
                "leverage": info.get("leverage"),
                "total_pnl": info.get("total_pnl") if acct.connected else None,
                "total_swap": info.get("total_swap") if acct.connected else None,
                "total_lots": info.get("total_lots") if acct.connected else None,
                "positions": info.get("positions") if acct.connected else None,
                "positions_unknown": not acct.connected,
                "server": acct.config.get("server", ""),
                "login": acct.config.get("login", ""),
                "last_error": acct._last_error,
                "auto_connect_start": acct.config.get("auto_connect_start", True),
                "swapfree": acct.config.get("swapfree", False),
                "stop_out_level": acct.config.get("stop_out_level"),
                "alert_email": acct.config.get("alert_email"),
                "alert_telegram": acct.config.get("alert_telegram"),
                # account_currency: manual config override takes priority over API-detected value
                "account_currency": acct.config.get("account_currency") or info.get("account_currency"),
            }
        return result

    def start(self, force_connect_all=False):
        """Load config and start command loop."""
        self.load_config(force_connect_all=force_connect_all)
        self._running = True
        self._command_thread = threading.Thread(
            target=self._command_loop, daemon=True, name="MTDirect-CmdLoop"
        )
        self._command_thread.start()

    def stop(self):
        """Stop all accounts and command loop."""
        self._running = False
        for account in self.accounts.values():
            account.stop()

    def _command_loop(self):
        """
        Periodically check dashboard sessions for commands that should be
        sent via Direct API (instead of waiting for EA polling).
        """
        while self._running:
            try:
                had_cycle = self._process_commands()
            except Exception as e:
                logger.error("MT Direct command loop error: %s", e)
                had_cycle = False
            # Hedge monitor now runs universally in trade_dashboard.py background thread
            if had_cycle:
                continue  # Skip sleep — immediately check for next cycle step
            # Wait for a quote tick instead of blind sleep — wakes instantly
            # when any MT4/MT5 account receives a quote update
            _quote_wakeup.wait(timeout=0.1)
            _quote_wakeup.clear()

    # _monitor_hedge removed — hedge monitor is now universal in trade_dashboard.py
    # See _run_hedge_monitor_all() which handles ALL account types via ea_account_info


    def _process_commands(self):
        """
        Check each active session for Direct accounts that need commands.
        Uses the same _should_issue_command() logic as EA polling/FIX.
        
        Two-phase approach: collect commands under the dashboard lock (fast),
        then execute broker calls OUTSIDE the lock to avoid blocking the GUI.
        """
        should_issue = self.dd.get("should_issue_command")
        if not should_issue:
            return False

        # Phase 1: Collect commands under the dashboard lock (fast — no broker calls)
        pending_commands = []  # list of (direct_acct, session, session_id, account_id, pair, lot_size, comment, result, side_info)

        with self.dd["lock"]:
            # Track sessions that already dispatched a close this cycle to enforce
            # sequential hedge-pair closing: once one side closes, the other must
            # wait for the next loop iteration (by which time session["closed"] will
            # reflect the first close and _should_issue_command will correctly block it).
            _sessions_with_close_dispatched = set()
            # Track sessions that already queued an OPEN in this batch cycle.
            # For "open" action, both accounts can pass _should_issue_command simultaneously
            # because _get_net_open reads the same fill count before either broker call has
            # returned. This causes "2 on side-1, 1 on side-2" races. Once one account's
            # open is queued in this loop pass, block all other accounts in the same session
            # from also queuing an open — they must wait for the next loop iteration by which
            # time the fill count will reflect the first open's result.
            _sessions_with_open_dispatched = set()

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
                        # Skip accounts not managed by this MT Direct loop (e.g. iFOREX, FIX).
                        # They have their own command loops with native spread gates.
                        if check_aid not in self.accounts:
                            continue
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
                                    q = check_obj._client.GetQuote(check_pair)
                                    if q and float(q.Bid) > 0 and float(q.Ask) > 0:
                                        pip_m = 1000 if "JPY" in check_pair else 100000
                                        cur_sp = round((float(q.Ask) - float(q.Bid)) * pip_m, 1)
                                except Exception:
                                    pass
                            if cur_sp is None and check_obj and check_pair:
                                try:
                                    sq = check_obj.get_symbol_info(check_pair)
                                    if sq:
                                        cur_sp = sq.get("spread")
                                except Exception:
                                    pass
                            if cur_sp is None:
                                ea_i = self.dd["ea_account_info"].get(check_aid, {})
                                cur_sp = ea_i.get("spread")

                            if cur_sp is None:
                                _gate_key = ("mtd_gate_noquote", check_aid, session_id)
                                _gate_last = getattr(self, '_gate_log_ts', {})
                                if time.time() - _gate_last.get(_gate_key, 0) > 30:
                                    logger.info("[%s] ATOMIC OPEN SPREAD GATE: no quote for %s — blocking session %s", check_aid, check_pair, session_id[:8])
                                    _gate_last[_gate_key] = time.time()
                                    self._gate_log_ts = _gate_last
                                atomic_spread_ok = False
                                break
                            if cur_sp > check_max_spread:
                                _gate_key = ("mtd_gate_highspread", check_aid, session_id)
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
                    # Only process Direct accounts — require direct key match
                    # (prefixed like "MT4-DIRECT-1218954455").
                    # Do NOT fall back to raw login IDs — old sessions with raw IDs
                    # would overwrite the symbol subscription for new sessions.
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

                    # Mirror ea_account_info from Direct account's internal key
                    # to the session's raw account_id (they may differ, e.g.
                    # "MT4-DIRECT-1218954455" vs "1218954455")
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

                    # ── Close sequencing guard ────────────────────────────────────────
                    # _should_issue_command uses session["closed"] to gate cross-account
                    # sequencing. But session["closed"] is only incremented AFTER the
                    # broker confirms the close (via _report_result). In Phase 1 we
                    # evaluate ALL accounts before any broker call is made, so BOTH sides
                    # can pass the gate simultaneously (both see closed==0, other_closed==0).
                    # Solution: once we queue a close for any account in this session,
                    # skip all remaining accounts in this session for this cycle so that
                    # on the next loop the first close will be in-flight and the gate will
                    # correctly block the second side.
                    if (action == "close" or action.startswith("close_limit")) and result not in ("rollback",):
                        if session_id in _sessions_with_close_dispatched:
                            logger.info("[%s] CLOSE-SEQ: skipping — another account in session already queued a close this cycle", account_id)
                            continue
                    # ─────────────────────────────────────────────────────────────────

                    # Check spread gating — but bypass for rollback (safety rebalancing must execute)
                    # and bypass for cycle reopen (once closed, must reopen immediately)
                    # and bypass for completing matching hedge leg (once first leg is open, must complete hedge immediately)
                    # cycle_limit_close (TP setting) IS subject to spread check; reopen always bypasses
                    is_cycle_reopen = (session.get("action", "").startswith("cycle_") and
                                       session.get("cycle_progress", {}).get("phase") == "open")
                    is_completing_hedge = (is_completing_fn(session, account_id) if is_completing_fn else False)
                    if result not in ("rollback", "cycle_close", "cycle_limit_open") and not is_cycle_reopen and not is_completing_hedge and not action.startswith("close_limit"):
                        current_spread = None
                        session_pair = pair
                        acct_obj = self.accounts.get(account_id)

                        # Method 1: CLR GetQuote — real-time spread (CLR-safe: command loop thread)
                        if acct_obj and session_pair:
                            try:
                                quote = acct_obj._client.GetQuote(session_pair)
                                if quote:
                                    bid = float(quote.Bid)
                                    ask = float(quote.Ask)
                                    if bid > 0 and ask > 0:
                                        pip_mult = 1000 if "JPY" in session_pair else 100000
                                        current_spread = round((ask - bid) * pip_mult, 1)
                            except Exception:
                                pass

                        # Method 2: _symbol_cache (polled, fallback)
                        if current_spread is None and acct_obj and session_pair:
                            try:
                                sym_quote = acct_obj.get_symbol_info(session_pair)
                                if sym_quote:
                                    current_spread = sym_quote.get("spread")
                            except Exception:
                                pass

                        # Method 3: ea_account_info (last resort)
                        if current_spread is None:
                            ea_info = self.dd["ea_account_info"].get(account_id, {})
                            current_spread = ea_info.get("spread")

                        if current_spread is None:
                            # No quotes yet — do not send orders blind
                            _gate_key = ("mtd_gate_single_noquote", account_id, pair)
                            _gate_last = getattr(self, '_gate_log_ts', {})
                            if time.time() - _gate_last.get(_gate_key, 0) > 30:
                                logger.info("[%s] Spread gate: no quotes for %s, skipping", account_id, pair)
                                _gate_last[_gate_key] = time.time()
                                self._gate_log_ts = _gate_last
                            continue
                        if max_spread is not None and current_spread > max_spread:
                            _gate_key = ("mtd_gate_single_highspread", account_id, pair)
                            _gate_last = getattr(self, '_gate_log_ts', {})
                            if time.time() - _gate_last.get(_gate_key, 0) > 30:
                                logger.info("[%s] Spread gate: spread %.1f > max %s for %s", account_id, current_spread, max_spread, pair)
                                _gate_last[_gate_key] = time.time()
                                self._gate_log_ts = _gate_last
                            session.setdefault("spread_rejects", {})[account_id] = \
                                session.get("spread_rejects", {}).get(account_id, 0) + 1
                            continue
                    logger.info("[%s] PASSED all gates for %s — executing order", account_id, pair)
                    # Auto-clear spread_rejects so the ⏳ spread indicator disappears once spread normalises
                    if session.get("spread_rejects", {}).get(account_id, 0) > 0:
                        session.setdefault("spread_rejects", {})[account_id] = 0

                    # Mark in-flight
                    self.dd["in_flight_commands"][(session_id, account_id)] = time.time()

                    # Track that this session dispatched a close this cycle so the
                    # close-sequencing guard above can block the other side of the hedge.
                    if action == "close" or action.startswith("close_limit"):
                        _sessions_with_close_dispatched.add(session_id)

                    # Queue the command for execution outside the lock
                    pending_commands.append((
                        direct_acct, session, session_id, account_id,
                        pair, lot_size, comment, result, action, side_info
                    ))

        # Phase 2: Execute broker commands OUTSIDE the lock (may block on broker)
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
                    # Do NOT set had_cycle=True here: _send_close_command calls _report_result
                    # synchronously, which already transitions phase→open and clears open_dispatched.
                    # If we return had_cycle=True the outer loop re-enters immediately and fires
                    # a SECOND open for the same step before the first one is even dispatched.
                elif result == "cycle_limit_close":
                    logger.info("[%s] ENTERED elif cycle_limit_close block! action=%s", account_id, action)
                    limit_dist = session.get("cycle_limit_distance") or 10
                    limit_batch = int(session.get("cycle_limit_batch_size", 1))
                    limit_days = float(session.get("cycle_limit_days") or 0)
                    self._send_close_command(direct_acct, session, account_id, pair, lot_size, comment,
                                             is_limit=True, limit_dist=limit_dist, limit_batch=limit_batch, limit_days=limit_days)
                elif action == "close" or action.startswith("close_limit"):
                    limit_dist = session.get("limit_distance") or 100
                    limit_batch = session.get("limit_batch_size") or 1
                    limit_days = session.get("limit_days") or 0
                    target_side_num = 1 if "acc1" in action else (2 if "acc2" in action else 0)
                    my_side_num = side_info.get("side_number", 0)
                    is_limit_side = action.startswith("close_limit") and ((target_side_num == 0) or (target_side_num == my_side_num))
                    self._send_close_command(direct_acct, session, account_id, pair, lot_size, comment,
                                             is_limit=is_limit_side,
                                             limit_dist=limit_dist, limit_batch=limit_batch, limit_days=limit_days)
                elif action == "open" or (action.startswith("cycle_") and result is True) or action == "open_limit" or result == "cycle_limit_open":
                    # Normal open OR cycle reopen phase OR open_limit OR cycle_limit open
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
                    if result == "cycle_limit_open":
                        # Place batch_size limit orders for cycle reopen
                        limit_dist = session.get("cycle_limit_distance") or 10
                        quote = direct_acct.get_quote_direct(pair)
                        base_price = (quote.get("ask", 0) if trade_side == "buy" else quote.get("bid", 0)) if quote else 0
                        pip_mult = 1000.0 if "JPY" in pair.upper() else 100000.0
                        digits = 3 if "JPY" in pair.upper() else 5
                        raw_limit = base_price - (limit_dist / pip_mult) if trade_side == "buy" else base_price + (limit_dist / pip_mult)
                        limit_price = round(raw_limit, digits)
                        limit_type = "BuyLimit" if trade_side == "buy" else "SellLimit"
                        closed_tickets = session.get("cycle_progress", {}).get("closed_tickets", [])
                        batch_size = len(closed_tickets) if closed_tickets else int(session.get("cycle_limit_batch_size", 1))
                        
                        prog = session.get("cycle_progress", {})
                        already_placed = prog.get("limit_placed_this_batch", 0)
                        to_place = batch_size - already_placed
                        
                        if to_place <= 0:
                            logger.info("[%s] cycle_limit_open: target %d already placed in this batch, skipping", account_id, batch_size)
                            had_cycle = True
                            continue
                            
                        any_placed = False
                        placed_now = 0
                        if "MT5" in account_id.upper():
                            threads = []
                            results = [False] * to_place
                            def _place_init_limit(i, lim_pr):
                                logger.info("[%s] cycle_limit_open [%d/%d]: placing %s at %.5f",
                                            account_id, already_placed + i + 1, batch_size, limit_type, lim_pr)
                                order_result = direct_acct.send_limit_order(
                                    pair, trade_side, op_lot_size, lim_pr, limit_type,
                                    session_id=session_id, comment=comment
                                )
                                if isinstance(order_result, tuple) and not order_result[0]:
                                    logger.warning("[%s] cycle_limit_open [%d/%d]: limit order failed",
                                                   account_id, already_placed + i + 1, batch_size)
                                else:
                                    results[i] = True
                            for i in range(to_place):
                                fresh_quote = direct_acct.get_quote_direct(pair) or quote
                                base_price = (fresh_quote.get("ask", 0) if trade_side == "buy" else fresh_quote.get("bid", 0)) if fresh_quote else 0
                                lim_price = base_price - (limit_dist / pip_mult) if trade_side == "buy" else base_price + (limit_dist / pip_mult)
                                lim_price = round(lim_price, digits)
                                t = threading.Thread(target=_place_init_limit, args=(i, lim_price))
                                threads.append(t)
                                t.start()
                            for t in threads:
                                t.join()
                            placed_now = sum(results)
                            any_placed = placed_now > 0
                        else:
                            for i in range(to_place):
                                logger.info("[%s] cycle_limit_open [%d/%d]: placing %s at %.5f",
                                            account_id, already_placed + i + 1, batch_size, limit_type, limit_price)
                                order_result = direct_acct.send_limit_order(
                                    pair, trade_side, op_lot_size, limit_price, limit_type,
                                    session_id=session_id, comment=comment
                                )
                                if isinstance(order_result, tuple) and not order_result[0]:
                                    logger.warning("[%s] cycle_limit_open [%d/%d]: limit order failed",
                                                   account_id, already_placed + i + 1, batch_size)
                                else:
                                    any_placed = True
                                    placed_now += 1
                                
                        if placed_now > 0:
                            prog["limit_placed_this_batch"] = already_placed + placed_now
                            session["cycle_progress"] = prog
                            
                        if not any_placed:
                            logger.warning("[%s] cycle_limit_open: all %d limit orders failed — clearing in-flight and resetting open_dispatched", account_id, to_place)
                            self.dd["in_flight_commands"].pop((session_id, account_id), None)
                            prog.pop("open_dispatched", None)
                            session["cycle_progress"] = prog
                        else:
                            had_cycle = True
                    elif action == "open_limit":
                        limit_dist = session.get("limit_distance") or 100
                        quote = direct_acct.get_quote_direct(pair)
                        base_price = (quote.get("ask", 0) if trade_side == "buy" else quote.get("bid", 0)) if quote else 0
                        pip_mult = 1000.0 if "JPY" in pair.upper() else 100000.0
                        digits = 3 if "JPY" in pair.upper() else 5
                        raw_limit = base_price - (limit_dist / pip_mult) if trade_side == "buy" else base_price + (limit_dist / pip_mult)
                        limit_price = round(raw_limit, digits)
                        limit_type = "BuyLimit" if trade_side == "buy" else "SellLimit"
                        order_result = direct_acct.send_limit_order(
                            pair, trade_side, lot_size, limit_price, limit_type,
                            session_id=session_id, comment=comment
                        )
                        if isinstance(order_result, tuple) and not order_result[0]:
                            logger.warning("[%s] Order failed (returned False) — clearing in-flight", account_id)
                            self.dd["in_flight_commands"].pop((session_id, account_id), None)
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
                                   account_id, action, repr(result))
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
                        # Calculate the TP price ONCE so all tickets in the batch close simultaneously
                        quote = direct_acct.get_quote_direct(pair)
                        base_price = (quote.get("bid", 0) if original_side == "buy" else quote.get("ask", 0)) if quote else 0
                        pip_mult = 1000.0 if "JPY" in pair.upper() else 100000.0
                        limit_price = base_price + (limit_dist / pip_mult) if original_side == "buy" else base_price - (limit_dist / pip_mult)
                        limit_price = round(limit_price, 3 if "JPY" in pair.upper() else 5)

                        any_tp_ok = False
                        all_tp_ok = True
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
                                all_tp_ok = False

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
                                batch_close_prices = []
                                for ticket in batch_tickets:
                                    actual_p = direct_acct.get_closed_ticket_price(ticket, symbol=pair)
                                    c_price = actual_p if (actual_p and actual_p > 0) else limit_price
                                    batch_close_prices.append(c_price)
                                    session.setdefault("close_fills", []).append({
                                        "account": account_id,
                                        "ticket": ticket,
                                        "price": c_price,
                                        "ts": time.strftime("%Y-%m-%d %H:%M:%S"),
                                        "ts_epoch": time.time(),
                                        "external": True,
                                    })
                                if batch_close_prices:
                                    prog["last_close_price"] = sum(batch_close_prices) / len(batch_close_prices)
                                session["cycle_progress"] = prog
                            self.dd["in_flight_commands"].pop((session.get("id", ""), account_id), None)
                        elif any_tp_ok and all_tp_ok:
                            # At least one TP set successfully and NO failures — mark as broker-confirmed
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
        # Filter eligible fills (apply age filter for limit mode)
        eligible_fills = []
        now_epoch = time.time()
        # For close_limit mode, also exclude fills whose TP has already been set.
        # _should_issue_command uses close_limit_fills to determine pending fills;
        # we must use the same filter here so we modify the correct ticket.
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

        for fill in eligible_fills:
            if processed_count >= batch_count:
                break

            ticket = fill.get("ticket")
            side_info = session.get("sides", {}).get(account_id, {})
            original_side = side_info.get("action", "buy")

            # Look up actual position volume from broker — MT5 rejects mismatched lots
            actual_lots = fill.get("lots") or lot_size
            ticket_found = False
            orders = []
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
                if orders:
                    for o in orders:
                        o_sym = (o.get("Symbol") or o.get("symbol") or "").strip().upper()
                        # Match symbol (strip broker suffixes if needed)
                        if o_sym and (o_sym == pair_clean or o_sym.startswith(pair_clean) or pair_clean.startswith(o_sym)):
                            matching_orders.append(o)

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
                # CLOSE-LIMIT: modify TakeProfit to passive limit price
                quote = direct_acct.get_quote_direct(pair)
                base_price = (quote.get("bid", 0) if original_side == "buy" else quote.get("ask", 0)) if quote else 0
                pip_mult = 1000.0 if "JPY" in pair.upper() else 100000.0
                limit_price = base_price + (limit_dist / pip_mult) if original_side == "buy" else base_price - (limit_dist / pip_mult)
                logger.info("[%s] LIMIT CLOSE: modifying TP ticket=%s pair=%s side=%s lots=%s TP=%.5f",
                            account_id, ticket, pair, original_side, actual_lots, limit_price)
                direct_acct.modify_position_tp(ticket, pair, original_side, actual_lots, limit_price)
                # Track that TP has been placed (prevents re-applying on every loop)
                session.setdefault("close_limit_fills", []).append({
                    "account": account_id,
                    "ticket": ticket,
                    "tp": limit_price,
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
