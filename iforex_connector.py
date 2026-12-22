#!/usr/bin/env python3
"""
iforex_connector.py — iFOREX WebPL4 Direct API Connector

Connects directly to iFOREX WebPL4 endpoints (trader.iforex.com) using pure HTTP:
- Feeds quotes/account data into ea_account_info + ea_heartbeats for TradeDashboardPY
- Provides open_order() and close_order() mapped to /webpl4/Deals/OpenDeal and /webpl4/Deals/CloseDeals
- Queries margin requirements and active positions
- Implements the standard connector interface matching MTDirectManager & FixAccountManager
"""

import os
import sys
import json
import time
import logging
import threading
import requests
from typing import Dict, Any, Optional, List, Tuple
from datetime import datetime, timezone

logger = logging.getLogger("iforex_connector")

# ─── Instrument ID Mappings ──────────────────────────────────────────────────
INSTRUMENT_MAP = {
    "EURUSD": 3631,
    "EUR/USD": 3631,
    "USDJPY": 12055,
    "USD/JPY": 12055,
    "GBPUSD": 4143,
    "GBP/USD": 4143,
    "AUDUSD": 303,
    "AUD/USD": 303,
    "NZDUSD": 7727,
    "NZD/USD": 7727,
    "USDCAD": 12035,
    "USD/CAD": 12035,
    "USDCHF": 12036,
    "USD/CHF": 12036,
    "GBPCHF": 4100,
    "GBP/CHF": 4100,
    "AUDCHF": 260,
    "AUD/CHF": 260,
    "EURCHF": 3588,
    "EUR/CHF": 3588,
    "GOLD": 13103,
    "XAUUSD": 13103,
    "GOLD/USD": 13103,
    "OIL": 24623,
    "OIL/USD": 24623,
}

REVERSE_INSTRUMENT_MAP = {
    3631: "EURUSD",
    12055: "USDJPY",
    4143: "GBPUSD",
    303: "AUDUSD",
    7727: "NZDUSD",
    12035: "USDCAD",
    12036: "USDCHF",
    4100: "GBPCHF",
    260: "AUDCHF",
    3588: "EURCHF",
    13103: "GOLD",
    24623: "OIL"
}


def _parse_iforex_epoch(val: Any) -> Optional[float]:
    """Robustly parse an epoch or timestamp string from iFOREX into a UTC Unix timestamp."""
    if val is None or val == "":
        return None
    if isinstance(val, (int, float)):
        # Handle milliseconds timestamp (> year 1973 in ms)
        if val > 1e11:
            return float(val) / 1000.0
        return float(val)
    s = str(val).strip()
    if not s:
        return None
    # Purely numeric string
    try:
        f_val = float(s)
        if f_val > 1e11:
            return f_val / 1000.0
        return f_val
    except ValueError:
        pass
    # MS AJAX /Date(1234567890000)/ format
    if "/Date(" in s:
        import re
        m = re.search(r'/Date\((\d+)', s)
        if m:
            return float(m.group(1)) / 1000.0
    # ISO 8601 strings
    cleaned = s.replace("Z", "+00:00")
    try:
        dt = datetime.fromisoformat(cleaned)
        if dt.tzinfo is not None:
            return dt.timestamp()
        return dt.replace(tzinfo=timezone.utc).timestamp()
    except Exception:
        pass
    import re
    s_clean = re.sub(r'\.\d+(?=\s*$|\s*[a-zA-Z]+$)', '', s)
    formats = (
        "%Y-%m-%d %H:%M:%S", "%Y-%m-%d %H:%M",
        "%d/%m/%Y %H:%M:%S", "%d/%m/%Y %H:%M",
        "%d/%m/%y %H:%M:%S", "%d/%m/%y %H:%M",
        "%m/%d/%Y %H:%M:%S", "%m/%d/%Y %H:%M",
        "%m/%d/%y %H:%M:%S", "%m/%d/%y %H:%M",
        "%Y.%m.%d %H:%M:%S", "%Y.%m.%d %H:%M",
        "%d.%m.%Y %H:%M:%S", "%d.%m.%Y %H:%M",
        "%m/%d/%Y %I:%M:%S %p", "%m/%d/%Y %I:%M %p",
        "%d/%m/%Y %I:%M:%S %p", "%d/%m/%Y %I:%M %p",
    )
    for fmt in formats:
        try:
            dt = datetime.strptime(s_clean, fmt)
            return dt.replace(tzinfo=timezone.utc).timestamp()
        except Exception:
            continue
    return None


# ─── Notional Quantity & Lot Conversion Helpers ──────────────────────────────
FOREX_CURRENCIES = {
    "USD", "EUR", "GBP", "JPY", "AUD", "NZD", "CAD", "CHF",
    "NOK", "SEK", "SGD", "HKD", "TRY", "ZAR", "MXN", "PLN",
    "CZK", "DKK", "HUF", "CNH", "ILS"
}

def is_forex_pair(symbol: str) -> bool:
    """Check if an instrument symbol represents a Forex currency pair."""
    sym_clean = str(symbol).upper().replace("/", "").replace(" ", "").replace("-", "").replace(".", "")
    if any(k in sym_clean for k in ("GOLD", "XAU", "SILVER", "XAG", "OIL", "WTI", "BRENT", "US30", "US500", "NAS100", "DE30", "DE40", "UK100", "BTC", "ETH")):
        return False
    if len(sym_clean) == 6 and sym_clean[:3] in FOREX_CURRENCIES and sym_clean[3:] in FOREX_CURRENCIES:
        return True
    if "/" in str(symbol):
        parts = str(symbol).upper().split("/")
        if len(parts) == 2 and parts[0] in FOREX_CURRENCIES and parts[1] in FOREX_CURRENCIES:
            return True
    if sym_clean in ("EURUSD", "USDJPY", "GBPUSD", "AUDUSD", "NZDUSD", "USDCAD", "USDCHF"):
        return True
    return True

def lot_to_notional(symbol: str, lot_or_amount: float) -> int:
    """
    Convert lot size or amount to notional quantity for iFOREX orders.
    For Forex pairs: 1 lot = 100,000 units of base currency (e.g. 1 lot USD/JPY = 100,000 USD).
    If lot_or_amount < 500, it is treated as standard lot size (e.g. 1.0 -> 100,000, 0.1 -> 10,000).
    If lot_or_amount >= 500, it is assumed to be already in notional units.
    """
    if lot_or_amount <= 0:
        return 0
    if is_forex_pair(symbol):
        if lot_or_amount < 500.0:
            return int(round(lot_or_amount * 100000.0))
        return int(round(lot_or_amount))
    else:
        if lot_or_amount < 500.0:
            return int(round(lot_or_amount * 100.0))
        return int(round(lot_or_amount))

def notional_to_lots(symbol: str, amount: float) -> float:
    """
    Convert notional unit amount back to lot size for display and dashboard accounting.
    For Forex pairs: 100,000 units = 1.0 lot.
    """
    if amount <= 0:
        return 0.0
    if is_forex_pair(symbol):
        if amount >= 500.0:
            return round(amount / 100000.0, 4)
        return round(amount, 4)
    return round(amount, 4)


def parse_symbol_currencies(symbol: str) -> Tuple[str, str]:
    """
    Returns (base_currency, quote_currency) for a trading symbol.
    e.g. 'USD/JPY' -> ('USD', 'JPY')
         'EURUSD'  -> ('EUR', 'USD')
         'GOLD'    -> ('XAU', 'USD')
         'OIL'     -> ('OIL', 'USD')
    """
    sym = str(symbol or "").strip().upper()
    if "/" in sym:
        parts = sym.split("/")
        if len(parts) == 2:
            return parts[0].strip(), parts[1].strip()
    clean = sym.replace("/", "").replace(" ", "").replace("-", "").replace(".", "")
    if any(k in clean for k in ("GOLD", "XAU")):
        return "XAU", "USD"
    if any(k in clean for k in ("OIL", "WTI", "BRENT")):
        return "OIL", "USD"
    if len(clean) >= 6:
        return clean[:3], clean[3:6]
    return clean, "USD"


# ─── Account Class ──────────────────────────────────────────────────────────
class IForexAccount:
    def __init__(self, config: Dict[str, Any], dashboard_data: Dict[str, Any]):
        self.config = config
        self.account_id = str(config.get("account_id", "IFOREX_01"))
        self.label = config.get("label", self.account_id)
        self.account_number = str(config.get("account_number", "12279333"))
        self.cookie = config.get("cookie", "")
        self.security_token = config.get("security_token", 0)
        self.base_url = config.get("base_url", "https://trader.iforex.com/webpl4")
        self.conn_type = "iforex_direct"
        self.connected = False
        self.dd = dashboard_data
        
        self.session = requests.Session()
        # Derive origin and referer from base_url so .eu accounts use the correct domain
        from urllib.parse import urlparse as _urlparse
        _parsed_url = _urlparse(self.base_url)
        _origin = f"{_parsed_url.scheme}://{_parsed_url.netloc}"
        _referer = f"{self.base_url}/trading/new-transaction"
        self.session.headers.update({
            "User-Agent": "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/152.0.0.0 Safari/537.36 Edg/152.0.0.0",
            "Referer": _referer,
            "Origin": _origin,
            "X-Requested-With": "XMLHttpRequest",
            "Accept": "application/json, text/javascript, */*; q=0.01",
            "sec-ch-ua": '"Chromium";v="152", "Not?A_Brand";v="24", "Microsoft Edge";v="152"',
            "sec-ch-ua-mobile": "?0",
            "sec-ch-ua-platform": '"Windows"',
            "sec-fetch-dest": "empty",
            "sec-fetch-mode": "cors",
            "sec-fetch-site": "same-origin"
        })
        if self.cookie:
            self.session.headers["Cookie"] = self.cookie

        self._quotes_cache: Dict[str, Dict[str, float]] = {}
        self._margin_cache: Dict[int, float] = {}
        self._open_orders: List[Dict[str, Any]] = []
        self._seen_ticket_ids: set = set()
        self._account_summary: Dict[str, float] = {}
        self.is_market_closed: bool = False
        self._last_401_ts = 0.0
        self._last_relogin_attempt_ts = 0.0
        self._running = False
        self._poll_thread = None
        self._pos_sync_thread = None
        self._lock = threading.RLock()
        self._empty_deal_reads = 0

        # Position persistence file
        self.positions_file = os.path.join(
            os.path.dirname(os.path.abspath(__file__)),
            "configs",
            f"iforex_positions_{self.account_id}.json"
        )
        self._load_persisted_positions()

    def _load_persisted_positions(self):
        """Load open positions saved from previous runs."""
        if os.path.exists(self.positions_file):
            try:
                with open(self.positions_file, "r", encoding="utf-8") as f:
                    data = json.load(f)
                if isinstance(data, list):
                    with self._lock:
                        self._open_orders = data
                        for o in data:
                            t = o.get("Ticket") or o.get("ticket")
                            if t:
                                self._seen_ticket_ids.add(str(t))
                            # Heal legacy stored unadjusted JPY profit (e.g. -1500 JPY stored as USD)
                            sym = o.get("Symbol") or o.get("symbol") or ""
                            _, quote_c = parse_symbol_currencies(sym)
                            op = float(o.get("OpenPrice") or o.get("open_price") or 0.0)
                            p = float(o.get("Profit") or o.get("profit") or 0.0)
                            if quote_c == "JPY" and op > 50 and abs(p) > 100:
                                p = round(p / op, 2)
                                o["Profit"] = p
                                o["profit"] = p
                    logger.info("[%s] Restored %d persisted open position(s) from %s",
                                self.account_id, len(data), self.positions_file)
            except Exception as ex:
                logger.warning("[%s] Could not load persisted positions: %s", self.account_id, ex)

    def _save_open_orders(self):
        """Save open positions to disk for crash/restart recovery."""
        try:
            os.makedirs(os.path.dirname(self.positions_file), exist_ok=True)
            with self._lock:
                snapshot = list(self._open_orders)
            with open(self.positions_file, "w", encoding="utf-8") as f:
                json.dump(snapshot, f, indent=2)
        except Exception as ex:
            logger.warning("[%s] Could not save open positions: %s", self.account_id, ex)

    def start(self):
        """Start background polling and fast HTTP position reconciliation."""
        self._running = True
        self.connected = True
        # Immediate fast reconciliation before starting worker loops
        try:
            # Opportunistic HTTP probe (rarely finds anything — iForex uses SignalR for positions)
            self._sync_open_positions_http()
            self._sync_closed_positions_http()
            self._sync_account_balance_http()
            self._update_ea_account_info()
        except Exception as e:
            logger.debug("[%s] Initial position reconciliation error: %s", self.account_id, e)

        self._poll_thread = threading.Thread(target=self._poll_loop, daemon=True, name=f"iforex_poll_{self.account_id}")
        self._poll_thread.start()
        self._pos_sync_thread = threading.Thread(target=self._position_sync_loop, daemon=True, name=f"iforex_pos_sync_{self.account_id}")
        self._pos_sync_thread.start()
        # Browser-based position sync: scrapes open deals from the React DOM every 5 min.
        # This is the only reliable way to pick up positions opened outside the dashboard.
        self._browser_sync_thread = threading.Thread(target=self._browser_position_sync_loop, daemon=True, name=f"iforex_browser_sync_{self.account_id}")
        self._browser_sync_thread.start()
        logger.info("[%s] iFOREX Direct polling, HTTP position sync & browser position sync threads started", self.account_id)

    def stop(self):
        """Stop background polling."""
        self._running = False
        self.connected = False
        with self._lock:
            self._quotes_cache.clear()
        if "ea_account_info" in self.dd and self.account_id in self.dd["ea_account_info"]:
            self.dd["ea_account_info"][self.account_id]["connected"] = False

    def fetch_quote_live(self, symbol: str) -> Optional[Tuple[float, float]]:
        """Actively fetch live bid/ask from iFOREX WebPL4 for symbol."""
        if not self.connected and self._last_401_ts > 0 and (time.time() - self._last_401_ts) < 30:
            return None

        sym_clean = symbol.upper().replace("/", "").replace(" ", "").replace("-", "").replace(".", "")
        inst_id = INSTRUMENT_MAP.get(sym_clean)
        if not inst_id:
            logger.debug("[%s] fetch_quote_live: unmapped iFOREX symbol %s", self.account_id, symbol)
            return None

        # 1. Primary: FeedsHistory/GetTicks (real live ticks: rateType 1 = Bid, rateType 0 = Ask)
        url_ticks = f"{self.base_url}/FeedsHistory/GetTicks"
        try:
            r_bid = self.session.get(url_ticks, params={"instrumentId": inst_id, "numTicks": 1, "rateType": 1}, timeout=3.0)
            r_ask = self.session.get(url_ticks, params={"instrumentId": inst_id, "numTicks": 1, "rateType": 0}, timeout=3.0)
            if r_bid.status_code == 200 and r_ask.status_code == 200:
                self.connected = True
                b_ticks = r_bid.json().get("Ticks", [])
                a_ticks = r_ask.json().get("Ticks", [])
                if b_ticks and a_ticks:
                    bid = float(b_ticks[-1][1])
                    ask = float(a_ticks[-1][1])
                    if bid > 0 and ask > 0:
                        with self._lock:
                            self._quotes_cache[sym_clean] = {"bid": bid, "ask": ask, "ts": time.time()}
                        return (bid, ask)
            elif r_bid.status_code == 401 or r_ask.status_code == 401:
                # Try fast in-memory HTTP token refresh first
                if not self.refresh_security_token_http():
                    self.connected = False
                    now_ts = time.time()
                    if now_ts - self._last_401_ts > 60:
                        self._last_401_ts = now_ts
                        logger.warning("[%s] iFOREX session expired (401 Unauthorized) — initiating auto-recovery...", self.account_id)
                        self._trigger_auto_relogin()
                return None
        except Exception as e:
            logger.debug("[%s] FeedsHistory/GetTicks error for %s: %s", self.account_id, symbol, e)

        # 2. Fallback to GetDealMarginDetails
        url_margin = f"{self.base_url}/Deals/GetDealMarginDetails"
        try:
            resp = self.session.get(url_margin, params={"instrumentId": inst_id}, timeout=3.0)
            if resp.status_code == 200:
                self.connected = True
                try:
                    data = resp.json()
                    res = data.get("Result", {}) or data
                    rate = float(res.get("SpotRate") or res.get("Rate") or res.get("MarketRate") or 0.0)
                    if rate > 0:
                        spread = 0.00015 if "JPY" not in sym_clean and "GOLD" not in sym_clean else (0.015 if "JPY" in sym_clean else 0.3)
                        bid = round(rate - spread / 2, 5)
                        ask = round(rate + spread / 2, 5)
                        with self._lock:
                            self._quotes_cache[sym_clean] = {"bid": bid, "ask": ask, "ts": time.time()}
                        return (bid, ask)
                except Exception:
                    pass
            elif resp.status_code == 401:
                if not self.refresh_security_token_http():
                    self.connected = False
                    now_ts = time.time()
                    if now_ts - self._last_401_ts > 60:
                        self._last_401_ts = now_ts
                        logger.warning("[%s] iFOREX session expired (401) on margin check — initiating auto-recovery...", self.account_id)
                        self._trigger_auto_relogin()
        except Exception:
            pass

        return None

    def refresh_security_token_http(self) -> Optional[int]:
        """Fast in-memory token refresh via GET /webpl4/InitialData/GetData (< 300ms, NO BROWSER)."""
        try:
            url = f"{self.base_url}/InitialData/GetData?rnd={time.time()}"
            r = self.session.get(url, timeout=5.0)
            if r.status_code == 200:
                data = r.json()
                tok = data.get("systemInfo", {}).get("securityToken")
                if tok:
                    self.security_token = int(tok)
                    self.config["security_token"] = self.security_token
                    self.connected = True
                    self._last_401_ts = 0.0
                    # Also persist to configs/iforex_accounts.json
                    try:
                        cfg_path = os.path.join(os.path.dirname(os.path.abspath(__file__)), "configs", "iforex_accounts.json")
                        if os.path.exists(cfg_path):
                            with open(cfg_path, "r", encoding="utf-8") as f:
                                cfgs = json.load(f)
                            if self.account_id in cfgs:
                                cfgs[self.account_id]["security_token"] = self.security_token
                                with open(cfg_path, "w", encoding="utf-8") as f:
                                    json.dump(cfgs, f, indent=2)
                    except Exception:
                        pass
                    logger.info("[%s] Refreshed security token via fast HTTP: %s", self.account_id, self.security_token)
                    # Also grab open positions embedded in the InitialData response
                    try:
                        self._parse_open_positions_from_initial_data(data)
                    except Exception:
                        pass
                    return self.security_token
        except Exception as e:
            logger.warning("[%s] Fast HTTP token refresh failed: %s", self.account_id, e)
        return None

    def _parse_deal_list(self, deals_raw: list, source: str) -> int:
        """
        Merge a raw list of open deal dicts into _open_orders.
        Handles both the InitialData/GetData field names and the React DOM field names
        returned by the browser scraper (same data, same structure).

        Field name variants observed:
          Ticket    : positionNumber | orderID | itemId | ItemId | ticket | Ticket
          Instrument: instrumentID | instrumentId | InstrumentId  (int -> REVERSE_INSTRUMENT_MAP)
          Direction : orderDir (1=buy, 0=sell) | direction (bool: true=sell) | Type/type
          Amount    : dealAmount | amount | Amount | baseAmount
          Open rate : orderRateNumeric | orderRate | openRate | OpenRate | openPrice
          Open time : exeTime | openDateTime | OpenDateTime | openTime
          Profit    : plNumeric | profit | Profit | pandLCalc

        Returns number of new positions merged.
        """
        if not deals_raw or not isinstance(deals_raw, list):
            return 0

        new_count = 0
        patched_count = 0
        with self._lock:
            # Build a map of existing positions so we can patch missing open_epoch
            existing_map = {}
            for o in self._open_orders:
                t = str(o.get("Ticket") or o.get("ticket") or "")
                if t:
                    existing_map[t] = o
            existing_tickets = set(existing_map.keys())
            for d in deals_raw:
                if not isinstance(d, dict):
                    continue
                # # ── Ticket ──────────────────────────────────────────────────
                ticket = str(
                    d.get("positionNumber") or d.get("orderID") or
                    d.get("itemId") or d.get("ItemId") or
                    d.get("ticket") or d.get("Ticket") or ""
                ).strip()
                if not ticket or ticket == "0":
                    continue
                if ticket in existing_tickets:
                    # Patch open_epoch/open_time if missing on the stored position
                    existing = existing_map[ticket]
                    if not existing.get("open_epoch"):
                        raw_t = str(
                            d.get("exeTime") or d.get("openDateTime") or
                            d.get("OpenDateTime") or d.get("openTime") or
                            d.get("OpenTime") or ""
                        )
                        if raw_t:
                            oe = _parse_iforex_epoch(raw_t)
                            if oe is not None:
                                existing["open_epoch"] = oe
                                existing["open_time"] = raw_t
                                existing["OpenTime"] = raw_t
                                patched_count += 1
                    continue

                # ── Direction ────────────────────────────────────────────────
                order_dir = d.get("orderDir")
                dir_bool  = d.get("direction", d.get("Direction"))
                if order_dir is not None:
                    # 1 = buy, 0 = sell  (React DOM convention)
                    direction = "buy" if int(order_dir) == 1 else "sell"
                elif dir_bool is not None:
                    # bool true = sell  (InitialData convention)
                    if isinstance(dir_bool, bool):
                        direction = "sell" if dir_bool else "buy"
                    else:
                        direction = "sell" if str(dir_bool).lower() in ("true", "sell", "1") else "buy"
                else:
                    direction = str(d.get("Type") or d.get("type") or "buy").lower()
                    direction = "sell" if "sell" in direction else "buy"

                # ── Symbol from instrument ID ────────────────────────────────
                inst_id = d.get("instrumentID") or d.get("instrumentId") or d.get("InstrumentId")
                symbol = ""
                if inst_id is not None:
                    try:
                        symbol = REVERSE_INSTRUMENT_MAP.get(int(inst_id), "")
                    except (ValueError, TypeError):
                        pass
                if not symbol:
                    symbol = str(d.get("symbol") or d.get("Symbol") or "UNKNOWN")

                # ── Amount / Lots ────────────────────────────────────────────
                amt_raw = d.get("dealAmount") or d.get("amount") or d.get("Amount") or d.get("baseAmount") or 0
                try:
                    amount = float(str(amt_raw).replace(",", ""))
                except (ValueError, TypeError):
                    amount = 0.0
                lots = notional_to_lots(symbol, amount)

                # ── Open rate ────────────────────────────────────────────────
                open_rate = float(
                    d.get("orderRateNumeric") or d.get("orderRate") or
                    d.get("openRate") or d.get("OpenRate") or d.get("openPrice") or 0.0
                )

                # ── Open time ────────────────────────────────────────────────
                open_time = str(
                    d.get("exeTime") or d.get("openDateTime") or
                    d.get("OpenDateTime") or d.get("openTime") or ""
                )
                open_epoch = _parse_iforex_epoch(open_time) if open_time else None

                # ── Profit ───────────────────────────────────────────────────
                profit = float(d.get("plNumeric") or d.get("profit") or d.get("Profit") or d.get("pandLCalc") or 0.0)

                order_entry = {
                    "Ticket": ticket, "ticket": ticket,
                    "Symbol": symbol, "symbol": symbol,
                    "Type": direction, "direction": direction,
                    "Lots": lots, "lots": lots,
                    "Amount": amount, "amount": amount,
                    "OpenPrice": open_rate, "open_price": open_rate,
                    "OpenTime": open_time, "open_time": open_time,
                    "open_epoch": open_epoch,
                    "Profit": profit, "profit": profit,
                    "source": source,
                }
                self._open_orders.append(order_entry)
                existing_tickets.add(ticket)
                new_count += 1

        if new_count > 0 or patched_count > 0:
            self._save_open_orders()
        if new_count > 0:
            logger.info("[%s] %s: merged %d pre-existing open position(s) into tracker",
                        self.account_id, source, new_count)
        if patched_count > 0:
            logger.info("[%s] %s: patched open_epoch on %d existing position(s)",
                        self.account_id, source, patched_count)
        return new_count

    def _parse_open_positions_from_initial_data(self, data: dict) -> int:
        """Extract and merge open deals from an InitialData/GetData response dict."""
        # Log top-level keys once so we can diagnose field name mismatches
        if not getattr(self, "_initial_data_keys_logged", False):
            self._initial_data_keys_logged = True
            logger.info("[%s] InitialData/GetData top-level keys: %s",
                        self.account_id, list(data.keys())[:30])

        # Try every plausible nesting location
        deals_raw = None
        for candidate in [
            data.get("openDeals"),
            data.get("OpenDeals"),
            (data.get("portfolio") or {}).get("openDeals"),
            (data.get("Portfolio") or {}).get("openDeals"),
            (data.get("customer") or {}).get("openDeals"),
            (data.get("Customer") or {}).get("openDeals"),
            (data.get("data") or {}).get("openDeals"),
        ]:
            if candidate and isinstance(candidate, list):
                deals_raw = candidate
                break

        if not deals_raw:
            # Log a sample of the response at DEBUG so we can find the right key
            logger.debug("[%s] InitialData: no openDeals list found under known keys. "
                         "Sample: %s", self.account_id,
                         str({k: (type(v).__name__, len(v) if isinstance(v, (list, dict)) else v)
                              for k, v in list(data.items())[:20]}))
            return 0

        logger.info("[%s] InitialData: found %d open deal(s) to parse", self.account_id, len(deals_raw))
        if deals_raw:
            logger.info("[%s] InitialData first deal keys: %s",
                        self.account_id, list(deals_raw[0].keys()) if isinstance(deals_raw[0], dict) else deals_raw[0])
        return self._parse_deal_list(deals_raw, "InitialData")

    def _sync_open_positions_http(self) -> int:
        """
        Probe InitialData/GetData for open positions (opportunistic — iForex loads
        positions via SignalR push, not REST, so this rarely finds anything).
        Returns number of new positions merged.
        """
        try:
            url = f"{self.base_url}/InitialData/GetData?rnd={time.time()}"
            r = self.session.get(url, timeout=8.0)
            if r.status_code == 200:
                data = r.json()
                tok = (data.get("systemInfo") or {}).get("securityToken")
                if tok:
                    self.security_token = int(tok)
                    self.connected = True
                    self._last_401_ts = 0.0
                return self._parse_open_positions_from_initial_data(data)
            elif r.status_code in (401, 403):
                self.refresh_security_token_http()
        except Exception as e:
            logger.debug("[%s] _sync_open_positions_http error: %s", self.account_id, e)
        return 0

    def _browser_sync_open_positions(self) -> int:
        """
        Use the Playwright browser scraper to fetch live open positions.
        iForex has no REST API for open positions — they are pushed via SignalR
        after the SPA loads, so the browser is the only reliable source.

        Runs on startup (in a background thread) and every ~5 minutes thereafter
        via _browser_position_sync_loop().  Uses the per-account profile dir so
        .eu and .com accounts stay isolated.

        The broker's list is AUTHORITATIVE — we replace _open_orders entirely
        with the broker's current set, preserving any locally-tracked positions
        that are pending fills (not yet confirmed by the broker).  This prevents
        stale positions (from previous runs or pre-merge persisted data) from
        accumulating indefinitely when they can no longer be detected via the
        closed-deals API (aged out of the pageSize window).

        Returns number of new positions added (vs previous snapshot).
        """
        try:
            from iforex_auto_login import fetch_active_deals_and_summary, _profile_dir_for
            profile_dir = _profile_dir_for(self.account_id)
            logger.info("[%s] Browser position sync starting (base=%s profile=%s)...",
                        self.account_id, self.base_url, profile_dir)
            deals, summary = fetch_active_deals_and_summary(
                timeout_sec=40,
                base_url=self.base_url,
                profile_dir=profile_dir,
            )
            if deals is None:
                logger.warning("[%s] Browser position sync: session expired or login required", self.account_id)
                return 0

            # ── PARTIAL-READ DROP GUARD ──
            # If the broker previously had positions (> 0), but this sync returned 0 deals:
            # this often happens when the DOM rows haven't finished rendering in the browser
            # or during a transient session hiccup. Do NOT immediately wipe all open positions!
            # Require at least 2 consecutive confirmed zero-reads before accepting that all positions were closed.
            prev_count = len(self._open_orders)
            if len(deals) == 0 and prev_count > 0:
                self._empty_deal_reads = getattr(self, "_empty_deal_reads", 0) + 1
                if self._empty_deal_reads < 2:
                    logger.warning(
                        "[%s] Browser position sync: DROP GUARD triggered — prev=%d positions, now=0 positions (poll %d/2). "
                        "Skipping position wipe on transient zero-read to prevent false cascade.",
                        self.account_id, prev_count, self._empty_deal_reads
                    )
                    return 0
                logger.info(
                    "[%s] Browser position sync: 0 positions confirmed over %d polls — proceeding with update",
                    self.account_id, self._empty_deal_reads
                )
            else:
                self._empty_deal_reads = 0

            logger.info("[%s] Browser position sync: got %d open deal(s) from broker", self.account_id, len(deals))

            # Update summary (balance, equity, etc.) if available
            if summary:
                with self._lock:
                    self._account_summary.update({k: v for k, v in summary.items() if v})
                    if summary.get("account_currency"):
                        self.config.setdefault("account_currency", summary["account_currency"])

            # ── Authoritative replace ─────────────────────────────────────────
            # The browser gives us the broker's exact current open position set.
            # Replace _open_orders wholesale rather than merging, so stale entries
            # (pre-merge persisted data, aged-out tickets, symbol-format mismatches
            # like "USD/CHF" vs "USDCHF") cannot accumulate indefinitely.
            #
            # We preserve locally-tracked orders that are NOT in the broker list
            # only if they were opened in the last 90 seconds (pending fill window)
            # to avoid prematurely dropping a just-opened order the broker hasn't
            # yet confirmed in the DOM.
            with self._lock:
                broker_tickets = {str(d.get("Ticket") or d.get("ticket") or "") for d in deals}
                broker_tickets.discard("")
                now_ts = time.time()
                # Positions to keep from the old list: only very-recently opened
                # local entries not yet confirmed by the broker (fill pending)
                pending_local = [
                    o for o in self._open_orders
                    if str(o.get("Ticket") or o.get("ticket") or "") not in broker_tickets
                    and (now_ts - float(o.get("open_epoch") or now_ts)) < 90
                ]
                prev_count = len(self._open_orders)
                self._open_orders = list(deals) + pending_local
                new_count = len(self._open_orders)
                added = max(0, new_count - prev_count)
                stale_pruned = prev_count - new_count + added  # negative means growth
                if stale_pruned > 0:
                    logger.info("[%s] Browser position sync: replaced %d positions with %d from broker "
                                "(pruned %d stale, kept %d pending-local)",
                                self.account_id, prev_count, new_count, stale_pruned, len(pending_local))
                else:
                    logger.info("[%s] Browser position sync: %d position(s) now tracked (%d from broker, %d pending-local)",
                                self.account_id, new_count, len(deals), len(pending_local))
                self._save_open_orders()

            self._update_ea_account_info()
            return added
        except Exception as e:
            logger.warning("[%s] Browser position sync error: %s", self.account_id, e)
            return 0

    def _browser_position_sync_loop(self):
        """
        Background thread: runs _browser_sync_open_positions on startup (after a
        short delay for the session to settle) then every 5 minutes.
        Uses the browser profile lock so it never runs concurrently with a login.
        """
        # Short delay on first run to let the poll loop establish connection first
        time.sleep(5)
        while self._running:
            try:
                self._browser_sync_open_positions()
            except Exception as e:
                logger.debug("[%s] _browser_position_sync_loop error: %s", self.account_id, e)
            # Sleep 5 minutes between syncs; check _running every 10s so we can exit cleanly
            for _ in range(30):
                if not self._running:
                    return
                time.sleep(10)







    def _trigger_auto_relogin(self):
        """Trigger background Playwright auto-login if credentials or profile exist with backoff."""
        fail_count = getattr(self, "_auto_relogin_fails", 0)
        cooldown = 60.0 if fail_count == 0 else (300.0 if fail_count == 1 else 900.0)
        now = time.time()
        if now - getattr(self, "_last_relogin_attempt_ts", 0.0) < cooldown:
            logger.warning("[%s] Auto-relogin debounced (cooldown %.0fs, fails=%d)", self.account_id, cooldown, fail_count)
            return
        if getattr(self, "_relogin_in_progress", False):
            return
        self._last_relogin_attempt_ts = now
        self._relogin_in_progress = True

        def _worker():
            try:
                from iforex_auto_login import refresh_iforex_session
                logger.info("[%s] Triggering automatic iFOREX session recovery in background...", self.account_id)
                res = refresh_iforex_session(
                    account_id=self.account_id,
                    username=self.config.get("username"),
                    password=self.config.get("password"),
                    timeout_sec=90,
                    headless=True,
                    base_url=self.base_url
                )
                if res.get("status") == "ok":
                    self._auto_relogin_fails = 0
                    self.cookie = res["cookie"]
                    self.session.headers["Cookie"] = res["cookie"]
                    self.security_token = res["security_token"]
                    self.connected = True
                    self._last_401_ts = 0.0
                    with self._lock:
                        self._quotes_cache.clear()
                    if "ea_account_info" in self.dd:
                        self.dd["ea_account_info"].setdefault(self.account_id, {})["connected"] = True
                    logger.info("[%s] Automatic session recovery succeeded! Reconnected to iFOREX.", self.account_id)
                else:
                    self._auto_relogin_fails = fail_count + 1
                    logger.warning("[%s] Headless auto-recovery did not complete (fails=%d): %s (click 'Re-Auth' in UI)",
                                   self.account_id, self._auto_relogin_fails, res.get("message"))
            except Exception as e:
                self._auto_relogin_fails = fail_count + 1
                logger.error("[%s] Background auto-login error: %s", self.account_id, e)
            finally:
                self._relogin_in_progress = False

        threading.Thread(target=_worker, daemon=True, name=f"iforex_reauth_{self.account_id}").start()

    def get_quote(self, symbol: str, allow_live: bool = False) -> Optional[Tuple[float, float]]:
        """Return (bid, ask) for symbol from cache or live fetch if allow_live=True (defaults to False for non-blocking)."""
        sym_clean = symbol.upper().replace("/", "").replace(" ", "").replace("-", "").replace(".", "")
        with self._lock:
            q = self._quotes_cache.get(sym_clean)
            if q and (time.time() - q.get("ts", 0)) < 10.0:
                return (q["bid"], q["ask"])
        if allow_live:
            return self.fetch_quote_live(symbol)
        return None

    def get_quote_to_usd_rate(self, quote_currency: str, current_pair_symbol: str = "", current_price: float = 0.0) -> float:
        """
        Get conversion multiplier from quote_currency to USD such that:
        pnl_usd = pnl_quote * rate.
        """
        quote = str(quote_currency or "USD").upper().strip()
        if quote in ("USD", ""):
            return 1.0

        clean_pair = str(current_pair_symbol or "").upper().replace("/", "").replace(" ", "").replace("-", "").replace(".", "")

        # 1. Fast path: if the current pair itself is USD/{quote} (e.g. USDJPY, USDCHF, USDCAD)
        # current_price is in units of quote currency per 1 USD (e.g. 155.98 JPY / 1 USD).
        # Therefore, 1 quote unit = 1.0 / current_price USD.
        if current_price > 0:
            if clean_pair == f"USD{quote}":
                return 1.0 / current_price
            elif clean_pair == f"{quote}USD":
                return current_price

        # 2. Try quote from cached rates for {quote}USD (e.g. EURUSD, GBPUSD, AUDUSD, NZDUSD)
        q = self.get_quote(f"{quote}USD", allow_live=False) or self.get_quote(f"{quote}/USD", allow_live=False)
        if q and q[0] > 0:
            return float(q[0])

        # 3. Try quote from cached rates for USD{quote} (e.g. USDJPY, USDCHF, USDCAD)
        q = self.get_quote(f"USD{quote}", allow_live=False) or self.get_quote(f"USD/{quote}", allow_live=False)
        if q and q[1] > 0:
            return 1.0 / float(q[1])

        # 4. Check self._quotes_cache with relaxed matching
        with self._lock:
            for k, v in self._quotes_cache.items():
                k_clean = k.upper().replace("/", "").replace(" ", "").replace("-", "").replace(".", "")
                if k_clean == f"{quote}USD":
                    rate = v.get("bid") or v.get("ask")
                    if rate and rate > 0:
                        return float(rate)
                elif k_clean == f"USD{quote}":
                    rate = v.get("ask") or v.get("bid")
                    if rate and rate > 0:
                        return 1.0 / float(rate)

        # 5. Check dashboard's ea_account_info for any connected account that has this pair's quote
        try:
            ea_info = self.dd.get("ea_account_info", {})
            for ainfo in ea_info.values():
                syms = ainfo.get("symbols", {})
                for k, v in syms.items():
                    k_clean = str(k).upper().replace("/", "").replace(" ", "").replace("-", "").replace(".", "")
                    if k_clean == f"{quote}USD":
                        r = v.get("bid") or v.get("ask")
                        if r and r > 0:
                            return float(r)
                    elif k_clean == f"USD{quote}":
                        r = v.get("ask") or v.get("bid")
                        if r and r > 0:
                            return 1.0 / float(r)
                acct_sym = str(ainfo.get("symbol") or "").upper().replace("/", "").replace(" ", "").replace("-", "").replace(".", "")
                if acct_sym == f"{quote}USD":
                    r = ainfo.get("bid") or ainfo.get("ask")
                    if r and r > 0:
                        return float(r)
                elif acct_sym == f"USD{quote}":
                    r = ainfo.get("ask") or ainfo.get("bid")
                    if r and r > 0:
                        return 1.0 / float(r)
        except Exception:
            pass

        # 6. Sanity fallback for standard currencies to prevent catastrophic 150x explosion
        if quote == "JPY":
            return 1.0 / 155.0
        elif quote == "CHF":
            return 1.0 / 0.81
        elif quote == "CAD":
            return 1.0 / 1.35
        elif quote == "GBP":
            return 1.30
        elif quote == "EUR":
            return 1.08
        elif quote == "AUD":
            return 0.65
        elif quote == "NZD":
            return 0.60

        return 1.0

    def get_usd_to_acct_rate(self, acct_cur: str) -> float:
        """Get multiplier from USD to account currency: pnl_acct = pnl_usd * rate."""
        acct = str(acct_cur or "USD").upper().strip()
        if acct in ("USD", ""):
            return 1.0
        rate_acct_to_usd = self.get_quote_to_usd_rate(acct)
        if rate_acct_to_usd > 0:
            return 1.0 / rate_acct_to_usd
        return 1.0

    def convert_pnl_to_account_currency(self, pnl_quote: float, quote_currency: str,
                                        pair_symbol: str = "", pair_price: float = 0.0) -> float:
        """Convert raw PnL from quote currency into the account's denomination currency."""
        acct_cur = (self.config.get("account_currency") or
                    getattr(self, "_account_summary", {}).get("account_currency") or "USD").upper().strip()
        quote = str(quote_currency or "USD").upper().strip()

        if quote == acct_cur:
            return pnl_quote

        rate_to_usd = self.get_quote_to_usd_rate(quote, current_pair_symbol=pair_symbol, current_price=pair_price)
        pnl_usd = pnl_quote * rate_to_usd

        if acct_cur == "USD":
            return pnl_usd

        usd_to_acct = self.get_usd_to_acct_rate(acct_cur)
        return pnl_usd * usd_to_acct

    def get_deal_margin_details(self, symbol_or_id: Any) -> Optional[Dict[str, Any]]:
        """Query margin requirements for an instrument."""
        if not self.connected and self._last_401_ts > 0 and (time.time() - self._last_401_ts) < 30:
            return None

        inst_id = INSTRUMENT_MAP.get(str(symbol_or_id).upper().replace("/", "").replace(" ", ""), symbol_or_id)
        url = f"{self.base_url}/Deals/GetDealMarginDetails"
        try:
            resp = self.session.get(url, params={"instrumentId": inst_id}, timeout=3.0)
            if resp.status_code == 200:
                self.connected = True
                try:
                    data = resp.json()
                    res = data.get("Result", {})
                    if "MarginPercentage" in res:
                        with self._lock:
                            self._margin_cache[inst_id] = float(res["MarginPercentage"])
                    return data
                except Exception:
                    return {"raw": resp.text}
            elif resp.status_code == 401:
                if not self.refresh_security_token_http():
                    self.connected = False
                    now_ts = time.time()
                    if now_ts - self._last_401_ts > 60:
                        self._last_401_ts = now_ts
                        logger.warning("[%s] iFOREX session expired (401 Unauthorized) — initiating auto-recovery...", self.account_id)
                        self._trigger_auto_relogin()
        except Exception as e:
            self.connected = False
            logger.error("[%s] GetDealMarginDetails error: %s", self.account_id, e)
        return None

    def get_deal_risk_details(self, symbol_or_id: Any) -> Optional[Dict[str, Any]]:
        """Query risk and max exposure details."""
        inst_id = INSTRUMENT_MAP.get(str(symbol_or_id).upper().replace("/", ""), symbol_or_id)
        url = f"{self.base_url}/Deals/GetDealRiskDetails"
        try:
            resp = self.session.get(url, params={"instrumentId": inst_id}, timeout=3.0)
            if resp.status_code == 200:
                self.connected = True
                return resp.json()
        except Exception as e:
            logger.error("[%s] GetDealRiskDetails error: %s", self.account_id, e)
        return None

    def get_overnight_financing(self, symbol_or_id: Any, amount: float = 1.0) -> Optional[Dict[str, Any]]:
        """Query long/short overnight swap/financing rates."""
        inst_id = INSTRUMENT_MAP.get(str(symbol_or_id).upper().replace("/", ""), symbol_or_id)
        notional_amount = lot_to_notional(str(symbol_or_id), amount)
        url = f"{self.base_url}/Deals/GetOvernightFinancing"
        try:
            resp = self.session.get(url, params={"instrumentId": inst_id, "amount": int(notional_amount)}, timeout=3.0)
            if resp.status_code == 200:
                return resp.json()
        except Exception as e:
            logger.error("[%s] GetOvernightFinancing error: %s", self.account_id, e)
        return None

    def open_order(self, symbol: str, direction: str, amount: float, market_rate: float, 
                   other_rate: Optional[float] = None, tp_rate: float = 0.0, sl_rate: float = 0.0) -> Dict[str, Any]:
        """
        Open a new position directly via HTTP POST.
        amount: lot size or notional quantity (for Forex pairs, 1 lot = 100,000 units of base currency)
        """
        sym_clean = symbol.upper().replace("/", "").replace(" ", "").replace("-", "").replace(".", "")
        inst_id = INSTRUMENT_MAP.get(sym_clean)
        if not inst_id:
            logger.error("[%s] OpenDeal aborted: unmapped iFOREX symbol %r", self.account_id, symbol)
            return {"Status": 0, "error": f"Unmapped iFOREX symbol: {symbol}"}
        dir_code = 1 if str(direction).upper() in ("BUY", "1", "OP_BUY") else 0
        if other_rate is None:
            other_rate = market_rate

        notional_amount = lot_to_notional(symbol, amount)

        url = f"{self.base_url}/Deals/OpenDeal"
        payload = {
            "DealType": 2,  # Spot
            "InstrumentId": inst_id,
            "Amount": int(notional_amount),
            "MarketRate": market_rate,
            "OtherRateSeen": other_rate,
            "OrderDirection": dir_code,
            "TakeProfitRate": tp_rate,
            "StopLossRate": sl_rate,
            "SecurityToken": self.security_token
        }
        
        # If auto-relogin is currently running, wait briefly (max 5s) for it to finish
        if getattr(self, "_relogin_in_progress", False):
            wait_st = time.time()
            logger.info("[%s] Auto-relogin in progress — waiting briefly before OpenDeal...", self.account_id)
            while getattr(self, "_relogin_in_progress", False) and time.time() - wait_st < 5.0:
                time.sleep(0.5)
            payload["SecurityToken"] = self.security_token

        # Pacing guard: ensure minimum 250ms between deals to prevent iFOREX WAF rate-limiting
        deal_elapsed = time.time() - getattr(self, "_last_deal_ts", 0.0)
        if deal_elapsed < 0.25:
            time.sleep(0.25 - deal_elapsed)

        headers = {"Content-Type": "application/x-www-form-urlencoded; charset=UTF-8"}
        logger.info("[%s] Submitting OpenDeal (%s %s, input=%s -> notional=%d): %s", 
                    self.account_id, symbol, direction, amount, notional_amount, payload)
        try:
            resp = self.session.post(url, data=payload, headers=headers, timeout=5.0)
            self._last_deal_ts = time.time()
            logger.info("[%s] OpenDeal response (%d): %s", self.account_id, resp.status_code, resp.text)
            if resp.status_code in (401, 403, 503) or "session has been terminated" in resp.text.lower():
                # Step 1: Fast HTTP backoff retry (1.0s) for transient WAF rate-limit bursts (avoids unnecessary browser launches)
                if resp.status_code in (403, 503):
                    logger.warning("[%s] iFOREX OpenDeal burst limit (%d) — pausing 1.0s before fast HTTP retry...", self.account_id, resp.status_code)
                    time.sleep(1.0)
                    fresh_q = self.get_quote(symbol, allow_live=True)
                    if fresh_q and fresh_q[0] > 0:
                        payload["MarketRate"] = fresh_q[1] if dir_code == 1 else fresh_q[0]
                        payload["OtherRateSeen"] = fresh_q[0] if dir_code == 1 else fresh_q[1]
                    try:
                        resp = self.session.post(url, data=payload, headers=headers, timeout=5.0)
                        self._last_deal_ts = time.time()
                        logger.info("[%s] Fast HTTP retry OpenDeal response (%d): %s", self.account_id, resp.status_code, resp.text)
                    except Exception:
                        pass

                # Step 2: In-memory HTTP token refresh if still rejected
                if resp.status_code in (401, 403, 503) or "session has been terminated" in resp.text.lower():
                    logger.warning("[%s] iFOREX session terminated on OpenDeal (%d) — attempting fast HTTP token refresh...", self.account_id, resp.status_code)
                    refreshed_token = self.refresh_security_token_http()
                    if refreshed_token:
                        logger.info("[%s] Fast HTTP token refresh succeeded (token=%s)! Retrying OpenDeal immediately...", self.account_id, refreshed_token)
                        fresh_q = self.get_quote(symbol, allow_live=True)
                        if fresh_q and fresh_q[0] > 0:
                            fresh_rate = fresh_q[1] if dir_code == 1 else fresh_q[0]
                            fresh_other = fresh_q[0] if dir_code == 1 else fresh_q[1]
                            payload["MarketRate"] = fresh_rate
                            payload["OtherRateSeen"] = fresh_other
                        payload["SecurityToken"] = refreshed_token
                        try:
                            resp = self.session.post(url, data=payload, headers=headers, timeout=5.0)
                            self._last_deal_ts = time.time()
                            logger.info("[%s] Retried OpenDeal response (%d): %s", self.account_id, resp.status_code, resp.text)
                        except Exception as retry_e:
                            return {"status": "error", "message": f"Retry failed: {retry_e}"}
                    else:
                        self.connected = False
                        logger.warning("[%s] Fast HTTP token refresh failed — initiating headless auto-login fallback...", self.account_id)
                        self._trigger_auto_relogin()
                        
                        # Wait for auto-relogin to complete (max 15s)
                        wait_st = time.time()
                        time.sleep(0.5)
                        while getattr(self, "_relogin_in_progress", False) and time.time() - wait_st < 15.0:
                            time.sleep(0.5)
                        
                        if self.connected and self.security_token:
                            logger.info("[%s] Auto-relogin succeeded! Retrying OpenDeal with fresh credentials...", self.account_id)
                            fresh_q = self.get_quote(symbol, allow_live=True)
                            if fresh_q and fresh_q[0] > 0:
                                fresh_rate = fresh_q[1] if dir_code == 1 else fresh_q[0]
                                fresh_other = fresh_q[0] if dir_code == 1 else fresh_q[1]
                                payload["MarketRate"] = fresh_rate
                                payload["OtherRateSeen"] = fresh_other
                            payload["SecurityToken"] = self.security_token
                            try:
                                resp = self.session.post(url, data=payload, headers=headers, timeout=5.0)
                                self._last_deal_ts = time.time()
                                logger.info("[%s] Retried OpenDeal response (%d): %s", self.account_id, resp.status_code, resp.text)
                            except Exception as retry_e:
                                return {"status": "error", "message": f"Retry failed: {retry_e}"}
                        else:
                            return {"status": "error", "message": "iFOREX session terminated — auto-relogin failed", "raw": resp.text}
            if resp.status_code == 200:
                self._relogin_in_progress = False
            try:
                res_json = resp.json()
                is_ok = (resp.status_code == 200 and
                         isinstance(res_json, dict) and
                         res_json.get("status") == 1 and
                         (res_json.get("itemId") or 0) > 0)
                if is_ok:
                    ticket_id = str(res_json.get("itemId"))
                    now_epoch = time.time()
                    new_order = {
                        "Ticket": ticket_id,
                        "ticket": ticket_id,
                        "Symbol": symbol,
                        "symbol": symbol,
                        "Type": "buy" if dir_code == 1 else "sell",
                        "direction": "buy" if dir_code == 1 else "sell",
                        "Lots": amount,
                        "lots": amount,
                        "Amount": notional_amount,
                        "OpenPrice": float(res_json.get("serverRate") or market_rate),
                        "open_price": float(res_json.get("serverRate") or market_rate),
                        "OpenTime": now_epoch,
                        "open_epoch": now_epoch,
                        "Profit": 0.0,
                        "comment": ""
                    }
                    with self._lock:
                        if not any(str(o.get("Ticket")) == ticket_id for o in self._open_orders):
                            self._open_orders.append(new_order)
                        self._seen_ticket_ids.add(ticket_id)
                    self._save_open_orders()
                    return {"status": "ok", "data": res_json, "raw": resp.text}
                else:
                    err_msg = res_json.get("result") if isinstance(res_json, dict) else resp.text
                    if "market is closed" in str(resp.text).lower() or "market is closed" in str(err_msg).lower():
                        self.is_market_closed = True
                        if "ea_account_info" in self.dd:
                            self.dd["ea_account_info"].setdefault(self.account_id, {})["market_closed"] = True
                    return {"status": "error", "message": str(err_msg), "data": res_json, "raw": resp.text}
            except Exception:
                return {"status": "error", "message": "Invalid JSON response", "raw": resp.text}
        except Exception as e:
            logger.error("[%s] OpenDeal exception: %s", self.account_id, e)
            return {"status": "error", "message": str(e)}

    def close_order(self, position_number: Any, spot_rate: float, fw_pips: float = 0.0) -> Dict[str, Any]:
        """
        Close an active deal directly via HTTP POST.
        position_number: Deal position ticket ID
        spot_rate: Current closing market rate
        """
        # If auto-relogin is currently running, wait briefly (max 5s) for it to finish
        if getattr(self, "_relogin_in_progress", False):
            wait_st = time.time()
            logger.info("[%s] Auto-relogin in progress — waiting briefly before CloseDeals...", self.account_id)
            while getattr(self, "_relogin_in_progress", False) and time.time() - wait_st < 5.0:
                time.sleep(0.5)

        # Pacing guard: ensure minimum 250ms between deals to prevent iFOREX WAF rate-limiting
        deal_elapsed = time.time() - getattr(self, "_last_deal_ts", 0.0)
        if deal_elapsed < 0.25:
            time.sleep(0.25 - deal_elapsed)

        url = f"{self.base_url}/Deals/CloseDeals"
        positions_str = f"{position_number}#{spot_rate}#{fw_pips}"
        payload = {
            "positions": positions_str,
            "SecurityToken": self.security_token
        }
        headers = {"Content-Type": "application/x-www-form-urlencoded; charset=UTF-8"}
        logger.info("[%s] Submitting CloseDeals: %s", self.account_id, payload)
        try:
            resp = self.session.post(url, data=payload, headers=headers, timeout=5.0)
            self._last_deal_ts = time.time()
            logger.info("[%s] CloseDeals response (%d): %s", self.account_id, resp.status_code, resp.text)
            if resp.status_code in (401, 403, 503) or "session has been terminated" in resp.text.lower():
                # Step 1: Fast HTTP backoff retry (1.0s) for transient WAF rate-limit bursts
                if resp.status_code in (403, 503):
                    logger.warning("[%s] iFOREX CloseDeals burst limit (%d) — pausing 1.0s before fast HTTP retry...", self.account_id, resp.status_code)
                    time.sleep(1.0)
                    try:
                        resp = self.session.post(url, data=payload, headers=headers, timeout=5.0)
                        self._last_deal_ts = time.time()
                        logger.info("[%s] Fast HTTP retry CloseDeals response (%d): %s", self.account_id, resp.status_code, resp.text)
                    except Exception:
                        pass

                # Step 2: In-memory HTTP token refresh if still rejected
                if resp.status_code in (401, 403, 503) or "session has been terminated" in resp.text.lower():
                    logger.warning("[%s] iFOREX session terminated on CloseDeals (%d) — attempting fast HTTP token refresh...", self.account_id, resp.status_code)
                    refreshed_token = self.refresh_security_token_http()
                    if refreshed_token:
                        logger.info("[%s] Fast HTTP token refresh succeeded (token=%s)! Retrying CloseDeals immediately...", self.account_id, refreshed_token)
                        payload["SecurityToken"] = refreshed_token
                        try:
                            resp = self.session.post(url, data=payload, headers=headers, timeout=5.0)
                            self._last_deal_ts = time.time()
                            logger.info("[%s] Retried CloseDeals response (%d): %s", self.account_id, resp.status_code, resp.text)
                        except Exception as retry_e:
                            return {"status": "error", "message": f"Retry failed: {retry_e}"}
                    else:
                        self.connected = False
                        logger.warning("[%s] Fast HTTP token refresh failed — initiating headless auto-login fallback...", self.account_id)
                        self._trigger_auto_relogin()
                        
                        # Wait for auto-relogin to complete (max 15s)
                        wait_st = time.time()
                        time.sleep(0.5)
                        while getattr(self, "_relogin_in_progress", False) and time.time() - wait_st < 15.0:
                            time.sleep(0.5)
                        
                        if self.connected and self.security_token:
                            logger.info("[%s] Auto-relogin succeeded! Retrying CloseDeals with fresh credentials...", self.account_id)
                            payload["SecurityToken"] = self.security_token
                            try:
                                resp = self.session.post(url, data=payload, headers=headers, timeout=5.0)
                                self._last_deal_ts = time.time()
                                logger.info("[%s] Retried CloseDeals response (%d): %s", self.account_id, resp.status_code, resp.text)
                            except Exception as retry_e:
                                return {"status": "error", "message": f"Retry failed: {retry_e}"}
                        else:
                            return {"status": "error", "message": "iFOREX session terminated — auto-relogin failed", "raw": resp.text}
            if resp.status_code == 200:
                self._relogin_in_progress = False
            try:
                res_json = resp.json()
                iforex_ok = resp.status_code == 200
                if iforex_ok and isinstance(res_json, list) and len(res_json) > 0:
                    item = res_json[0] if isinstance(res_json[0], dict) else {}
                    item_status = item.get("status")
                    item_result = str(item.get("result", ""))
                    if item_result == "OrderError8":
                        logger.info("[%s] CloseDeals ticket %s was already closed on broker (OrderError8) — treating as closed",
                                    self.account_id, position_number)
                        with self._lock:
                            self._open_orders = [o for o in self._open_orders if str(o.get("Ticket")) != str(position_number)]
                        self._save_open_orders()
                        return {"status": "ok", "already_closed": True, "data": res_json, "raw": resp.text}
                    if item_status == 0 or item_result.startswith("OrderError"):
                        logger.warning("[%s] CloseDeals returned iFOREX error: status=%s result=%s (ticket=%s)",
                                        self.account_id, item_status, item_result, position_number)
                        return {"status": "error", "data": res_json, "raw": resp.text,
                                "iforex_error": item_result}
                if iforex_ok:
                    with self._lock:
                        self._open_orders = [o for o in self._open_orders if str(o.get("Ticket")) != str(position_number)]
                    self._save_open_orders()
                return {"status": "ok" if iforex_ok else "error", "data": res_json, "raw": resp.text}
            except Exception:
                if resp.status_code == 200:
                    with self._lock:
                        self._open_orders = [o for o in self._open_orders if str(o.get("Ticket")) != str(position_number)]
                    self._save_open_orders()
                return {"status": "ok" if resp.status_code == 200 else "error", "raw": resp.text}
        except Exception as e:
            logger.error("[%s] CloseDeals exception: %s", self.account_id, e)
            return {"status": "error", "message": str(e)}

    def _get_open_orders(self) -> List[Dict[str, Any]]:
        """Return list of open orders in standard dictionary format."""
        with self._lock:
            return list(self._open_orders)

    def get_positions_for_import(self, pair_filter: str = "", comment_filter: str = "") -> List[Dict[str, Any]]:
        """
        Get open positions in import-compatible format for TradeDashboardPY.
        Matches MTDirectManager and FixAccountManager interface.
        iFOREX positions have no comments, so comment_filter is not enforced unless blank matching.
        """
        positions = []
        try:
            # 1. Check cached orders or wait briefly if background sync is actively populating
            orders = self._get_open_orders()
            if not orders:
                for _ in range(12):
                    time.sleep(0.5)
                    orders = self._get_open_orders()
                    if orders:
                        break
            # 2. If still empty, attempt direct fetch
            if not orders:
                try:
                    from iforex_auto_login import fetch_active_deals_and_summary
                    deals, summary = fetch_active_deals_and_summary(timeout_sec=20)
                    if deals is not None:
                        with self._lock:
                            self._open_orders = deals
                            if summary:
                                self._account_summary = summary
                                if summary.get("account_currency"):
                                    self.config.setdefault("account_currency", summary["account_currency"])
                        orders = deals
                except Exception as fe:
                    logger.warning("[%s] On-demand position fetch in get_positions_for_import: %s", self.account_id, fe)

            def _clean(s):
                return str(s or "").upper().replace("/", "").replace(".", "").replace(" ", "").replace("-", "")

            clean_pair = _clean(pair_filter)

            for o in orders:
                sym = str(o.get("Symbol") or o.get("symbol") or "").upper()
                clean_sym = _clean(sym)
                if clean_pair and not (clean_sym.startswith(clean_pair) or clean_pair.startswith(clean_sym)):
                    continue

                t = str(o.get("Ticket") or o.get("ticket") or "")
                direction = str(o.get("Type") or o.get("direction") or "buy").lower()
                side = "buy" if direction in ("buy", "1", "op_buy") else "sell"
                lots = float(o.get("Lots") or o.get("lots") or 0.01)
                open_price = float(o.get("OpenPrice") or o.get("open_price") or 0.0)
                open_time = str(o.get("OpenTime") or o.get("open_time") or "")
                open_epoch = o.get("open_epoch")
                if open_epoch is None and open_time:
                    open_epoch = _parse_iforex_epoch(open_time)
                if open_epoch is not None and not o.get("open_epoch"):
                    o["open_epoch"] = open_epoch

                positions.append({
                    "ticket": t,
                    "symbol": sym,
                    "lots": lots,
                    "side": side,
                    "comment": "",
                    "open_price": open_price,
                    "open_time": open_time,
                    "open_epoch": open_epoch,
                })
            logger.info("[%s] Import: found %d positions (pair=%s)", self.account_id, len(positions), pair_filter)
        except Exception as e:
            logger.error("[%s] get_positions_for_import error: %s", self.account_id, e)
        return positions

    def _sync_closed_positions_http(self) -> bool:
        """
        Pure HTTP sync of closed positions:
        Queries /webpl4/api/closeddeals/LoadOrderedClosedDealSummary (< 200ms).
        If any currently tracked open ticket appears in the broker's closed deals list,
        it means it was closed on broker (via iFOREX UI, mobile app, TP/SL, or margin stop).
        We remove it from _open_orders and persist immediately.
        Returns True if any position was removed, False otherwise.
        """
        if not self.connected and (time.time() - self._last_401_ts) < 15:
            return False
        try:
            url = f"{self.base_url}/api/closeddeals/LoadOrderedClosedDealSummary"
            resp = self.session.get(url, params={"page": 1, "pageSize": 50}, timeout=4.0)
            if resp.status_code == 200:
                data = resp.json()
                if data.get("status") == "Success":
                    closed_summary = data.get("closedDealSummary", [])
                    closed_tickets = set()
                    for row in closed_summary:
                        if len(row) > 1 and row[1]:
                            closed_tickets.add(str(row[1]))
                    
                    with self._lock:
                        if not self._open_orders:
                            return False
                        prev_tickets = {str(o.get("Ticket") or o.get("ticket")) for o in self._open_orders if o.get("Ticket") or o.get("ticket")}
                        closed_found = prev_tickets.intersection(closed_tickets)
                        if closed_found:
                            logger.info("[%s] Pure HTTP Sync: Detected %d position(s) closed externally on iFOREX: %s",
                                        self.account_id, len(closed_found), closed_found)
                            self._open_orders = [
                                o for o in self._open_orders 
                                if str(o.get("Ticket") or o.get("ticket")) not in closed_found
                            ]
                            self._save_open_orders()
                            return True
            elif resp.status_code in (401, 403, 503):
                self.refresh_security_token_http()
        except Exception as e:
            logger.debug("[%s] HTTP closed deals sync error: %s", self.account_id, e)
        return False

    def _sync_account_balance_http(self):
        """Query latest balance from /webpl4/api/accountingactions/GetData.

        actions[0][9] is the running balance *after the last accounting entry*.
        This reflects all deposits, withdrawals, and closed-trade P/L — exactly
        the figure that should be used as the account balance.  We poll this
        every cycle so that deposits/withdrawals are picked up without needing
        a browser re-scrape.
        """
        if not self.connected and (time.time() - self._last_401_ts) < 15:
            return
        try:
            url = f"{self.base_url}/api/accountingactions/GetData"
            resp = self.session.get(url, params={"page": 1, "pageSize": 1}, timeout=4.0)
            if resp.status_code == 200:
                data = resp.json()
                actions = data.get("actions", [])
                if actions and len(actions[0]) >= 10:
                    bal_str = str(actions[0][9]).replace(",", "")
                    bal = float(bal_str)
                    if bal > 0:
                        old_bal = self._account_summary.get("balance", 0.0)
                        self._account_summary["balance"] = bal
                        if old_bal > 0 and abs(bal - old_bal) > 0.01:
                            logger.info("[%s] Balance updated via HTTP: %.2f -> %.2f (delta: %+.2f)",
                                        self.account_id, old_bal, bal, bal - old_bal)
        except Exception:
            pass

    @staticmethod
    def _parse_iforex_num(val: Any, default: float = 0.0) -> float:
        """Parse an iFOREX formatted number string (e.g. '84,923.00', '-560.84') to float."""
        if val is None or val == "":
            return default
        try:
            return float(str(val).replace(",", "").strip())
        except (ValueError, TypeError):
            return default

    @staticmethod
    def _format_utc_mt_time(epoch: Optional[float], fallback: str = "") -> str:
        """Format a UTC epoch as 'YYYY.MM.DD HH:MM:SS' for consistent statement/history sorting."""
        if epoch is None:
            return fallback
        try:
            return datetime.fromtimestamp(float(epoch), tz=timezone.utc).strftime("%Y.%m.%d %H:%M:%S")
        except Exception:
            return fallback

    def _http_get_json_with_refresh(self, url: str, params: Optional[Dict[str, Any]] = None,
                                    timeout: float = 10.0) -> Optional[Dict[str, Any]]:
        """Perform an authenticated GET expecting JSON, refreshing security token once on 401/403."""
        for attempt in range(2):
            resp = self.session.get(url, params=params, timeout=timeout)
            if resp.status_code == 200:
                if "login" in str(resp.url).lower():
                    return None
                try:
                    data = resp.json()
                except Exception:
                    return None
                if isinstance(data, dict):
                    return data
                return None
            if resp.status_code in (401, 403, 503) and attempt == 0:
                if self.refresh_security_token_http():
                    continue
                break
            break
        return None

    def get_deal_history(self, from_ts: float, to_ts: float, fee_keywords=None,
                         exclude_balance: bool = True, comment_filters=None,
                         timeout: float = 15.0, **kwargs) -> Optional[Dict[str, Any]]:
        """Retrieve closed deal and accounting history from iFOREX WebPL4 and compute PnL totals.

        Queries:
          - GET /api/closeddeals/LoadOrderedClosedDealSummary (newest-first closed trades)
          - GET /api/accountingactions/GetData (deposits, withdrawals, fees/financing)

        Returns:
            dict matching the connector interface:
            {pnl, swap, fees, deal_count, by_symbol, deals}, or None on failure.
        """
        if not self.connected and self._last_401_ts > 0 and (time.time() - self._last_401_ts) < 15:
            logger.warning("[%s] get_deal_history: not connected", self.account_id)
            return None

        if fee_keywords is None:
            fee_keywords = []
        f_ts = float(from_ts or 0)
        t_ts = float(to_ts) if to_ts and float(to_ts) > 0 else time.time()

        if comment_filters:
            logger.info("[%s] iFOREX get_deal_history: ignoring comment_filters=%s (iFOREX does not store trade comments)",
                        self.account_id, comment_filters)

        total_pnl = 0.0
        total_swap = 0.0
        total_fees = 0.0
        total_balance_ops = 0.0
        deal_count = 0
        by_symbol: Dict[str, Dict[str, Any]] = {}
        deals_list: List[Dict[str, Any]] = []
        seen_tickets = set()

        # ── 1. Fetch closed trades from LoadOrderedClosedDealSummary ─────────
        closed_url = f"{self.base_url}/api/closeddeals/LoadOrderedClosedDealSummary"
        page = 1
        page_size = 100
        fetched_total = 0

        try:
            while page <= 100:
                data = self._http_get_json_with_refresh(
                    closed_url, params={"page": page, "pageSize": page_size}, timeout=timeout
                )
                if not data or data.get("status") != "Success":
                    if page == 1:
                        logger.warning("[%s] get_deal_history: LoadOrderedClosedDealSummary failed or returned invalid status: %s",
                                       self.account_id, data.get("status") if isinstance(data, dict) else None)
                        return None
                    break

                rows = data.get("closedDealSummary") or []
                total_items = int(data.get("totalItems") or 0)
                if not rows:
                    break

                fetched_total += len(rows)
                page_epochs = []

                for row in rows:
                    if not isinstance(row, (list, tuple)) or len(row) < 18:
                        continue

                    ticket = str(row[1] or row[0] or "").strip()
                    if not ticket or ticket in seen_tickets:
                        continue
                    seen_tickets.add(ticket)

                    close_raw = str(row[8] or "").strip() if len(row) > 8 else ""
                    close_epoch = _parse_iforex_epoch(close_raw)
                    if close_epoch is not None:
                        page_epochs.append(close_epoch)
                        if close_epoch < f_ts or close_epoch > t_ts:
                            continue

                    open_raw = str(row[20] or "").strip() if len(row) > 20 else ""
                    open_epoch = _parse_iforex_epoch(open_raw)

                    inst_id = row[2] if len(row) > 2 else None
                    raw_sym = str(row[10] or "").strip() if len(row) > 10 else ""
                    if not raw_sym and inst_id is not None:
                        try:
                            raw_sym = REVERSE_INSTRUMENT_MAP.get(int(inst_id), "")
                        except (ValueError, TypeError):
                            raw_sym = ""
                    sym = raw_sym.upper().replace("/", "").replace(" ", "").strip()

                    amount_val = self._parse_iforex_num(row[4] if len(row) > 4 and row[4] is not None else (row[24] if len(row) > 24 else 0))
                    lots = notional_to_lots(sym, amount_val)

                    dir_code = row[5] if len(row) > 5 else None
                    otype = "buy" if str(dir_code) == "1" else "sell"

                    open_price = self._parse_iforex_num(row[15] if len(row) > 15 else 0)
                    close_price = self._parse_iforex_num(row[16] if len(row) > 16 else 0)
                    profit = self._parse_iforex_num(row[17] if len(row) > 17 else 0)

                    total_pnl += profit
                    deal_count += 1

                    if sym:
                        entry = by_symbol.setdefault(sym, {"pnl": 0.0, "swap": 0.0, "fees": 0.0, "lots": 0.0, "count": 0})
                        entry["pnl"] += profit
                        entry["lots"] += lots
                        entry["count"] += 1

                    deals_list.append({
                        "ticket": ticket,
                        "symbol": sym,
                        "type": otype,
                        "lots": round(lots, 2),
                        "open_price": open_price,
                        "close_price": close_price,
                        "open_time": self._format_utc_mt_time(open_epoch, open_raw),
                        "close_time": self._format_utc_mt_time(close_epoch, close_raw),
                        "open_epoch": open_epoch,
                        "close_epoch": close_epoch,
                        "profit": round(profit, 2),
                        "swap": 0.0,
                        "commission": 0.0,
                        "taxes": 0.0,
                        "comment": "",
                        "sl": 0.0,
                        "tp": 0.0,
                        "is_fee": False,
                        "fee_type": "trade",
                    })

                if total_items > 0 and fetched_total >= total_items:
                    break
                if f_ts > 0 and page_epochs and max(page_epochs) < (f_ts - 86400):
                    break
                page += 1
        except Exception as e:
            logger.error("[%s] get_deal_history closed deals error: %s", self.account_id, e)
            return None

        # ── 2. Fetch non-trade fees & balance actions from accountingactions ─
        fee_kw_upper = [str(kw).upper().strip() for kw in fee_keywords if str(kw).strip()]
        for bkw in ("FEE", "STORAGE FEE", "HOLDING FEE", "OVERNIGHT", "FINANCING", "ROLLOVER", "COMMISSION", "CHARGE"):
            if bkw not in fee_kw_upper:
                fee_kw_upper.append(bkw)

        actions_url = f"{self.base_url}/api/accountingactions/GetData"
        act_page = 1
        act_fetched = 0
        seen_actions = set()
        try:
            while act_page <= 100:
                adata = self._http_get_json_with_refresh(
                    actions_url, params={"page": act_page, "pageSize": page_size}, timeout=timeout
                )
                if not adata or adata.get("status") != "Success":
                    break
                actions = adata.get("actions") or []
                act_total = int(adata.get("totalItems") or 0)
                if not actions:
                    break

                act_fetched += len(actions)
                act_epochs = []

                for act in actions:
                    if not isinstance(act, (list, tuple)) or len(act) < 8:
                        continue
                    act_id = str(act[0] or "").strip()
                    if not act_id or act_id in seen_actions:
                        continue
                    seen_actions.add(act_id)

                    type_code = act[1]
                    act_time_raw = str(act[3] or "").strip()
                    act_epoch = _parse_iforex_epoch(act_time_raw)
                    if act_epoch is not None:
                        act_epochs.append(act_epoch)
                        if act_epoch < f_ts or act_epoch > t_ts:
                            continue

                    related_ticket = str(act[6] or "0").strip()
                    # type_code == 3 (or non-zero related trade ticket) represents closed-deal PnL
                    # already accounted for in closedDealSummary above.
                    if str(type_code) == "3" or (related_ticket and related_ticket != "0"):
                        continue

                    credit = self._parse_iforex_num(act[4])
                    debit = self._parse_iforex_num(act[5])
                    net_amt = round(credit - debit, 2)
                    comment = str(act[7] or "").strip()
                    comment_upper = comment.upper()

                    is_transfer = (str(type_code) in ("1", "2") or
                                   any(tk in comment_upper for tk in (
                                       "WIRE TRANSFER", "DEPOSIT", "WITHDRAW",
                                       "BANK", "CARD", "TRANSFER", "BONUS", "ADJUSTMENT"
                                   )))
                    is_fee = (not is_transfer) and any(kw in comment_upper for kw in fee_kw_upper)

                    fmt_time = self._format_utc_mt_time(act_epoch, act_time_raw)
                    if is_fee:
                        total_fees += net_amt
                        deal_count += 1
                        deals_list.append({
                            "ticket": act_id,
                            "symbol": "FEES",
                            "type": "fee",
                            "lots": 0.0,
                            "open_price": 0.0,
                            "close_price": 0.0,
                            "open_time": fmt_time,
                            "close_time": fmt_time,
                            "open_epoch": act_epoch,
                            "close_epoch": act_epoch,
                            "profit": net_amt,
                            "swap": 0.0,
                            "commission": 0.0,
                            "taxes": 0.0,
                            "comment": comment,
                            "sl": 0.0,
                            "tp": 0.0,
                            "is_fee": True,
                            "fee_type": "fee",
                        })
                    elif not exclude_balance:
                        total_balance_ops += net_amt
                        deals_list.append({
                            "ticket": act_id,
                            "symbol": "",
                            "type": "balance",
                            "lots": 0.0,
                            "open_price": 0.0,
                            "close_price": 0.0,
                            "open_time": fmt_time,
                            "close_time": fmt_time,
                            "open_epoch": act_epoch,
                            "close_epoch": act_epoch,
                            "profit": net_amt,
                            "swap": 0.0,
                            "commission": 0.0,
                            "taxes": 0.0,
                            "comment": comment,
                            "sl": 0.0,
                            "tp": 0.0,
                            "is_fee": False,
                            "fee_type": "balance",
                        })

                if act_total > 0 and act_fetched >= act_total:
                    break
                if f_ts > 0 and act_epochs and max(act_epochs) < (f_ts - 86400):
                    break
                act_page += 1
        except Exception as e:
            logger.warning("[%s] get_deal_history accountingactions warning (non-fatal): %s", self.account_id, e)

        by_symbol_final = {}
        for sym, v in by_symbol.items():
            hedge_lots = round(v["lots"] / 2.0, 2)
            sym_net = round(v["pnl"] + v.get("swap", 0.0) + v.get("fees", 0.0), 2)
            by_symbol_final[sym] = {
                "pnl": round(v["pnl"], 2),
                "swap": round(v.get("swap", 0.0), 2),
                "fees": round(v.get("fees", 0.0), 2),
                "count": v.get("count", 0),
                "lots": round(v["lots"], 2),
                "net_pnl": sym_net,
                "hedge_lots": hedge_lots,
                "pnl_per_lot": round(sym_net / hedge_lots, 2) if hedge_lots > 0 else 0.0,
            }

        result = {
            "pnl": round(total_pnl, 2),
            "swap": round(total_swap, 2),
            "fees": round(total_fees, 2),
            "balance_ops": round(total_balance_ops, 2),
            "deal_count": deal_count,
            "by_symbol": by_symbol_final,
            "deals": deals_list,
        }
        logger.info("[%s] iFOREX deal history: %d closed deals → pnl=%.2f swap=%.2f fees=%.2f pairs=%d",
                    self.account_id, deal_count, result["pnl"], result["swap"], result["fees"], len(by_symbol_final))
        return result

    def _update_ea_account_info(self, active_pairs: Optional[set] = None):
        """Update ea_account_info with current positions, balance, equity, and quotes."""
        if "ea_account_info" not in self.dd:
            return

        now_utc = datetime.now(timezone.utc)
        is_weekend = (now_utc.weekday() == 4 and now_utc.hour >= 20) or (now_utc.weekday() == 5) or (now_utc.weekday() == 6 and now_utc.hour < 21)
        if is_weekend:
            self.is_market_closed = True
            self._market_closed_by_weekend = True
        elif getattr(self, '_market_closed_by_weekend', False):
            self.is_market_closed = False
            self._market_closed_by_weekend = False

        info = self.dd["ea_account_info"].setdefault(self.account_id, {})
        info["conn_type"] = "iforex_direct"
        info["account_number"] = self.account_number
        info["connected"] = self.connected
        info["market_closed"] = self.is_market_closed
        acct_cur = self.config.get("account_currency") or getattr(self, "_account_summary", {}).get("account_currency")
        if acct_cur:
            info["account_currency"] = acct_cur

        # Margin & Balance
        summ = getattr(self, "_account_summary", {})
        bal = summ.get("balance", 0.0)
        if bal <= 0:
            bal = float(self.config.get("balance", 0.0))
        info["balance"] = bal

        # Positions tracking
        orders = self._get_open_orders()
        tickets = [o.get("Ticket") or o.get("ticket") for o in orders if o.get("Ticket") or o.get("ticket")]
        info["open_tickets"] = tickets
        info["positions"] = len(tickets)
        info["pos_details"] = orders

        # Calculate lots & floating P/L
        _lbi = {}
        tot_lots = 0.0
        tot_open_pl = 0.0
        for o in orders:
            sym = o.get("Symbol") or o.get("symbol") or "Unknown"
            lots = o.get("Lots") or o.get("lots")
            if lots is None or lots == 0.0:
                amt = float(o.get("Amount") or o.get("amount") or 0.0)
                lots = notional_to_lots(sym, amt)
            if sym not in _lbi:
                _lbi[sym] = {"buy": 0.0, "sell": 0.0}
            direction = str(o.get("Type") or o.get("direction") or "").lower()
            if direction in ("buy", "0", "op_buy"):
                _lbi[sym]["buy"] = round(_lbi[sym]["buy"] + lots, 2)
                tot_lots += lots
            else:
                _lbi[sym]["sell"] = round(_lbi[sym]["sell"] + lots, 2)
                tot_lots -= lots
            
            # Estimate open profit from cached quote with currency conversion to account currency
            q = self.get_quote(sym, allow_live=False)
            _, quote_c = parse_symbol_currencies(sym)
            amt_units = lot_to_notional(sym, lots)

            if q and (o.get("OpenPrice") or o.get("open_price")):
                op = float(o.get("OpenPrice") or o.get("open_price"))
                cur_p = q[0] if direction in ("buy", "0", "op_buy") else q[1]
                if direction in ("buy", "0", "op_buy"):
                    pnl_quote = (cur_p - op) * amt_units
                else:
                    pnl_quote = (op - cur_p) * amt_units
                pnl_acct = self.convert_pnl_to_account_currency(
                    pnl_quote, quote_c, pair_symbol=sym, pair_price=cur_p
                )
                o["Profit"] = round(pnl_acct, 2)
                o["profit"] = round(pnl_acct, 2)
                tot_open_pl += pnl_acct
            else:
                # Quote temporarily not cached; use last known profit (with sanity heal if in JPY)
                p = float(o.get("Profit") or o.get("profit") or 0.0)
                op = float(o.get("OpenPrice") or o.get("open_price") or 0.0)
                if quote_c == "JPY" and op > 50 and abs(p) > 100:
                    p = round(p / op, 2)
                    o["Profit"] = p
                    o["profit"] = p
                tot_open_pl += p

        info["lots_by_instrument"] = _lbi
        info["total_lots"] = round(tot_lots, 2)
        info["profit"] = round(tot_open_pl, 2)
        # Always compute equity from the continuously-updated HTTP balance +
        # calculated floating P/L.  The one-time browser-scraped equity goes stale
        # immediately after login (deposits, withdrawals, P/L changes all invalidate it).
        info["equity"] = round(bal + tot_open_pl, 2)
        pos_details = []
        oldest_epoch = None
        sym_epochs = {}  # sym -> {"oldest_epoch": float, "count": int}
        now_ts_calc = time.time()
        for o in orders:
            ticket = o.get("Ticket") or o.get("ticket")
            if not ticket:
                continue
            t_str = str(ticket)
            open_t_str = str(o.get("OpenTime") or o.get("open_time") or "")
            oe = o.get("open_epoch")
            if oe is None and open_t_str:
                oe = _parse_iforex_epoch(open_t_str)
                if oe is not None:
                    o["open_epoch"] = oe
            if oe is not None:
                if oldest_epoch is None or oe < oldest_epoch:
                    oldest_epoch = oe
                s_name = (o.get("Symbol") or o.get("symbol") or "EURUSD").strip().upper().replace("/", "").replace(" ", "")
                if s_name:
                    pos_age = max(0, int((now_ts_calc - oe) / 86400))
                    if s_name not in sym_epochs:
                        sym_epochs[s_name] = {"oldest_epoch": oe, "count": 1, "age_counts": {pos_age: 1}}
                    else:
                        sym_epochs[s_name]["count"] += 1
                        if oe < sym_epochs[s_name]["oldest_epoch"]:
                            sym_epochs[s_name]["oldest_epoch"] = oe
                        sym_epochs[s_name]["age_counts"][pos_age] = sym_epochs[s_name]["age_counts"].get(pos_age, 0) + 1

            pos_details.append({
                "ticket": t_str,
                "symbol": o.get("Symbol") or o.get("symbol") or "EURUSD",
                "type": str(o.get("Type") or o.get("direction") or "buy"),
                "lots": float(o.get("Lots") or o.get("lots") or 0.01),
                "open_price": float(o.get("OpenPrice") or o.get("open_price") or 0.0),
                "profit": float(o.get("Profit") or o.get("profit") or 0.0),
                "open_epoch": oe,
                "open_time": open_t_str
            })
        info["position_details"] = pos_details
        if oldest_epoch is not None:
            info["oldest_position_epoch"] = oldest_epoch
            # Approximate rollover days until _enrich_age refines with exact day schedule
            info["oldest_position_age"] = max(0, int((now_ts_calc - oldest_epoch) / 86400))
        else:
            info.pop("oldest_position_epoch", None)
            info.pop("oldest_position_age", None)

        if sym_epochs:
            age_by_sym = {}
            for s_name, s_data in sym_epochs.items():
                old_ep = s_data.get("oldest_epoch")
                s_age = max(0, int((now_ts_calc - old_ep) / 86400)) if old_ep is not None else 0
                raw_counts = s_data.get("age_counts", {})
                if not raw_counts and s_data.get("count", 0) > 0:
                    raw_counts = {s_age: s_data["count"]}
                age_counts_dict = {str(k): v for k, v in raw_counts.items()}
                ages_list = sorted(
                    [{"age": k, "count": v} for k, v in raw_counts.items()],
                    key=lambda x: x["age"],
                    reverse=True
                )
                age_by_sym[s_name] = {
                    "age": s_age,
                    "count": s_data["count"],
                    "age_counts": age_counts_dict,
                    "ages": ages_list
                }
            info["position_age_by_symbol"] = age_by_sym
        else:
            info.pop("position_age_by_symbol", None)

        info.setdefault("leverage", int(self.config.get("leverage", 400)))

        # Margin: prefer live value from browser-scraped account summary (accSummaryUsedMargin),
        # then fall back to a leverage-based estimate from total notional exposure.
        summ_margin = summ.get("margin")
        if summ_margin is not None and float(summ_margin) > 0:
            info["margin"] = round(float(summ_margin), 2)
        elif info.get("margin", 0.0) == 0.0 and abs(tot_lots) > 0:
            # Estimate: (abs_lots × 100,000) / leverage  (assumes forex; conservative for non-forex)
            leverage = info.get("leverage") or int(self.config.get("leverage", 400))
            if leverage > 0:
                estimated_margin = (abs(tot_lots) * 100000.0) / leverage
                info["margin"] = round(estimated_margin, 2)
        info["free_margin"] = round(info["equity"] - info.get("margin", 0.0), 2)

        # Update spread / bid / ask in info if active_pairs provided
        if active_pairs:
            syms_dict = info.setdefault("symbols", {})
            for pair in active_pairs:
                q = self.get_quote(pair, allow_live=False)
                if q:
                    pip_mult = 1000.0 if "JPY" in pair.upper() else 100000.0
                    spread_pts = round((q[1] - q[0]) * pip_mult, 1)
                    sym_clean = pair.upper().replace("/", "").replace(" ", "")
                    syms_dict[pair] = {"bid": q[0], "ask": q[1], "spread": spread_pts}
                    syms_dict[sym_clean] = {"bid": q[0], "ask": q[1], "spread": spread_pts}
                    if "symbol" not in info or info.get("symbol") == pair or not info.get("bid"):
                        info["bid"] = q[0]
                        info["ask"] = q[1]
                        info["spread"] = spread_pts
                        info["symbol"] = pair

        now_ts = time.time()
        info["last_update"] = now_ts
        if "ea_heartbeats" in self.dd:
            self.dd["ea_heartbeats"][self.account_id] = now_ts

    def _poll_loop(self):
        """Periodic background poll for account data & heartbeats."""
        while self._running:
            try:
                # 1. Update Heartbeat
                if "ea_heartbeats" in self.dd:
                    self.dd["ea_heartbeats"][self.account_id] = time.time()

                # 2. Query EUR/USD margin to check connection & maintain session keep-alive
                self.get_deal_margin_details(3631)

                # 3. Synchronize closed positions and balance via pure HTTP
                self._sync_closed_positions_http()
                self._sync_account_balance_http()

                # (Open position sync runs in _browser_position_sync_loop every 5 min)

                # 4. Poll active symbols from sessions for live quotes (non-blocking for dashboard lock)
                sessions = self.dd.get("sessions", {})
                active_pairs = set()
                for sess in sessions.values():
                    sides = sess.get("sides", {})
                    if self.account_id in sides:
                        pair = (sides[self.account_id].get("pair") or sess.get("pair", "")).strip()
                        if pair:
                            active_pairs.add(pair)

                # Also poll all instruments from currently open positions and their conversion pairs
                for o in self._get_open_orders():
                    p = o.get("Symbol") or o.get("symbol")
                    if p:
                        p_str = str(p).strip()
                        active_pairs.add(p_str)
                        _, qc = parse_symbol_currencies(p_str)
                        if qc and qc != "USD":
                            active_pairs.add(f"USD/{qc}")

                if not active_pairs:
                    active_pairs.add("EUR/USD")

                for pair in active_pairs:
                    self.fetch_quote_live(pair)

                # 5. Update ea_account_info dictionary
                self._update_ea_account_info(active_pairs)

            except Exception as e:
                logger.debug("[%s] Poll loop error: %s", self.account_id, e)
            time.sleep(2.0)

    def _position_sync_loop(self):
        """
        Fast Pure HTTP position reconciliation loop (runs every 1.5s).
        Continuously reconciles local open positions with broker closed deals
        via GET /webpl4/api/closeddeals/LoadOrderedClosedDealSummary (<150ms, zero browser).
        If any open position is closed externally (broker UI, mobile app, SL/TP, liquidation),
        it is immediately detected, pruned from _open_orders, and pushed to ea_account_info.
        """
        while self._running:
            try:
                changed = self._sync_closed_positions_http()
                if changed:
                    self._update_ea_account_info()
            except Exception as e:
                logger.debug("[%s] Fast HTTP position sync loop error: %s", self.account_id, e)
            time.sleep(0.8)



# ─── Account Manager ────────────────────────────────────────────────────────
class IForexAccountManager:
    def __init__(self, dashboard_data: Dict[str, Any], config_dir: str = "."):
        self.dd = dashboard_data
        self.config_dir = config_dir
        self.config_file = os.path.join(config_dir, "iforex_accounts.json")
        self.accounts: Dict[str, IForexAccount] = {}
        self._running = False
        self._cmd_thread = None
        self.load_accounts()

    def load_accounts(self):
        if not os.path.exists(self.config_file):
            return
        try:
            with open(self.config_file, "r", encoding="utf-8") as f:
                data = json.load(f)
            for acc_id, conf in data.items():
                if conf.get("enabled", True):
                    acct = IForexAccount(conf, self.dd)
                    self.accounts[acc_id] = acct
                    acct.start()
                    logger.info("Loaded iFOREX direct account: %s", acc_id)
        except Exception as e:
            logger.error("Failed loading iforex_accounts.json: %s", e)

    def get_account(self, account_id: str) -> Optional[IForexAccount]:
        return self.accounts.get(account_id)

    def save_config(self):
        """Save all active account configs to iforex_accounts.json."""
        out = {}
        for acc_id, acct in self.accounts.items():
            out[acc_id] = acct.config
        try:
            with open(self.config_file, "w", encoding="utf-8") as f:
                json.dump(out, f, indent=2)
            logger.info("Saved %d accounts to %s", len(out), self.config_file)
            return True
        except Exception as e:
            logger.error("Failed saving iforex_accounts.json: %s", e)
            return False

    def add_account(self, account_id: str, config: Dict[str, Any]) -> bool:
        """Add or update an iFOREX account and start background polling."""
        config["account_id"] = account_id
        if account_id in self.accounts:
            self.accounts[account_id].stop()
        acct = IForexAccount(config, self.dd)
        self.accounts[account_id] = acct
        acct.start()
        self.save_config()
        return True

    def remove_account(self, account_id: str) -> bool:
        """Stop and remove an iFOREX account."""
        if account_id in self.accounts:
            self.accounts[account_id].stop()
            del self.accounts[account_id]
            self.dd.get("ea_account_info", {}).pop(account_id, None)
            self.dd.get("ea_heartbeats", {}).pop(account_id, None)
            self.save_config()
            return True
        return False

    def get_positions_for_import(self, account_id: str, pair_filter: str = "", comment_filter: str = "") -> List[Dict[str, Any]]:
        """Get open positions for a specific account in import format."""
        acct = self.accounts.get(account_id)
        if acct:
            return acct.get_positions_for_import(pair_filter, comment_filter)
        return []

    def start(self):
        """Start all account poll threads and the command loop."""
        self._running = True
        self._cmd_thread = threading.Thread(
            target=self._command_loop, daemon=True, name="IForex-CmdLoop"
        )
        self._cmd_thread.start()
        logger.info("IForexAccountManager command loop started")

    def stop(self):
        """Stop the command loop and all account threads."""
        self._running = False
        for acct in self.accounts.values():
            acct.stop()

    def _command_loop(self):
        """Poll active sessions and dispatch orders for iFOREX accounts."""
        while self._running:
            try:
                had_cmd = self._process_commands()
            except Exception as e:
                logger.error("IForex command loop error: %s", e)
                had_cmd = False
            time.sleep(0.05 if had_cmd else 0.15)

    def _process_commands(self) -> bool:
        """Check each active session for iFOREX accounts that need orders sent."""
        should_issue = self.dd.get("should_issue_command")
        if not should_issue:
            return False

        had_cmd = False
        with self.dd.get("lock", threading.Lock()):
            sessions = self.dd.get("sessions", {})
            in_flight = self.dd.get("in_flight_commands", {})

            for session_id, session in list(sessions.items()):
                if session.get("status") not in ("active", "partial_close"):
                    continue

                sides = session.get("sides", {})
                action = session.get("action", "open")

                for account_id, side_info in sides.items():
                    acct = self.accounts.get(account_id)
                    if not acct or not acct.connected:
                        continue

                    # Spread gate using iFOREX native cached get_quote (non-blocking)
                    pair = (side_info.get("pair") or session.get("pair", "")).strip()
                    max_spread = side_info.get("max_spread") if side_info.get("max_spread") is not None else session.get("max_spread_points")
                    try:
                        max_spread = float(max_spread) if max_spread is not None else None
                    except (ValueError, TypeError):
                        max_spread = None

                    is_completing_fn = self.dd.get("is_completing_hedge")
                    is_completing = is_completing_fn(session, account_id) if is_completing_fn else False

                    if action in ("open", "open_limit") and max_spread is not None and pair and not is_completing:
                        q = acct.get_quote(pair, allow_live=False)
                        if q is None:
                            _gate_key = ("iforex_gate_noquote", account_id, session_id)
                            _gate_last = getattr(self, '_gate_log_ts', {})
                            if time.time() - _gate_last.get(_gate_key, 0) > 30:
                                logger.info("[%s] IFOREX SPREAD GATE: no cached quote for %s — blocking session %s",
                                            account_id, pair, session_id[:8])
                                _gate_last[_gate_key] = time.time()
                                self._gate_log_ts = _gate_last
                            continue
                        pip_mult = 1000.0 if "JPY" in pair.upper() else 100000.0
                        cur_sp = round((q[1] - q[0]) * pip_mult, 1)
                        if cur_sp > max_spread:
                            _gate_key = ("iforex_gate_highspread", account_id, session_id)
                            _gate_last = getattr(self, '_gate_log_ts', {})
                            if time.time() - _gate_last.get(_gate_key, 0) > 30:
                                logger.info("[%s] IFOREX SPREAD GATE: spread %.1f > max %.1f for %s — blocking session %s",
                                            account_id, cur_sp, max_spread, pair, session_id[:8])
                                _gate_last[_gate_key] = time.time()
                                self._gate_log_ts = _gate_last
                            session.setdefault("spread_rejects", {})[account_id] = \
                                session.get("spread_rejects", {}).get(account_id, 0) + 1
                            continue

                    result = should_issue(session, account_id)
                    if result is False:
                        continue

                    lot_size = side_info.get("lot_size") or session.get("lot_size", 0.01)
                    trade_side = side_info.get("action", "buy")

                    in_flight[(session_id, account_id)] = time.time()
                    had_cmd = True

                    # Execute outside the lock in a thread
                    def _exec(acct_=acct, sid_=session_id, aid_=account_id,
                               pair_=pair, ls_=lot_size, side_=trade_side,
                               sess_=session, act_=action, res_=result):
                        try:
                            report = self.dd.get("report_trade_result")
                            q2 = acct_.get_quote(pair_, allow_live=True)
                            if not q2:
                                logger.warning("[%s] iFOREX open aborted — no live quote for %s", aid_, pair_)
                                in_flight.pop((sid_, aid_), None)
                                return
                            market_rate = q2[1] if side_ == "buy" else q2[0]
                            other_rate = q2[0] if side_ == "buy" else q2[1]

                            is_cycle_close = (res_ == "cycle_close")
                            is_close_op = act_ in ("close", "rollback") or res_ in ("rollback", "cycle_close")

                            if is_close_op:
                                # Close: find the iFOREX position ticket to close
                                open_pos = acct_._get_open_orders()
                                closed = {str(f.get("ticket")) for f in sess_.get("close_fills", []) if f.get("account") == aid_ and f.get("ticket") is not None}

                                target = None
                                # 1. If cycle_close, select the specific fill at the cycle index (oldest first)
                                if is_cycle_close:
                                    progress = sess_.get("cycle_progress", {})
                                    idx = progress.get("index", 0)
                                    closed_tickets_cycle = {
                                        str(f["ticket"]) for f in sess_.get("close_fills", [])
                                        if f.get("account") == aid_ and f.get("ticket") is not None
                                    }
                                    new_cycle_tks = set(str(t) for t in progress.get("new_cycle_tickets", []))
                                    acct_fills = [
                                        f for f in sess_.get("fills", [])
                                        if f.get("account") == aid_
                                        and str(f.get("ticket")) not in closed_tickets_cycle
                                        and str(f.get("ticket")) not in new_cycle_tks
                                    ]
                                    acct_fills.sort(key=lambda f: (f.get("ts_epoch", 0) or 0, int(f.get("ticket") or 0)))

                                    # Verify against open_pos to ensure we never target ghost/already-closed tickets
                                    open_tks = {str(o.get("Ticket") or o.get("ticket")) for o in open_pos if (o.get("Ticket") or o.get("ticket"))}
                                    if open_tks:
                                        stale_fills = [f for f in acct_fills if str(f.get("ticket")) not in open_tks]
                                        if stale_fills:
                                            with self.dd.get("lock", threading.Lock()):
                                                for sf in stale_fills:
                                                    stk = sf.get("ticket")
                                                    logger.warning(
                                                        "[%s] iFOREX cycle_close: fill ticket %s not found in broker open orders (%d open) — marking externally closed without reopen",
                                                        aid_, stk, len(open_tks)
                                                    )
                                                    sess_.setdefault("close_fills", []).append({
                                                        "account": aid_,
                                                        "ticket": stk,
                                                        "price": None,
                                                        "ts": datetime.now().strftime("%Y-%m-%d %H:%M:%S"),
                                                        "ts_epoch": time.time(),
                                                        "external": True,
                                                    })
                                            acct_fills = [f for f in acct_fills if str(f.get("ticket")) in open_tks]

                                    if idx < len(acct_fills):
                                        target = {"Ticket": str(acct_fills[idx].get("ticket"))}
                                        logger.info("[%s] iFOREX cycle_close: selected ticket %s at index %d", aid_, target["Ticket"], idx)

                                # 2. If rollback specifically nominated a ticket, try that first
                                if not target:
                                    rb_specific = sess_.get("rollback_tickets", {}).get(aid_, [])
                                    if rb_specific:
                                        for rbt in rb_specific:
                                            if str(rbt) not in closed:
                                                target = {"Ticket": str(rbt)}
                                                logger.info("[%s] iFOREX rollback: using specifically queued ticket %s", aid_, rbt)
                                                break

                                # 3. Find unclosed ticket from session fills for this account (oldest first)
                                if not target:
                                    fills = sess_.get("fills", [])
                                    acct_fills = [
                                        f for f in fills
                                        if f.get("account") == aid_ and f.get("ticket") is not None and str(f.get("ticket")) not in closed
                                    ]
                                    def _ifx_fill_sort_key(f):
                                        ep = f.get("open_epoch") or f.get("ts_epoch", 0) or 0
                                        try:
                                            ep = float(ep or 0)
                                        except (ValueError, TypeError):
                                            ep = 0.0
                                        try:
                                            tk_num = int(f.get("ticket") or 0)
                                        except (ValueError, TypeError):
                                            tk_num = 0
                                        return (ep, tk_num)
                                    acct_fills.sort(key=_ifx_fill_sort_key)
                                    if acct_fills:
                                        t = acct_fills[0].get("ticket")
                                        target = {"Ticket": t}
                                        logger.info("[%s] iFOREX close: found oldest ticket %s from session fills", aid_, t)

                                # 4. Fallback: match open_orders that match the session pair and are not closed (oldest first)
                                if not target:
                                    clean_pair = pair_.upper().replace("/", "").replace(" ", "").replace("-", "")
                                    candidates = []
                                    for o in open_pos:
                                        sym = str(o.get("Symbol", "")).upper().replace("/", "").replace(" ", "").replace("-", "")
                                        ot = o.get("Ticket")
                                        if (clean_pair.startswith(sym) or sym.startswith(clean_pair)) and ot and str(ot) not in closed:
                                            candidates.append(o)
                                    candidates.sort(key=lambda o: (float(o.get("open_epoch") or o.get("OpenEpoch") or o.get("ts_epoch") or 0), int(o.get("Ticket") or o.get("ticket") or 0)))
                                    if candidates:
                                        target = candidates[0]
                                        logger.info("[%s] iFOREX close: found oldest position ticket %s from open_orders for %s", aid_, target.get("Ticket"), pair_)

                                if not target:
                                    logger.warning("[%s] iFOREX close: no open position found to close for session %s "
                                                   "(open_orders=%d, fills=%d, closed=%d)",
                                                   aid_, sid_[:8], len(open_pos),
                                                   len([f for f in sess_.get("fills", []) if f.get("account") == aid_]),
                                                   len(closed))
                                    in_flight.pop((sid_, aid_), None)
                                    return
                                ticket = target.get("Ticket")
                                close_rate = q2[0] if side_ == "buy" else q2[1]
                                logger.info("[%s] iFOREX closing position ticket=%s rate=%s (side=%s, bid=%s, ask=%s)",
                                            aid_, ticket, close_rate, side_, q2[0], q2[1])
                                close_res = acct_.close_order(ticket, close_rate)
                                status = "cycle_closed" if is_cycle_close else ("rollback_closed" if res_ == "rollback" else "closed")
                                if close_res.get("status") == "ok":
                                    if is_cycle_close and close_res.get("already_closed"):
                                        logger.warning(
                                            "[%s] iFOREX cycle_close: ticket %s was ALREADY closed on broker — skipping reopen phase to prevent position inflation",
                                            aid_, ticket
                                        )
                                        with self.dd.get("lock", threading.Lock()):
                                            sess_.setdefault("close_fills", []).append({
                                                "account": aid_,
                                                "ticket": ticket,
                                                "price": None,
                                                "ts": datetime.now().strftime("%Y-%m-%d %H:%M:%S"),
                                                "ts_epoch": time.time(),
                                                "external": True,
                                            })
                                            prog = sess_.get("cycle_progress", {})
                                            prog["phase"] = "close"
                                            prog.pop("open_dispatched", None)
                                            sess_["cycle_progress"] = prog
                                        in_flight.pop((sid_, aid_), None)
                                        return

                                    # Extract executed rate from iFOREX CloseDeals response
                                    exec_price = close_rate
                                    res_data = close_res.get("data")
                                    close_item = None
                                    if isinstance(res_data, list) and len(res_data) > 0:
                                        close_item = res_data[0]
                                    elif isinstance(res_data, dict):
                                        close_item = res_data.get("Result") or res_data
                                    if isinstance(close_item, dict):
                                        sr = close_item.get("serverRate") or close_item.get("rateCalc")
                                        if sr:
                                            try:
                                                exec_price = float(str(sr).replace(",", ""))
                                            except Exception:
                                                pass

                                    # Report close FIRST so cycle_progress.phase flips to "open"
                                    # before ea_account_info["open_tickets"] drops below the paired count.
                                    if report:
                                        report({"session_id": sid_, "account": aid_, "status": status,
                                                "ticket": str(ticket), "fill_price": exec_price,
                                                "quote_price": market_rate, "lots": ls_,
                                                "already_closed": close_res.get("already_closed", False)})

                                    # Remove from _open_orders and ea_account_info immediately
                                    with acct_._lock:
                                        acct_._open_orders = [o for o in acct_._open_orders if str(o.get("Ticket")) != str(ticket)]
                                        if "ea_account_info" in acct_.dd:
                                            info = acct_.dd["ea_account_info"].setdefault(aid_, {})
                                            tks = [str(t) for t in (info.get("open_tickets") or []) if str(t) != str(ticket)]
                                            info["open_tickets"] = tks
                                            info["positions"] = len(tks)
                                            info["position_details"] = [p for p in (info.get("position_details") or []) if str(p.get("ticket")) != str(ticket)]
                                            info["pos_details"] = [o for o in (info.get("pos_details") or []) if str(o.get("Ticket") or o.get("ticket")) != str(ticket)]
                                            info["last_update"] = time.time()
                                    acct_._save_open_orders()
                                else:
                                    logger.error("[%s] iFOREX close_order failed: %s", aid_, close_res)
                                    if report:
                                        report({"session_id": sid_, "account": aid_, "status": "error",
                                                "detail": str(close_res.get("raw", close_res)), "ticket": str(ticket)})
                                    in_flight.pop((sid_, aid_), None)
                            else:
                                if act_.startswith("cycle_"):
                                    progress = sess_.get("cycle_progress", {})
                                    last_lots = progress.get("last_closed_lots")
                                    if last_lots:
                                        try:
                                            ls_ = float(last_lots)
                                        except (ValueError, TypeError):
                                            pass
                                open_res = acct_.open_order(pair_, side_, ls_, market_rate, other_rate=other_rate)
                                if open_res.get("status") == "ok":
                                    data = open_res.get("data", {})
                                    res_inner = data
                                    if isinstance(data, list) and len(data) > 0:
                                        res_inner = data[0]
                                    elif isinstance(data, dict):
                                        res_inner = data.get("Result") or data

                                    # itemId is the iFOREX position number needed for CloseDeals
                                    ticket = res_inner.get("itemId") or res_inner.get("DealId") or res_inner.get("Id") or res_inner.get("PositionId")
                                    if not ticket:
                                        logger.error("[%s] iFOREX OpenDeal response missing valid ticket: %s", aid_, open_res)
                                        in_flight.pop((sid_, aid_), None)
                                        if report:
                                            report({"session_id": sid_, "account": aid_, "status": "error",
                                                    "detail": f"Missing ticket in response: {res_inner}", "ticket": None})
                                        return

                                    # Extract executed rate from iFOREX OpenDeal response
                                    exec_price = market_rate
                                    sr = res_inner.get("serverRate") or res_inner.get("rateCalc")
                                    if sr:
                                        try:
                                            exec_price = float(str(sr).replace(",", ""))
                                        except Exception:
                                            pass

                                    logger.info("[%s] iFOREX order filled: ticket=%s pair=%s side=%s lots=%s quoted=%s exec=%s",
                                                aid_, ticket, pair_, side_, ls_, market_rate, exec_price)
                                    # Track in _open_orders for close lookups and update ea_account_info immediately
                                    with acct_._lock:
                                        now_fill_epoch = time.time()
                                        new_order_entry = {
                                            "Ticket": str(ticket), "Symbol": pair_,
                                            "Type": side_, "Lots": ls_,
                                            "OpenPrice": exec_price, "OpenTime": now_fill_epoch,
                                            "open_epoch": now_fill_epoch
                                        }
                                        if not any(str(o.get("Ticket")) == str(ticket) for o in acct_._open_orders):
                                            acct_._open_orders.append(new_order_entry)
                                        if "ea_account_info" in acct_.dd:
                                            info = acct_.dd["ea_account_info"].setdefault(aid_, {})
                                            tks = [str(t) for t in (info.get("open_tickets") or [])]
                                            if str(ticket) not in tks:
                                                tks.append(str(ticket))
                                                info["open_tickets"] = tks
                                                info["positions"] = len(tks)
                                                pos_list = list(info.get("position_details") or [])
                                                pos_list.append({
                                                    "ticket": str(ticket),
                                                    "symbol": pair_,
                                                    "type": side_,
                                                    "lots": ls_,
                                                    "open_price": exec_price,
                                                    "profit": 0.0,
                                                    "open_epoch": now_fill_epoch,
                                                    "open_time": datetime.fromtimestamp(now_fill_epoch, tz=timezone.utc).strftime("%Y-%m-%d %H:%M:%S")
                                                })
                                                info["position_details"] = pos_list
                                                raw_list = list(info.get("pos_details") or [])
                                                if not any(str(o.get("Ticket") or o.get("ticket")) == str(ticket) for o in raw_list):
                                                    raw_list.append(new_order_entry)
                                                    info["pos_details"] = raw_list
                                            info["last_update"] = now_fill_epoch
                                    acct_._save_open_orders()

                                    pip_mult = 1000.0 if "JPY" in pair_.upper() else 100000.0
                                    spread = round((q2[1] - q2[0]) * pip_mult, 1) if (q2 and len(q2) >= 2) else 0

                                    if report:
                                        report({"session_id": sid_, "account": aid_, "status": "filled",
                                                "ticket": str(ticket), "fill_price": exec_price,
                                                "quote_price": market_rate, "spread": spread, "lots": ls_})
                                else:
                                    logger.error("[%s] iFOREX open_order failed: %s", aid_, open_res)
                                    in_flight.pop((sid_, aid_), None)
                                    if report:
                                        report({"session_id": sid_, "account": aid_, "status": "error",
                                                "detail": str(open_res.get("raw", open_res)), "ticket": None})
                        except Exception as ex:
                            logger.error("[%s] iFOREX _exec error: %s", aid_, ex)
                            in_flight.pop((sid_, aid_), None)

                    threading.Thread(target=_exec, daemon=True,
                                     name=f"iforex-exec-{account_id[:12]}").start()

        return had_cmd

    def get_status(self) -> Dict[str, Any]:
        """Get status of all iFOREX direct accounts."""
        result = {}
        for acct_id, acct in self.accounts.items():
            info = self.dd.get("ea_account_info", {}).get(acct_id, {})
            tot_l = info.get("total_lots")
            if tot_l is None or isinstance(tot_l, dict):
                lbi = info.get("lots_by_instrument", {})
                if isinstance(lbi, dict) and lbi:
                    tot_l = round(sum((v.get("buy", 0) - v.get("sell", 0)) for v in lbi.values()), 2)
                else:
                    tot_l = 0.0
            result[acct_id] = {
                "label": acct.label,
                "group_label": acct.config.get("group_label", acct.label),
                "type": acct.conn_type,
                "connected": bool(acct.connected and acct._running),
                "account_number": acct.account_number,
                "balance": info.get("balance"),
                "equity": info.get("equity"),
                "margin": info.get("margin"),
                "margin_used": info.get("margin"),
                "free_margin": info.get("free_margin"),
                "total_pnl": info.get("profit", 0.0),
                "positions": info.get("positions", 0),
                "leverage": acct.config.get("leverage", 400),
                "total_lots": tot_l,
                "swapfree": acct.config.get("swapfree", False),
                "stop_out_level": acct.config.get("stop_out_level"),
                "alert_email": acct.config.get("alert_email"),
                "alert_telegram": acct.config.get("alert_telegram"),
                "auto_connect_start": acct.config.get("auto_connect_start", True),
                "market_closed": bool(acct.is_market_closed),
                # account_currency: manual config override, then API-detected, then fallback to denomination detection (defaults to USD)
                "account_currency": acct.config.get("account_currency") or info.get("account_currency") or getattr(acct, "_account_summary", {}).get("account_currency"),
                # Position age — only expose if cycle reminder is checked on this account
                "oldest_position_age": info.get("oldest_position_age") if bool(acct.config.get("cycle_reminder_enabled") or acct.config.get("cycle_reminder")) else None,
                "position_age_by_symbol": info.get("position_age_by_symbol") if bool(acct.config.get("cycle_reminder_enabled") or acct.config.get("cycle_reminder")) else None,
                # Cycle reminder — expose both keys
                "cycle_reminder_enabled": bool(acct.config.get("cycle_reminder_enabled") or acct.config.get("cycle_reminder")),
                "cycle_remind_days": acct.config.get("cycle_reminder_days") if bool(acct.config.get("cycle_reminder_enabled") or acct.config.get("cycle_reminder")) else None,
                "cycle_max_days": acct.config.get("cycle_max_days") if bool(acct.config.get("cycle_reminder_enabled") or acct.config.get("cycle_reminder")) else None,
                "pips_to_mc": info.get("pips_to_mc"),
            }
        return result

