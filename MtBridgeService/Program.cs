using System.Collections.Concurrent;
using System.Text.Json;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseUrls("http://localhost:5090");
builder.Logging.AddConsole();

var app = builder.Build();
var accountStore = new AccountStore(app.Logger);

// ─── Health ────────────────────────────────────────────────────────────────
app.MapGet("/api/status", () =>
{
    var statuses = accountStore.GetAllStatus();
    return Results.Ok(new { status = "ok", accounts = statuses, version = "2.2-accountinfo" });
});




// ─── Account CRUD ──────────────────────────────────────────────────────────




app.MapPost("/api/accounts", (AccountConfig cfg) =>
{
    if (string.IsNullOrWhiteSpace(cfg.Id))
        return Results.BadRequest("id is required");
    var ok = accountStore.AddAccount(cfg);
    return ok ? Results.Ok(new { added = cfg.Id }) : Results.Conflict($"Account {cfg.Id} already exists");
});

app.MapDelete("/api/accounts/{id}", (string id) =>
{
    var ok = accountStore.RemoveAccount(id);
    return ok ? Results.Ok(new { removed = id }) : Results.NotFound();
});

// ─── Connect / Disconnect ──────────────────────────────────────────────────
app.MapPost("/api/accounts/{id}/connect", async (string id) =>
{
    var (ok, err) = await accountStore.ConnectAsync(id);
    return ok ? Results.Ok(new { connected = id }) : Results.BadRequest(new { error = err });
});

app.MapPost("/api/accounts/{id}/disconnect", (string id) =>
{
    var ok = accountStore.Disconnect(id);
    return ok ? Results.Ok(new { disconnected = id }) : Results.NotFound();
});

// ─── Account Info ──────────────────────────────────────────────────────────
app.MapGet("/api/accounts/{id}/info", (string id) =>
{
    var info = accountStore.GetAccountInfo(id);
    return info != null ? Results.Ok(info) : Results.NotFound();
});

app.MapGet("/api/accounts/{id}/positions", (string id) =>
{
    var positions = accountStore.GetPositions(id);
    return positions != null ? Results.Ok(positions) : Results.NotFound();
});

app.MapGet("/api/accounts/{id}/import", (string id, string? pair, string? comment) =>
{
    var positions = accountStore.GetPositionsForImport(id, pair ?? "", comment ?? "");
    return positions != null ? Results.Ok(positions) : Results.NotFound();
});

// ─── Quotes ────────────────────────────────────────────────────────────────
app.MapGet("/api/accounts/{id}/quote/{symbol}", (string id, string symbol) =>
{
    var quote = accountStore.GetQuote(id, symbol);
    return quote != null ? Results.Ok(quote) : Results.NotFound();
});

// Subscribe: tell the bridge to start streaming quotes for a symbol.
// Python calls this from subscribe_symbol() for all strategy pairs,
// ensuring quotes are available even when there are no open positions yet.
app.MapPost("/api/accounts/{id}/subscribe/{symbol}", (string id, string symbol) =>
{
    var ok = accountStore.Subscribe(id, symbol);
    return ok ? Results.Ok(new { subscribed = symbol, account = id }) : Results.NotFound();
});

app.MapGet("/api/accounts/{id}/swaps", (string id, string? symbols) =>
{
    var syms = (symbols ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries);
    var result = accountStore.GetSwapRates(id, syms);
    return result != null ? Results.Ok(result) : Results.NotFound();
});

// ─── Trade Execution ───────────────────────────────────────────────────────
app.MapPost("/api/accounts/{id}/order", (string id, OrderRequest req) =>
{
    var result = accountStore.SendMarketOrder(id, req);
    return result != null ? Results.Ok(result) : Results.NotFound();
});

app.MapPost("/api/accounts/{id}/close", (string id, CloseRequest req) =>
{
    var result = accountStore.ClosePosition(id, req);
    return result != null ? Results.Ok(result) : Results.NotFound();
});

app.MapPost("/api/accounts/{id}/modify", (string id, ModifyRequest req) =>
{
    var result = accountStore.ModifyPosition(id, req);
    return result != null ? Results.Ok(result) : Results.NotFound();
});

// ─── Deal History ──────────────────────────────────────────────────────────
app.MapGet("/api/accounts/{id}/history", (string id, long from, long to, bool? exclude_balance, string? fee_keywords) =>
{
    var keywords = string.IsNullOrEmpty(fee_keywords)
        ? Array.Empty<string>()
        : fee_keywords.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    var result = accountStore.GetDealHistory(id, from, to, exclude_balance ?? true, keywords);
    return result != null ? Results.Ok(result) : Results.NotFound();
});

// ─── Config Persistence ────────────────────────────────────────────────────
app.MapPost("/api/config/load", (ConfigLoadRequest? req) =>
{
    var path = req?.Path ?? "mt_direct_accounts.json";
    var count = accountStore.LoadConfig(path);
    return Results.Ok(new { loaded = count, path });
});

app.MapPost("/api/config/save", (ConfigSaveRequest? req) =>
{
    var path = req?.Path ?? "mt_direct_accounts.json";
    accountStore.SaveConfig(path);
    return Results.Ok(new { saved = path });
});

// ─── Update Account Config ────────────────────────────────────────────────
app.MapPut("/api/accounts/{id}", (string id, AccountConfig cfg) =>
{
    var ok = accountStore.UpdateAccount(id, cfg);
    return ok ? Results.Ok(new { updated = id }) : Results.NotFound();
});

app.Logger.LogInformation("MtBridgeService starting on http://localhost:5090");
app.Run();

// ═══════════════════════════════════════════════════════════════════════════
// Request/Response Models
// ═══════════════════════════════════════════════════════════════════════════

public record AccountConfig
{
    public string Id { get; init; } = "";
    public string Platform { get; init; } = "mt5"; // "mt4" or "mt5"
    public long Login { get; init; }
    public string Password { get; init; } = "";
    public string Server { get; init; } = "";
    public int Port { get; init; } = 443;
    public bool AutoConnect { get; init; } = true;
    public string? Label { get; init; }
    public double LotMultiplier { get; init; } = 100000;
    public string? AccountCurrency { get; init; } // Manual override (e.g. "EUR")
    public JsonElement? Extra { get; init; } // pass-through for any extra config
}

public record OrderRequest
{
    public string Symbol { get; init; } = "";
    public string Side { get; init; } = "buy";
    public double Lots { get; init; }
    public double? Price { get; init; } // If null, market order
    public string? Type { get; init; } // If null, defaults based on Side
    public string? SessionId { get; init; }
    public string? Comment { get; init; }
}

public record CloseRequest
{
    public long Ticket { get; init; }
    public string Symbol { get; init; } = "";
    public string Side { get; init; } = "buy";
    public double Lots { get; init; }
    public string? SessionId { get; init; }
    public string? Comment { get; init; }
}

public record ModifyRequest
{
    public long Ticket { get; init; }
    public string Symbol { get; init; } = "";
    public string Side { get; init; } = "buy";
    public double Lots { get; init; }
    public double? SL { get; init; }
    public double? TP { get; init; }
    public double? Price { get; init; }
}

public record ConfigLoadRequest { public string? Path { get; init; } }
public record ConfigSaveRequest { public string? Path { get; init; } }

// ═══════════════════════════════════════════════════════════════════════════
// Account Store — manages all MT4/MT5 connections
// ═══════════════════════════════════════════════════════════════════════════

public class AccountStore
{
    private readonly ConcurrentDictionary<string, MtAccount> _accounts = new();
    private readonly ILogger _logger;

    public AccountStore(ILogger logger)
    {
        _logger = logger;
    }

    public bool AddAccount(AccountConfig cfg)
    {
        var acct = new MtAccount(cfg, _logger);
        return _accounts.TryAdd(cfg.Id, acct);
    }

    public bool RemoveAccount(string id)
    {
        if (_accounts.TryRemove(id, out var acct))
        {
            acct.Stop();
            return true;
        }
        return false;
    }

    public bool UpdateAccount(string id, AccountConfig cfg)
    {
        if (!_accounts.TryGetValue(id, out var acct)) return false;
        acct.UpdateConfig(cfg);
        return true;
    }

    public async Task<(bool, string?)> ConnectAsync(string id)
    {
        if (!_accounts.TryGetValue(id, out var acct))
            return (false, "Account not found");
        return await acct.ConnectAsync();
    }

    public bool Disconnect(string id)
    {
        if (!_accounts.TryGetValue(id, out var acct)) return false;
        acct.Stop();
        return true;
    }

    public object? GetAccountInfo(string id) =>
        _accounts.TryGetValue(id, out var a) ? a.GetInfo() : null;

    public object? GetPositions(string id) =>
        _accounts.TryGetValue(id, out var a) ? a.GetPositions() : null;

    public object? GetPositionsForImport(string id, string pair, string comment) =>
        _accounts.TryGetValue(id, out var a) ? a.GetPositionsForImport(pair, comment) : null;

    public object? GetQuote(string id, string symbol) =>
        _accounts.TryGetValue(id, out var a) ? a.GetQuote(symbol) : null;

    public bool Subscribe(string id, string symbol)
    {
        if (!_accounts.TryGetValue(id, out var a)) return false;
        a.SubscribeSymbol(symbol);
        return true;
    }

    public object? GetSwapRates(string id, string[] symbols) =>
        _accounts.TryGetValue(id, out var a) ? a.GetSwapRates(symbols) : null;

    public object? SendMarketOrder(string id, OrderRequest req) =>
        _accounts.TryGetValue(id, out var a) ? a.SendMarketOrder(req) : null;

    public object? ClosePosition(string id, CloseRequest req) =>
        _accounts.TryGetValue(id, out var a) ? a.ClosePosition(req) : null;

    public object? ModifyPosition(string id, ModifyRequest req) =>
        _accounts.TryGetValue(id, out var a) ? a.ModifyPosition(req) : null;

    public object? GetDealHistory(string id, long fromTs, long toTs, bool excludeBalance = true, string[]? feeKeywords = null) =>
        _accounts.TryGetValue(id, out var a) ? a.GetDealHistory(fromTs, toTs, excludeBalance, feeKeywords) : null;

    public Dictionary<string, object> GetAllStatus()
    {
        var result = new Dictionary<string, object>();
        foreach (var (id, acct) in _accounts)
            result[id] = acct.GetStatus();
        return result;
    }

    public int LoadConfig(string path)
    {
        if (!File.Exists(path))
        {
            _logger.LogWarning("Config file not found: {Path}", path);
            return 0;
        }
        var json = File.ReadAllText(path);
        var configs = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json);
        if (configs == null) return 0;

        // Remove any stale accounts not in the newly loaded file
        var currentKeys = new HashSet<string>(_accounts.Keys);
        foreach (var key in currentKeys)
        {
            if (!configs.ContainsKey(key))
            {
                RemoveAccount(key);
                _logger.LogInformation("Removed stale account {Id} not present in loaded config", key);
            }
        }

        int count = 0;
        int connectIndex = 0;
        foreach (var (id, elem) in configs)
        {
            var cfg = ParseConfigFromDashboard(id, elem);
            bool isNew = AddAccount(cfg);
            if (!isNew)
            {
                // Account already exists (bridge was already running) — update config
                UpdateAccount(id, cfg);
            }
            count++;

            // Auto-connect if requested and not already connected
            if (cfg.AutoConnect && _accounts.TryGetValue(id, out var acct) && !acct.Connected)
            {
                var delay = connectIndex * 2000;
                connectIndex++;
                _ = Task.Run(async () =>
                {
                    await Task.Delay(delay); // stagger connects
                    var (ok, err) = await ConnectAsync(id);
                    if (!ok) _logger.LogWarning("[{Id}] Auto-connect failed: {Error}", id, err);
                });
            }
        }
        _logger.LogInformation("Loaded {Count} accounts from {Path}", count, path);
        return count;
    }

    public void SaveConfig(string path)
    {
        if (_accounts.IsEmpty)
        {
            _logger.LogWarning("Refusing to save config to {Path} because _accounts is empty", path);
            return;
        }

        if (File.Exists(path))
        {
            try
            {
                var existingJson = File.ReadAllText(path);
                var existingConfigs = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(existingJson);
                if (existingConfigs != null && existingConfigs.Count > 5 && _accounts.Count < existingConfigs.Count / 2)
                {
                    _logger.LogError("Refusing to save {Count} accounts to {Path} when disk file has {DiskCount} accounts!", _accounts.Count, path, existingConfigs.Count);
                    return;
                }
            }
            catch { }
        }

        var configs = new Dictionary<string, Dictionary<string, object>>();
        foreach (var (id, acct) in _accounts)
        {
            var dict = new Dictionary<string, object>();
            
            // 1. Copy any original keys from Extra to preserve extra settings (like slippage, reminders, cycle mode settings, etc.)
            if (acct.Config.Extra is JsonElement extra && extra.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in extra.EnumerateObject())
                {
                    dict[prop.Name] = prop.Value;
                }
            }

            // 2. Remove any keys that could conflict with case-insensitivity or standard fields
            dict.Remove("Extra");
            dict.Remove("extra");
            dict.Remove("Platform");
            dict.Remove("platform");
            dict.Remove("type");
            dict.Remove("Id");
            dict.Remove("id");
            dict.Remove("Login");
            dict.Remove("login");
            dict.Remove("Password");
            dict.Remove("password");
            dict.Remove("Server");
            dict.Remove("server");
            dict.Remove("Port");
            dict.Remove("port");
            dict.Remove("AutoConnect");
            dict.Remove("auto_connect_start");
            dict.Remove("Label");
            dict.Remove("label");
            dict.Remove("LotMultiplier");
            dict.Remove("lot_multiplier");

            // 3. Inject standard fields in exact lowercase/snake_case format expected by Python and the dashboard
            dict["type"] = acct.Config.Platform;
            dict["login"] = acct.Config.Login.ToString();
            dict["password"] = acct.Config.Password;
            dict["server"] = acct.Config.Server;
            dict["port"] = acct.Config.Port;
            dict["auto_connect_start"] = acct.Config.AutoConnect;
            dict["label"] = acct.Config.Label ?? acct.Config.Id;
            dict["lot_multiplier"] = acct.Config.LotMultiplier;

            configs[id] = dict;
        }
        var json = JsonSerializer.Serialize(configs, new JsonSerializerOptions { WriteIndented = true });

        // Atomic write via temp file
        var tempPath = path + ".tmp";
        try
        {
            File.WriteAllText(tempPath, json);
            File.Move(tempPath, path, overwrite: true);
            _logger.LogInformation("Saved {Count} accounts atomically to {Path}", configs.Count, path);
        }
        catch (Exception ex)
        {
            _logger.LogError("Failed to save config atomically to {Path}: {Error}", path, ex.Message);
            if (File.Exists(tempPath))
                File.Delete(tempPath);
            // Fallback to direct write if move failed
            File.WriteAllText(path, json);
        }
    }

    private AccountConfig ParseConfigFromDashboard(string id, JsonElement elem)
    {
        // Platform
        var platform = "mt5";
        if (elem.TryGetProperty("type", out var t))
            platform = t.GetString() ?? "mt5";
        else if (elem.TryGetProperty("platform", out var p))
            platform = p.GetString() ?? "mt5";
        else if (elem.TryGetProperty("Platform", out var pPascal))
            platform = pPascal.GetString() ?? "mt5";

        // Login can be string or number in the JSON
        long login = 0;
        if (elem.TryGetProperty("login", out var l))
        {
            if (l.ValueKind == JsonValueKind.Number)
                login = l.GetInt64();
            else if (l.ValueKind == JsonValueKind.String && long.TryParse(l.GetString(), out var parsed))
                login = parsed;
        }
        else if (elem.TryGetProperty("Login", out var lPascal))
        {
            if (lPascal.ValueKind == JsonValueKind.Number)
                login = lPascal.GetInt64();
            else if (lPascal.ValueKind == JsonValueKind.String && long.TryParse(lPascal.GetString(), out var parsed))
                login = parsed;
        }

        // Password
        var password = "";
        if (elem.TryGetProperty("password", out var pw))
            password = pw.GetString() ?? "";
        else if (elem.TryGetProperty("Password", out var pwPascal))
            password = pwPascal.GetString() ?? "";

        // Server
        var server = "";
        if (elem.TryGetProperty("server", out var s))
            server = s.GetString() ?? "";
        else if (elem.TryGetProperty("Server", out var sPascal))
            server = sPascal.GetString() ?? "";
        
        // Port can be string or number
        int port = 443;
        if (elem.TryGetProperty("port", out var pt))
        {
            if (pt.ValueKind == JsonValueKind.Number)
                port = pt.GetInt32();
            else if (pt.ValueKind == JsonValueKind.String && int.TryParse(pt.GetString(), out var pp))
                port = pp;
        }
        else if (elem.TryGetProperty("Port", out var ptPascal))
        {
            if (ptPascal.ValueKind == JsonValueKind.Number)
                port = ptPascal.GetInt32();
            else if (ptPascal.ValueKind == JsonValueKind.String && int.TryParse(ptPascal.GetString(), out var pp))
                port = pp;
        }

        // AutoConnect
        var autoConnect = true;
        if (elem.TryGetProperty("auto_connect_start", out var ac))
            autoConnect = ac.GetBoolean();
        else if (elem.TryGetProperty("AutoConnect", out var acPascal))
            autoConnect = acPascal.GetBoolean();

        // Label
        var label = elem.TryGetProperty("label", out var lb) ? lb.GetString() : null;
        if (label == null && elem.TryGetProperty("Label", out var lbPascal))
            label = lbPascal.GetString();

        // LotMultiplier
        double lotMultiplier = 100000;
        if (elem.TryGetProperty("lot_multiplier", out var lm))
        {
            if (lm.ValueKind == JsonValueKind.Number)
                lotMultiplier = lm.GetDouble();
            else if (lm.ValueKind == JsonValueKind.String && double.TryParse(lm.GetString(), out var lmp))
                lotMultiplier = lmp;
        }
        else if (elem.TryGetProperty("LotMultiplier", out var lmPascal))
        {
            if (lmPascal.ValueKind == JsonValueKind.Number)
                lotMultiplier = lmPascal.GetDouble();
            else if (lmPascal.ValueKind == JsonValueKind.String && double.TryParse(lmPascal.GetString(), out var lmp))
                lotMultiplier = lmp;
        }

        // Account Currency (manual override e.g. "EUR")
        string? accountCurrency = null;
        JsonElement propVal;
        if (elem.TryGetProperty("account_currency", out propVal) || elem.TryGetProperty("currency", out propVal) || elem.TryGetProperty("AccountCurrency", out propVal))
        {
            accountCurrency = propVal.GetString()?.Trim().ToUpperInvariant();
        }
        if (string.IsNullOrEmpty(accountCurrency) && elem.TryGetProperty("extra", out var extraObj))
        {
            if (extraObj.TryGetProperty("account_currency", out propVal) || extraObj.TryGetProperty("currency", out propVal) || extraObj.TryGetProperty("AccountCurrency", out propVal))
            {
                accountCurrency = propVal.GetString()?.Trim().ToUpperInvariant();
            }
        }

        return new AccountConfig
        {
            Id = id,
            Platform = platform,
            Login = login,
            Password = password,
            Server = server,
            Port = port,
            AutoConnect = autoConnect,
            Label = label,
            LotMultiplier = lotMultiplier,
            AccountCurrency = accountCurrency,
            Extra = elem
        };
    }
}

// ═══════════════════════════════════════════════════════════════════════════
// MtAccount — wraps a single MT4 or MT5 connection
// ═══════════════════════════════════════════════════════════════════════════

public class MtAccount
{
    public AccountConfig Config { get; private set; }
    private readonly ILogger _logger;
    private readonly SemaphoreSlim _connectLock = new(1, 1);
    private readonly ConcurrentDictionary<string, DateTime> _lastStaleWarningLog = new();

    // MT5
    private mtapi.mt5.MT5API? _mt5;

    // MT4
    private TradingAPI.MT4Server.QuoteClient? _mt4;
    private TradingAPI.MT4Server.OrderClient? _mt4Order;

    // State
    private volatile bool _connected;
    private volatile bool _running;
    private Thread? _heartbeatThread;
    private string? _lastError;

    // Cached data (thread-safe reads)
    private readonly ConcurrentDictionary<string, QuoteData> _quotes = new();
    private readonly ConcurrentDictionary<long, PositionData> _positions = new();
    private double _balance, _equity, _margin, _freeMargin, _profit;
    private double _credit;
    private int _leverage;
    private string? _currency; // account denomination currency (e.g. "EUR")
    private string? _company;
    private string? _accountName;
    private readonly object _infoLock = new();

    // Reconnect
    private int _reconnectAttempt;
    private double _reconnectDelay = 5;
    private const double RECONNECT_MAX_DELAY = 120;
    private int _partialReadCount;

    public MtAccount(AccountConfig config, ILogger logger)
    {
        Config = config;
        _logger = logger;
    }

    public void UpdateConfig(AccountConfig cfg)
    {
        bool connCriticalChanged = 
            !Config.Platform.Equals(cfg.Platform, StringComparison.OrdinalIgnoreCase) ||
            Config.Login != cfg.Login ||
            Config.Password != cfg.Password ||
            Config.Server != cfg.Server ||
            Config.Port != cfg.Port;

        Config = cfg with { Id = Config.Id }; // preserve ID

        if (connCriticalChanged)
        {
            _positions.Clear();
            _connected = false;
        }
    }

    public bool Connected => _connected;
    public bool IsMt5 => Config.Platform.Equals("mt5", StringComparison.OrdinalIgnoreCase);

    // ─── Connect ───────────────────────────────────────────────────────────
    public async Task<(bool, string?)> ConnectAsync()
    {
        // Serialize all .NET Connect() calls (short timeout to avoid HTTP request starvation)
        if (!await _connectLock.WaitAsync(TimeSpan.FromSeconds(5)))
            return (false, "Connect lock busy — another account is currently connecting");

        try
        {
            _lastError = null;
            // We intentionally do NOT clear _positions here. If we are merely
            // reconnecting after a hiccup, we want to serve the last known
            // positions rather than returning an empty array that might trigger
            // a false cascade on the dashboard. Stale positions from a DIFFERENT
            // account configuration are already cleared in UpdateConfig().
            // _push_positions() will overwrite with fresh data on success.
            if (IsMt5)
                return ConnectMt5();
            else
                return ConnectMt4();
        }
        catch (Exception ex)
        {
            _lastError = ex.Message;
            _logger.LogError("[{Id}] Connect error: {Error}", Config.Id, ex.Message);
            return (false, ex.Message);
        }
        finally
        {
            _connectLock.Release();
        }
    }

    private (bool, string?) ConnectMt5()
    {
        _logger.LogInformation("[{Id}] Connecting to MT5 {Server}:{Port}...", Config.Id, Config.Server, Config.Port);

        // Cleanup old instance
        if (_mt5 != null)
        {
            try { _mt5.Disconnect(); } catch { }
            _mt5 = null;
        }

        _mt5 = new mtapi.mt5.MT5API((ulong)Config.Login, Config.Password, Config.Server, Config.Port);

        try { _mt5.ProcessServerMessagesInThread = true; }
        catch (Exception ex) { _logger.LogWarning("[{Id}] Could not set ProcessServerMessagesInThread: {Err}", Config.Id, ex.Message); }

        try { _mt5.ExecutionTimeout = 120000; }
        catch (Exception ex) { _logger.LogWarning("[{Id}] Could not set ExecutionTimeout: {Err}", Config.Id, ex.Message); }

        try { _mt5.LoginIdPath = "http://107.161.75.156:6902"; }
        catch (Exception ex) { _logger.LogWarning("[{Id}] Could not set LoginIdPath: {Err}", Config.Id, ex.Message); }

        try { _mt5.ConnectTimeout = 30000; }
        catch (Exception ex) { _logger.LogWarning("[{Id}] Could not set ConnectTimeout: {Err}", Config.Id, ex.Message); }

        // Connect with timeout
        Exception? connectErr = null;
        var connectThread = new Thread(() =>
        {
            try { _mt5.Connect(); }
            catch (Exception ex) { connectErr = ex; }
        }) { IsBackground = true };

        connectThread.Start();
        if (!connectThread.Join(TimeSpan.FromSeconds(35)))
        {
            _lastError = "Connect() timed out after 35s";
            _logger.LogWarning("[{Id}] {Error}", Config.Id, _lastError);
            try { _mt5.Disconnect(); } catch { }
            _mt5 = null;
            return (false, _lastError);
        }

        if (connectErr != null)
        {
            _lastError = connectErr.Message;
            _logger.LogError("[{Id}] Connect() raised: {Error}", Config.Id, connectErr.Message);
            _mt5 = null;
            return (false, _lastError);
        }

        // Wait for account data to sync (up to 5 seconds)
        var syncDeadline = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < syncDeadline)
        {
            try
            {
                var bal = _mt5.Account?.Balance ?? 0;
                var eq = _mt5.AccountEquity;
                var openOrders = _mt5.GetOpenedOrders();
                var posCount = openOrders != null ? openOrders.Length : 0;

                if (bal != 0 && eq != 0)
                {
                    if (posCount > 0 && eq == bal)
                    {
                        // Stale equity (equals balance but has open positions) — keep waiting
                    }
                    else
                    {
                        break;
                    }
                }
            }
            catch { }
            Thread.Sleep(100);
        }

        _connected = true;
        lock (_infoLock)
        {
            try { _company = _mt5.AccountCompanyName; } catch { }
            try { _accountName = _mt5.Account?.UserName; } catch { }
        }
        _logger.LogInformation("[{Id}] MT5 Connected! (Company: {Company}, Name: {Name})", Config.Id, _company, _accountName);

        // Subscribe to events
        _mt5.OnQuote += OnMt5Quote;
        _mt5.OnOrderUpdate += OnMt5OrderUpdate;

        // Proactively subscribe only to active open positions
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                var posSymbols = _positions.Values
                    .Select(p => p.Symbol)
                    .Where(s => !string.IsNullOrWhiteSpace(s))
                    .Distinct();
                foreach (var sym in posSymbols)
                {
                    try { _mt5?.Subscribe(sym); } catch { }
                }
            }
            catch { }
        });

        // Start heartbeat
        StartHeartbeat();

        // Initial data push
        PushPositions();
        PushAccountInfo();

        return (true, null);
    }

    private (bool, string?) ConnectMt4()
    {
        _logger.LogInformation("[{Id}] Connecting to MT4 {Server}:{Port}...", Config.Id, Config.Server, Config.Port);

        if (_mt4 != null)
        {
            try { _mt4.Disconnect(); } catch { }
            _mt4 = null;
            _mt4Order = null;
        }

        _mt4 = new TradingAPI.MT4Server.QuoteClient((int)Config.Login, Config.Password, Config.Server, Config.Port);
        
        try { _mt4.DisconnectOnSymbolUpdate = true; }
        catch (Exception ex) { _logger.LogWarning("[{Id}] Could not set DisconnectOnSymbolUpdate: {Err}", Config.Id, ex.Message); }

        _mt4.Connect();

        if (!_mt4.Connected)
        {
            _lastError = "MT4 Connect failed";
            _mt4 = null;
            return (false, _lastError);
        }

        _mt4Order = _mt4.OrderClient;
        if (_mt4Order == null)
        {
            try
            {
                _mt4Order = new TradingAPI.MT4Server.OrderClient(_mt4);
                _logger.LogInformation("[{Id}] Created OrderClient via explicit constructor", Config.Id);
            }
            catch (Exception ex)
            {
                _logger.LogWarning("[{Id}] Failed to construct OrderClient explicitly: {Err}", Config.Id, ex.Message);
            }
        }
        _connected = true;
        lock (_infoLock)
        {
            try { _company = !string.IsNullOrEmpty(_mt4.Account.company) ? _mt4.Account.company : _mt4.ServerName; } catch { }
            try
            {
                var nameField = typeof(TradingAPI.MT4Server.QuoteClient).GetField("Name", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                _accountName = nameField?.GetValue(_mt4) as string ?? Config.Label;
            }
            catch { _accountName = Config.Label; }
        }
        _logger.LogInformation("[{Id}] MT4 Connected! (Company: {Company}, Name: {Name})", Config.Id, _company, _accountName);

        // Subscribe to events
        _mt4.OnQuote += OnMt4Quote;
        _mt4.OnOrderUpdate += OnMt4OrderUpdate;
        _mt4.OnDisconnect += OnMt4Disconnect;

        // Proactively unsubscribe unneeded symbols, then subscribe only to active open positions
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                if (_mt4?.Symbols != null && _mt4.Symbols.Length > 0)
                {
                    try { _mt4.Unsubscribe(_mt4.Symbols); } catch { }
                }
                var posSymbols = _positions.Values
                    .Select(p => p.Symbol)
                    .Where(s => !string.IsNullOrWhiteSpace(s))
                    .Distinct();
                foreach (var sym in posSymbols)
                {
                    try { _mt4?.Subscribe(sym); } catch { }
                }
            }
            catch { }
        });

        StartHeartbeat();
        PushPositions();
        PushAccountInfo();

        return (true, null);
    }

    // ─── Stop ──────────────────────────────────────────────────────────────
    public void Stop()
    {
        _running = false;
        _connected = false;
        try
        {
            if (_mt5 != null) { _mt5.Disconnect(); _mt5 = null; }
            if (_mt4 != null) { _mt4.Disconnect(); _mt4 = null; _mt4Order = null; }
        }
        catch (Exception ex) { _logger.LogWarning("[{Id}] Stop error: {Err}", Config.Id, ex.Message); }
        _logger.LogInformation("[{Id}] Stopped", Config.Id);
    }

    // ─── Heartbeat ─────────────────────────────────────────────────────────
    private void StartHeartbeat()
    {
        _running = true;
        if (_heartbeatThread?.IsAlive == true) return;
        _heartbeatThread = new Thread(HeartbeatLoop) { IsBackground = true, Name = $"HB-{Config.Id}" };
        _heartbeatThread.Start();
    }

    private void HeartbeatLoop()
    {
        while (_running)
        {
            try
            {
                // Update actual connection state first
                bool stillConnected = false;
                if (IsMt5)
                {
                    stillConnected = _mt5 != null && _mt5.Connected;
                }
                else
                {
                    stillConnected = _mt4 != null && _mt4.Connected;
                }

                if (_connected && !stillConnected)
                {
                    _logger.LogWarning("[{Id}] Heartbeat detected connection loss", Config.Id);
                    _connected = false;
                }

                if (_connected)
                {
                    PushPositions();
                    PushAccountInfo();
                    _reconnectAttempt = 0;
                    _reconnectDelay = 5;
                }
                else if (_running)
                {
                    // Auto-reconnect
                    _reconnectAttempt++;
                    _logger.LogInformation("[{Id}] Attempting reconnect #{Attempt}...", Config.Id, _reconnectAttempt);
                    var (ok, err) = ConnectAsync().GetAwaiter().GetResult();
                    if (ok)
                    {
                        _logger.LogInformation("[{Id}] Reconnected after {Attempts} attempt(s)", Config.Id, _reconnectAttempt);
                    }
                    else
                    {
                        _logger.LogWarning("[{Id}] Reconnect failed: {Error} — retrying in {Delay}s", Config.Id, err, _reconnectDelay);
                        int totalSleepMs = (int)(_reconnectDelay * 1000);
                        int sleptMs = 0;
                        while (sleptMs < totalSleepMs && _running)
                        {
                            Thread.Sleep(500);
                            sleptMs += 500;
                        }
                        _reconnectDelay = Math.Min(_reconnectDelay * 2, RECONNECT_MAX_DELAY);
                        continue;
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError("[{Id}] Heartbeat error: {Error}", Config.Id, ex.Message);
            }
            Thread.Sleep(500); // 0.5s heartbeat interval (accelerated for hedge monitor)
        }
    }

    // ─── Event Handlers ────────────────────────────────────────────────────
    private void OnMt5Quote(mtapi.mt5.MT5API api, mtapi.mt5.Quote quote)
    {
        try
        {
            var sym = (quote.Symbol ?? "").Trim();
            if (!string.IsNullOrEmpty(sym))
            {
                var bid = quote.Bid;
                var ask = quote.Ask;
                var pipMult = sym.Contains("JPY", StringComparison.OrdinalIgnoreCase) ? 1000.0 : 100000.0;
                var spread = bid > 0 && ask > 0 ? Math.Round((ask - bid) * pipMult, 1) : 0;
                _quotes[sym] = new QuoteData(sym, bid, ask, spread, DateTime.UtcNow);
            }
        }
        catch { }
    }

    private void OnMt5OrderUpdate(mtapi.mt5.MT5API api, mtapi.mt5.OrderUpdate update)
    {
        try { PushPositions(); } catch { }
    }

    private void OnMt4Quote(object sender, TradingAPI.MT4Server.QuoteEventArgs args)
    {
        try
        {
            var sym = (args.Symbol ?? "").Trim();
            if (!string.IsNullOrEmpty(sym))
            {
                var bid = (double)args.Bid;
                var ask = (double)args.Ask;
                var pipMult = sym.Contains("JPY", StringComparison.OrdinalIgnoreCase) ? 1000.0 : 100000.0;
                var spread = bid > 0 && ask > 0 ? Math.Round((ask - bid) * pipMult, 1) : 0;
                _quotes[sym] = new QuoteData(sym, bid, ask, spread, DateTime.UtcNow);
            }
        }
        catch { }
    }

    private void OnMt4OrderUpdate(object sender, TradingAPI.MT4Server.OrderUpdateEventArgs args)
    {
        try { PushPositions(); } catch { }
    }

    private void OnMt4Disconnect(object sender, TradingAPI.MT4Server.DisconnectEventArgs args)
    {
        _connected = false;
        _logger.LogWarning("[{Id}] MT4 disconnected", Config.Id);
    }

    // ─── Data Push ─────────────────────────────────────────────────────────
    private void PushAccountInfo()
    {
        lock (_infoLock)
        {
            try
            {
                if (IsMt5 && _mt5 != null)
                {
                    var acct = _mt5.Account;
                    if (acct != null)
                    {
                        _balance = acct.Balance;
                        _equity = _mt5.AccountEquity;
                        _margin = _mt5.AccountMargin;
                        _freeMargin = _mt5.AccountFreeMargin;
                        _profit = _mt5.AccountProfit;
                        _credit = acct.Credit;
                        _leverage = (int)acct.Leverage;

                        // Note: Stale data handling is now done below for both MT4 and MT5
                    }

                    // Extract account currency from MT5 API (e.g. "EUR", "USD")
                    // Config override takes highest priority
                    if (string.IsNullOrEmpty(_currency))
                    {
                        try
                        {
                            var cur = _mt5.AccountCurrency;
                            if (!string.IsNullOrWhiteSpace(cur))
                                _currency = cur.Trim().ToUpperInvariant();
                        }
                        catch { }
                    }

                    // Continuously ensure company and accountName are populated once data packets arrive
                    if (string.IsNullOrEmpty(_company))
                    {
                        try { _company = _mt5.AccountCompanyName; } catch { }
                    }
                    if (string.IsNullOrEmpty(_accountName))
                    {
                        try { _accountName = _mt5.Account?.UserName; } catch { }
                    }
                }
                else if (_mt4 != null)
                {
                    _balance = _mt4.AccountBalance;
                    _equity = _mt4.AccountEquity;
                    _margin = _mt4.AccountMargin;
                    _freeMargin = _mt4.AccountFreeMargin;
                    _profit = _mt4.AccountProfit;
                    _credit = _mt4.AccountCredit;
                    _leverage = _mt4.AccountLeverage;

                    // Continuously ensure company and accountName are populated
                    if (string.IsNullOrEmpty(_company))
                    {
                        try { _company = _mt4.Account.company ?? _mt4.ServerName; } catch { }
                    }
                    if (string.IsNullOrEmpty(_accountName))
                    {
                        try
                        {
                            var field = typeof(TradingAPI.MT4Server.QuoteClient).GetField("Name", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                            if (field != null)
                                _accountName = field.GetValue(_mt4) as string;

                        }
                        catch { }
                    }

                    // Extract account currency from MT4 ConGroup.currency (most reliable)
                    // Config override takes highest priority
                    if (string.IsNullOrEmpty(_currency))
                    {
                        try
                        {
                            var grpCur = _mt4.Account.currency;
                            if (!string.IsNullOrWhiteSpace(grpCur) && grpCur.Length == 3 && grpCur.All(char.IsLetter))
                            {
                                _currency = grpCur.Trim().ToUpperInvariant();
                            }
                            else
                            {
                                // Fallback: parse trailing 3-letter ISO code from AccountName (e.g. "1299147.2201EUR")
                                var acctName = _mt4.AccountName ?? "";
                                if (acctName.Length >= 3)
                                {
                                    var tail = acctName.Substring(acctName.Length - 3).ToUpperInvariant();
                                    if (tail.All(char.IsLetter))
                                        _currency = tail;
                                }
                            }
                        }
                        catch { }
                    }
                }

                // STALE DATA / GLITCH HANDLING (Applies to both MT4 and MT5)
                // MT API occasionally returns stale values (e.g. equity=0, or profit=0 when there are positions).
                // Or sometimes equity exactly equals balance despite having open positions.
                if ((Math.Abs(_profit) < 0.001 || Math.Abs(_equity) < 0.001 || Math.Abs(_equity - _balance) < 0.001) && _positions.Count > 0)
                {
                    double manualProfit = 0;
                    foreach (var p in _positions.Values)
                    {
                        manualProfit += p.Profit + p.Swap;
                    }
                    // Only override if manualProfit is non-zero to avoid zeroing out legit data, OR if equity is totally missing (0)
                    if (Math.Abs(manualProfit) > 0.001 || Math.Abs(_equity) < 0.001)
                    {
                        _profit = manualProfit;
                        if (_balance > 0.001) 
                        {
                            _equity = _balance + manualProfit;
                            _freeMargin = _equity - _margin;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning("[{Id}] PushAccountInfo error: {Err}", Config.Id, ex.Message);
            }
        }
    }

    private void PushPositions()
    {
        try
        {
            var newPositions = new Dictionary<long, PositionData>();
            if (IsMt5 && _mt5 != null)
            {
                var openedOrders = _mt5.GetOpenedOrders();
                if (openedOrders != null)
                {
                    foreach (var order in openedOrders)
                    {
                        var isBuy = order.OrderType == mtapi.mt5.OrderType.Buy;
                        var isSell = order.OrderType == mtapi.mt5.OrderType.Sell;
                        if (!isBuy && !isSell) continue; // skip pending orders
                        newPositions[order.Ticket] = new PositionData
                        {
                            Ticket = order.Ticket,
                            Symbol = order.Symbol,
                            Side = isBuy ? "buy" : "sell",
                            Lots = order.Lots,
                            OpenPrice = order.OpenPrice,
                            OpenTime = order.OpenTime.ToString("o"),
                            Profit = order.Profit,
                            Swap = order.Swap,
                            Comment = order.Comment ?? "",
                            TakeProfit = order.TakeProfit,
                            StopLoss = order.StopLoss
                        };
                    }
                }
            }
            else if (_mt4 != null)
            {
                var openedOrders = _mt4.GetOpenedOrders();
                if (openedOrders != null)
                {
                    foreach (var order in openedOrders)
                    {
                        var isBuy = order.Type == TradingAPI.MT4Server.Op.Buy;
                        var isSell = order.Type == TradingAPI.MT4Server.Op.Sell;
                        if (!isBuy && !isSell) continue; // skip pending orders
                        newPositions[order.Ticket] = new PositionData
                        {
                            Ticket = order.Ticket,
                            Symbol = order.Symbol,
                            Side = isBuy ? "buy" : "sell",
                            Lots = order.Lots,
                            OpenPrice = order.OpenPrice,
                            OpenTime = order.OpenTime.ToString("o"),
                            Profit = order.Profit,
                            Swap = order.Swap,
                            Comment = order.Comment ?? "",
                            TakeProfit = order.TakeProfit,
                            StopLoss = order.StopLoss
                        };
                    }
                }
            }

            // Partial-read drop guard (C# level)
            // Detect when mtapi returns a transient partial slice (e.g. 7 positions out of 209)
            // during async packet unpacking, terminal reconnects, or OnOrderUpdate callbacks.
            int prevCount = _positions.Count;
            if (prevCount > 4)
            {
                int dropCount = prevCount - newPositions.Count;
                double dropRatio = (double)dropCount / prevCount;
                if (dropRatio > 0.15)
                {
                    _partialReadCount++;
                    // On total drop to 0, require 20 reads (~10s at 500ms heartbeat) to allow async MT5 order list sync.
                    // For partial drops, require 10 reads (~5s).
                    int requiredReads = newPositions.Count == 0 ? 20 : 10;
                    if (_partialReadCount < requiredReads)
                    {
                        _logger.LogWarning(
                            "[{Id}] PushPositions: PARTIAL-READ DROP GUARD triggered in C# — prev={Prev} tickets, now={Now} tickets (drop={Drop:P0}, count={Count}/{Required}). Skipping _positions update.",
                            Config.Id, prevCount, newPositions.Count, dropRatio, _partialReadCount, requiredReads
                        );
                        return;
                    }
                    _logger.LogInformation("[{Id}] PushPositions: Drop confirmed over {Count} consecutive reads — accepting new position count ({Now})", Config.Id, _partialReadCount, newPositions.Count);
                }
            }

            _partialReadCount = 0;
            // Atomic swap
            _positions.Clear();
            foreach (var (ticket, pos) in newPositions)
                _positions[ticket] = pos;
        }
        catch (Exception ex)
        {
            _logger.LogWarning("[{Id}] PushPositions error: {Err}", Config.Id, ex.Message);
        }
    }

    // ─── Query Methods ─────────────────────────────────────────────────────
    public object GetInfo()
    {
        lock (_infoLock)
        {
            // Config-level override wins over API-detected currency
            var currency = !string.IsNullOrWhiteSpace(Config.AccountCurrency)
                ? Config.AccountCurrency!.Trim().ToUpperInvariant()
                : _currency;
            return new
            {
                connected = _connected,
                platform = Config.Platform,
                balance = _balance,
                equity = _equity,
                margin = _margin,
                free_margin = _freeMargin,
                profit = _profit,
                credit = _credit,
                leverage = _leverage,
                positions = _positions.Count,
                last_error = _lastError,
                account_currency = currency,
                company = _company,
                account_name = _accountName,
                login = Config.Login.ToString(),
                server = Config.Server
            };
        }
    }

    public object GetStatus() => new
    {
        connected = _connected,
        platform = Config.Platform,
        label = Config.Label,
        positions = _positions.Count,
        last_error = _lastError,
        account_currency = !string.IsNullOrWhiteSpace(Config.AccountCurrency)
            ? Config.AccountCurrency!.Trim().ToUpperInvariant()
            : _currency,
        company = _company,
        account_name = _accountName,
        login = Config.Login.ToString(),
        server = Config.Server
    };

    public object GetPositions() => _positions.Values.ToList();

    public object GetPositionsForImport(string pairFilter, string commentFilter)
    {
        var results = new List<object>();
        foreach (var pos in _positions.Values)
        {
            if (!string.IsNullOrEmpty(pairFilter) &&
                !pos.Symbol.Contains(pairFilter, StringComparison.OrdinalIgnoreCase))
                continue;
            if (!string.IsNullOrEmpty(commentFilter) &&
                !(pos.Comment?.Contains(commentFilter, StringComparison.OrdinalIgnoreCase) ?? false))
                continue;
            results.Add(new
            {
                ticket = pos.Ticket,
                symbol = pos.Symbol,
                side = pos.Side,
                lots = pos.Lots,
                open_price = pos.OpenPrice,
                open_time = pos.OpenTime,
                comment = pos.Comment
            });
        }
        return results;
    }

    // Quote staleness threshold: if no tick has arrived in 60s, treat as frozen.
    private const int QuoteStalenessSeconds = 60;

    private static object? QuoteIfFresh(QuoteData q, string symbol, ILogger logger, string id, ConcurrentDictionary<string, DateTime> staleLogDict)
    {
        var age = (DateTime.UtcNow - q.ReceivedAt).TotalSeconds;
        if (age > QuoteStalenessSeconds)
        {
            var now = DateTime.UtcNow;
            bool shouldLog = true;
            if (staleLogDict.TryGetValue(symbol, out var lastLog))
            {
                if ((now - lastLog).TotalMinutes < 5)
                    shouldLog = false;
            }
            if (shouldLog)
            {
                staleLogDict[symbol] = now;
                logger.LogWarning("[{Id}] GetQuote({Symbol}): cached quote is STALE ({Age:F0}s old) — returning null to avoid frozen DIFF",
                    id, symbol, age);
            }
            return null;
        }
        return new { bid = q.Bid, ask = q.Ask, spread = q.Spread, symbol = string.IsNullOrEmpty(q.Symbol) ? symbol : q.Symbol };
    }

    // Subscribe to a symbol so the broker starts streaming ticks for it.
    // Called by Python's subscribe_symbol() for all active strategy pairs.
    public void SubscribeSymbol(string symbol)
    {
        if (!_connected || string.IsNullOrWhiteSpace(symbol)) return;
        try
        {
            if (IsMt5)
                _mt5?.Subscribe(symbol);
            else
                _mt4?.Subscribe(new[] { symbol });
        }
        catch (Exception ex)
        {
            _logger.LogDebug("[{Id}] SubscribeSymbol({Symbol}) error: {Err}", Config.Id, symbol, ex.Message);
        }
    }

    public object? GetQuote(string symbol)
    {
        if (!_connected)
            return null;

        // Try exact match first
        if (_quotes.TryGetValue(symbol, out var q))
        {
            var res = QuoteIfFresh(q, symbol, _logger, Config.Id, _lastStaleWarningLog);
            if (res != null) return res;
            // Cached quote is stale — return null immediately without blocking network socket call
            return null;
        }

        // Case-insensitive fallback
        foreach (var (key, val) in _quotes)
        {
            if (!string.IsNullOrWhiteSpace(key) && key.Equals(symbol, StringComparison.OrdinalIgnoreCase))
            {
                var res = QuoteIfFresh(val, symbol, _logger, Config.Id, _lastStaleWarningLog);
                if (res != null) return res;
                return null;
            }
        }

        // Prefix/Suffix matching fallback (e.g. USDCHF matches USDCHF# or USDCHF.b)
        foreach (var (key, val) in _quotes)
        {
            if (!string.IsNullOrWhiteSpace(key) && key.Length >= 4 && symbol.Length >= 4)
            {
                if (key.StartsWith(symbol, StringComparison.OrdinalIgnoreCase) || symbol.StartsWith(key, StringComparison.OrdinalIgnoreCase))
                {
                    var res = QuoteIfFresh(val, symbol, _logger, Config.Id, _lastStaleWarningLog);
                    if (res != null) return res;
                    return null;
                }
            }
        }

        // Check symbols of active positions
        foreach (var pos in _positions.Values)
        {
            if (!string.IsNullOrWhiteSpace(pos.Symbol) && pos.Symbol.Length >= 4 && symbol.Length >= 4)
            {
                if (pos.Symbol.StartsWith(symbol, StringComparison.OrdinalIgnoreCase) || symbol.StartsWith(pos.Symbol, StringComparison.OrdinalIgnoreCase))
                {
                    if (_quotes.TryGetValue(pos.Symbol, out var posQuote))
                    {
                        var res = QuoteIfFresh(posQuote, symbol, _logger, Config.Id, _lastStaleWarningLog);
                        if (res != null) return res;
                        return null;
                    }
                }
            }
        }

        // Asynchronously trigger symbol subscription in background without blocking HTTP thread
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                if (IsMt5 && _mt5 != null)
                {
                    string target = symbol;
                    if (_mt5.Symbols?.Infos != null)
                    {
                        var match = _mt5.Symbols.Infos.Keys.FirstOrDefault(k =>
                            k.Equals(symbol, StringComparison.OrdinalIgnoreCase) ||
                            k.StartsWith(symbol, StringComparison.OrdinalIgnoreCase) ||
                            symbol.StartsWith(k, StringComparison.OrdinalIgnoreCase));
                        if (match != null) target = match;
                    }
                    try { _mt5.Subscribe(target); } catch { }
                }
                else if (_mt4 != null)
                {
                    string target = symbol;
                    if (_mt4.Symbols != null && _mt4.Symbols.Length > 0)
                    {
                        var match = _mt4.Symbols.FirstOrDefault(k =>
                            k.Equals(symbol, StringComparison.OrdinalIgnoreCase) ||
                            k.StartsWith(symbol, StringComparison.OrdinalIgnoreCase) ||
                            symbol.StartsWith(k, StringComparison.OrdinalIgnoreCase));
                        if (match != null) target = match;
                    }
                    try { _mt4.Subscribe(target); } catch { }
                }
            }
            catch { }
        });

        return null;
    }

    public object GetSwapRates(string[] symbols)
    {
        var result = new Dictionary<string, object>();
        if (!_connected) return result;
        try
        {
            if (IsMt5 && _mt5 != null)
            {
                foreach (var sym in symbols)
                {
                    try
                    {
                        var group = _mt5.Symbols.GetGroup(sym);
                        result[sym] = new { swap_long = group.SwapLong, swap_short = group.SwapShort };
                    }
                    catch { }
                }
            }
            else if (_mt4 != null)
            {
                foreach (var sym in symbols)
                {
                    try
                    {
                        var info = _mt4.GetSymbolInfo(sym);
                        result[sym] = new { swap_long = info.Ex.swap_long, swap_short = info.Ex.swap_short };
                    }
                    catch { }
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning("[{Id}] GetSwapRates error: {Err}", Config.Id, ex.Message);
        }
        return result;
    }

    // ─── Trade Execution ───────────────────────────────────────────────────
    public object SendMarketOrder(OrderRequest req)
    {
        try
        {
            if (IsMt5 && _mt5 != null)
            {
                var orderType = req.Side.Equals("buy", StringComparison.OrdinalIgnoreCase)
                    ? mtapi.mt5.OrderType.Buy : mtapi.mt5.OrderType.Sell;
                    
                if (!string.IsNullOrEmpty(req.Type))
                {
                    if (req.Type.Equals("BuyLimit", StringComparison.OrdinalIgnoreCase)) orderType = mtapi.mt5.OrderType.BuyLimit;
                    else if (req.Type.Equals("SellLimit", StringComparison.OrdinalIgnoreCase)) orderType = mtapi.mt5.OrderType.SellLimit;
                }

                var quote = _mt5.GetQuote(req.Symbol);
                double price = req.Price ?? (orderType == mtapi.mt5.OrderType.Buy ? (quote?.Ask ?? 0) : (quote?.Bid ?? 0));

                mtapi.mt5.Order? order = null;
                var policies = new[] {
                    mtapi.mt5.FillPolicy.ImmediateOrCancel,
                    mtapi.mt5.FillPolicy.FillOrKill,
                    mtapi.mt5.FillPolicy.FlashFill,
                    mtapi.mt5.FillPolicy.Any
                };
                Exception? lastEx = null;
                foreach (var policy in policies)
                {
                    try
                    {
                        _logger.LogInformation("[{Id}] Attempting OrderSend with policy: {Policy}", Config.Id, policy);
                        order = _mt5.OrderSend(req.Symbol, req.Lots, price, orderType, 0, 0, 1000,
                            req.Comment, 0, policy);
                        break;
                    }
                    catch (Exception ex)
                    {
                        lastEx = ex;
                        _logger.LogWarning("[{Id}] OrderSend failed with policy {Policy}: {Err}", Config.Id, policy, ex.Message);
                        continue;
                    }
                }
                if (order == null && lastEx != null)
                {
                    throw lastEx;
                }

                PushPositions();
                return new
                {
                    success = true,
                    ticket = order.Ticket,
                    open_price = order.OpenPrice,
                    quote_price = price,
                    symbol = order.Symbol,
                    lots = order.Lots
                };
            }
            else if (_mt4 != null && _mt4Order != null)
            {
                var op = req.Side.Equals("buy", StringComparison.OrdinalIgnoreCase)
                    ? TradingAPI.MT4Server.Op.Buy : TradingAPI.MT4Server.Op.Sell;

                if (!string.IsNullOrEmpty(req.Type))
                {
                    if (req.Type.Equals("BuyLimit", StringComparison.OrdinalIgnoreCase)) op = TradingAPI.MT4Server.Op.BuyLimit;
                    else if (req.Type.Equals("SellLimit", StringComparison.OrdinalIgnoreCase)) op = TradingAPI.MT4Server.Op.SellLimit;
                }

                var quote = _mt4.GetQuote(req.Symbol);
                double price = req.Price ?? (op == TradingAPI.MT4Server.Op.Buy ? (double)(quote?.Ask ?? 0) : (double)(quote?.Bid ?? 0));

                var order = _mt4Order.OrderSend(req.Symbol, op, req.Lots, price, 100, 0, 0,
                    req.Comment, 0, DateTime.MinValue);

                PushPositions();
                return new
                {
                    success = true,
                    ticket = order.Ticket,
                    open_price = order.OpenPrice,
                    quote_price = price,
                    symbol = order.Symbol,
                    lots = order.Lots
                };
            }
            return new { success = false, error = "Not connected" };
        }
        catch (Exception ex)
        {
            _logger.LogError("[{Id}] SendMarketOrder error: {Err}", Config.Id, ex.Message);
            return new { success = false, error = ex.Message };
        }
    }

    public object ClosePosition(CloseRequest req)
    {
        try
        {
            if (IsMt5 && _mt5 != null)
            {
                // Check if position still exists
                var openedOrders = _mt5.GetOpenedOrders();
                bool exists = false;
                string actualSymbol = req.Symbol;
                mtapi.mt5.OrderType actualType = req.Side.Equals("buy", StringComparison.OrdinalIgnoreCase)
                    ? mtapi.mt5.OrderType.Buy : mtapi.mt5.OrderType.Sell;

                if (openedOrders != null)
                {
                    foreach (var o in openedOrders)
                    {
                        if (o.Ticket == req.Ticket)
                        {
                            exists = true;
                            actualSymbol = o.Symbol;
                            actualType = o.OrderType;
                            break;
                        }
                    }
                }
                if (!exists)
                {
                    _logger.LogInformation("[{Id}] ClosePosition: ticket {Ticket} not found in opened positions, assuming already closed.", Config.Id, req.Ticket);
                    return new
                    {
                        success = true,
                        ticket = req.Ticket,
                        close_price = 0.0
                    };
                }

                // If actual type is Buy (meaning it's currently a buy position), posType is Buy, closeType is Sell
                var posType = actualType;
                var closeType = posType == mtapi.mt5.OrderType.Buy ? mtapi.mt5.OrderType.Sell : mtapi.mt5.OrderType.Buy;

                var quote = _mt5.GetQuote(actualSymbol);
                double pricePos = posType == mtapi.mt5.OrderType.Buy ? (quote?.Bid ?? 0) : (quote?.Ask ?? 0);
                double priceClose = closeType == mtapi.mt5.OrderType.Buy ? (quote?.Bid ?? 0) : (quote?.Ask ?? 0);

                mtapi.mt5.Order? order = null;
                var policies = new[] {
                    mtapi.mt5.FillPolicy.Any,
                    mtapi.mt5.FillPolicy.ImmediateOrCancel,
                    mtapi.mt5.FillPolicy.FillOrKill,
                    mtapi.mt5.FillPolicy.FlashFill
                };
                Exception? lastEx = null;
                foreach (var policy in policies)
                {
                    // Combo 1: posType, pricePos
                    try
                    {
                        _logger.LogInformation("[{Id}] Attempting OrderClose (posType, price): policy={Policy} price={Price} type={Type} symbol={Symbol}", Config.Id, policy, pricePos, posType, actualSymbol);
                        order = _mt5.OrderClose(req.Ticket, actualSymbol, pricePos, req.Lots, posType,
                            3, policy, 0, "", 0, mtapi.mt5.PlacedType.Manually);
                        break;
                    }
                    catch (Exception ex)
                    {
                        lastEx = ex;
                        _logger.LogWarning("[{Id}] OrderClose failed (posType, price) policy={Policy}: {Err}", Config.Id, policy, ex.Message);
                    }

                    // Combo 2: posType, price = 0
                    try
                    {
                        _logger.LogInformation("[{Id}] Attempting OrderClose (posType, price=0): policy={Policy} type={Type} symbol={Symbol}", Config.Id, policy, posType, actualSymbol);
                        order = _mt5.OrderClose(req.Ticket, actualSymbol, 0.0, req.Lots, posType,
                            3, policy, 0, "", 0, mtapi.mt5.PlacedType.Manually);
                        break;
                    }
                    catch (Exception ex)
                    {
                        lastEx = ex;
                        _logger.LogWarning("[{Id}] OrderClose failed (posType, price=0) policy={Policy}: {Err}", Config.Id, policy, ex.Message);
                    }

                    // Combo 3: closeType, priceClose
                    try
                    {
                        _logger.LogInformation("[{Id}] Attempting OrderClose (closeType, price): policy={Policy} price={Price} type={Type} symbol={Symbol}", Config.Id, policy, priceClose, closeType, actualSymbol);
                        order = _mt5.OrderClose(req.Ticket, actualSymbol, priceClose, req.Lots, closeType,
                            3, policy, 0, "", 0, mtapi.mt5.PlacedType.Manually);
                        break;
                    }
                    catch (Exception ex)
                    {
                        lastEx = ex;
                        _logger.LogWarning("[{Id}] OrderClose failed (closeType, price) policy={Policy}: {Err}", Config.Id, policy, ex.Message);
                    }

                    // Combo 4: closeType, price = 0
                    try
                    {
                        _logger.LogInformation("[{Id}] Attempting OrderClose (closeType, price=0): policy={Policy} type={Type} symbol={Symbol}", Config.Id, policy, closeType, actualSymbol);
                        order = _mt5.OrderClose(req.Ticket, actualSymbol, 0.0, req.Lots, closeType,
                            3, policy, 0, "", 0, mtapi.mt5.PlacedType.Manually);
                        break;
                    }
                    catch (Exception ex)
                    {
                        lastEx = ex;
                        _logger.LogWarning("[{Id}] OrderClose failed (closeType, price=0) policy={Policy}: {Err}", Config.Id, policy, ex.Message);
                    }
                }
                if (order == null && lastEx != null)
                {
                    throw lastEx;
                }

                PushPositions();
                return new
                {
                    success = true,
                    ticket = order.Ticket,
                    close_price = order.ClosePrice,
                    quote_price = pricePos
                };
            }
            else if (_mt4 != null && _mt4Order != null)
            {
                // Check if position still exists
                var openedOrders = _mt4.GetOpenedOrders();
                bool exists = false;
                string actualSymbol = req.Symbol;
                if (openedOrders != null)
                {
                    foreach (var o in openedOrders)
                    {
                        if (o.Ticket == req.Ticket)
                        {
                            exists = true;
                            actualSymbol = o.Symbol;
                            break;
                        }
                    }
                }
                if (!exists)
                {
                    _logger.LogInformation("[{Id}] ClosePosition: ticket {Ticket} not found in opened MT4 positions, assuming already closed.", Config.Id, req.Ticket);
                    return new
                    {
                        success = true,
                        ticket = req.Ticket,
                        close_price = 0.0
                    };
                }
                var quote = _mt4.GetQuote(actualSymbol);
                double price = req.Side.Equals("buy", StringComparison.OrdinalIgnoreCase)
                    ? (double)(quote?.Bid ?? 0)   // close buy = sell at bid
                    : (double)(quote?.Ask ?? 0);   // close sell = buy at ask

                var order = _mt4Order.OrderClose(actualSymbol, (int)req.Ticket, req.Lots, price, 100);

                PushPositions();
                return new
                {
                    success = true,
                    ticket = order.Ticket,
                    close_price = order.ClosePrice,
                    quote_price = price
                };
            }
            return new { success = false, error = "Not connected" };
        }
        catch (Exception ex)
        {
            _logger.LogError("[{Id}] ClosePosition error: {Err}", Config.Id, ex.Message);
            return new { success = false, error = ex.Message };
        }
    }

    public object ModifyPosition(ModifyRequest req)
    {
        try
        {
            if (IsMt5 && _mt5 != null)
            {
                var openedOrders = _mt5.GetOpenedOrders();
                bool exists = false;
                string actualSymbol = req.Symbol;
                mtapi.mt5.OrderType actualType = req.Side.Equals("buy", StringComparison.OrdinalIgnoreCase)
                    ? mtapi.mt5.OrderType.Buy : mtapi.mt5.OrderType.Sell;
                double openPrice = 0.0;

                if (openedOrders != null)
                {
                    foreach (var o in openedOrders)
                    {
                        if (o.Ticket == req.Ticket)
                        {
                            exists = true;
                            actualSymbol = o.Symbol;
                            actualType = o.OrderType;
                            openPrice = o.OpenPrice;
                            break;
                        }
                    }
                }
                if (!exists) return new { success = false, error = "Ticket not found" };
                
                double targetPrice = req.Price ?? openPrice;

                _mt5.OrderModify(req.Ticket, actualSymbol, req.Lots, targetPrice, actualType, req.SL ?? 0.0, req.TP ?? 0.0, 0, 0.0, new mtapi.mt5.Expiration(), "");
                
                PushPositions();
                return new { success = true, ticket = req.Ticket };
            }
            else if (_mt4 != null && _mt4Order != null)
            {
                var openedOrders = _mt4.GetOpenedOrders();
                bool exists = false;
                string actualSymbol = req.Symbol;
                TradingAPI.MT4Server.Op actualType = req.Side.Equals("buy", StringComparison.OrdinalIgnoreCase)
                    ? TradingAPI.MT4Server.Op.Buy : TradingAPI.MT4Server.Op.Sell;
                double openPrice = 0.0;
                    
                if (openedOrders != null)
                {
                    foreach (var o in openedOrders)
                    {
                        if (o.Ticket == req.Ticket)
                        {
                            exists = true;
                            actualSymbol = o.Symbol;
                            actualType = o.Type;
                            openPrice = o.OpenPrice;
                            break;
                        }
                    }
                }
                if (!exists) return new { success = false, error = "Ticket not found" };

                double targetPrice = req.Price ?? openPrice;

                _mt4Order.OrderModify((int)req.Ticket, actualSymbol, actualType, req.Lots, targetPrice, req.SL ?? 0.0, req.TP ?? 0.0, DateTime.MinValue);
                
                PushPositions();
                return new { success = true, ticket = req.Ticket };
            }
            return new { success = false, error = "Not connected" };
        }
        catch (Exception ex)
        {
            _logger.LogError("[{Id}] ModifyPosition error: {Err}", Config.Id, ex.Message);
            return new { success = false, error = ex.Message };
        }
    }

    private static string ExtractFeeSymbol(string comment, string? dealSymbol)
    {
        if (!string.IsNullOrEmpty(dealSymbol) && !dealSymbol.Equals("FEES", StringComparison.OrdinalIgnoreCase))
            return dealSymbol.Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(comment))
            return "FEES";
        var m = System.Text.RegularExpressions.Regex.Match(comment, @"(?:storage|holding)\s+fees?\s+(?:\d+\s*days?\s+)?([A-Za-z0-9._/-]+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (m.Success)
        {
            var s = m.Groups[1].Value.Trim().ToUpperInvariant();
            if (s.Any(char.IsLetter)) return s;
        }
        var m2 = System.Text.RegularExpressions.Regex.Match(comment, @"fees?\s+(?:for\s+)?([A-Za-z0-9._/-]+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (m2.Success)
        {
            var s = m2.Groups[1].Value.Trim().ToUpperInvariant();
            if (s.Any(char.IsLetter) && s != "DEBIT" && s != "CREDIT" && s != "CHARGE" && s != "FOR") return s;
        }
        return "FEES";
    }

    private static bool IsFeeDeal(string comment, string dealType, string[]? feeKeywords)
    {
        if (string.IsNullOrEmpty(comment))
        {
            return dealType.Contains("fee", StringComparison.OrdinalIgnoreCase);
        }
        if (comment.Contains("fee", StringComparison.OrdinalIgnoreCase))
            return true;
        if (feeKeywords != null && feeKeywords.Any(kw => comment.Contains(kw, StringComparison.OrdinalIgnoreCase)))
            return true;
        return dealType.Contains("fee", StringComparison.OrdinalIgnoreCase);
    }

    // ─── Deal History ──────────────────────────────────────────────────────
    public object? GetDealHistory(long fromTs, long toTs, bool excludeBalance = true, string[]? feeKeywords = null)
    {

        if (!_connected) return null;
        try
        {
            var fromUtc = DateTimeOffset.FromUnixTimeSeconds(fromTs).UtcDateTime;
            var toUtc   = DateTimeOffset.FromUnixTimeSeconds(toTs).UtcDateTime;
            var from = fromUtc;
            var to   = toUtc;
            bool hasFeeKeywords = feeKeywords != null && feeKeywords.Length > 0;
            _logger.LogInformation("[{Id}] GetDealHistory: from={From:yyyy-MM-dd} to={To:yyyy-MM-dd} exclude_balance={Excl} fee_keywords=[{Kw}]",
                Config.Id, from, to, excludeBalance, string.Join(",", feeKeywords ?? Array.Empty<string>()));

            if (IsMt5 && _mt5 != null)
            {
                var hist = _mt5.DownloadOrderHistory(from, to);
                double pnl = 0, swap = 0, fees = 0;
                int count = 0;
                int skippedBalance = 0;
                var bySymbol = new Dictionary<string, double[]>(); // [pnl, swap, fees, count, lots]
                var dealsList = new List<object>();
                var positionsList = new List<object>();
                if (hist?.Orders != null)
                {
                    foreach (var pos in hist.Orders)
                    {
                        var posTypeStr = pos.DealType.ToString().ToLower().Replace("deal", "");
                        positionsList.Add(new {
                            ticket = pos.Ticket,
                            symbol = pos.Symbol ?? "",
                            type = posTypeStr,
                            lots = Math.Round(pos.Lots, 2),
                            open_price = pos.OpenPrice,
                            close_price = pos.ClosePrice,
                            open_time = pos.OpenTime.ToString("yyyy.MM.dd HH:mm:ss"),
                            close_time = pos.CloseTime.ToString("yyyy.MM.dd HH:mm:ss"),
                            sl = pos.StopLoss,
                            tp = pos.TakeProfit,
                            profit = Math.Round(pos.Profit, 2),
                            swap = Math.Round(pos.Swap, 2),
                            commission = Math.Round(pos.Commission, 2),
                            fee = Math.Round(pos.Fee, 2),
                            comment = pos.Comment ?? ""
                        });
                    }
                }

                var ordersList = new List<object>();
                if (hist?.InternalOrders != null)
                {
                    foreach (var ord in hist.InternalOrders)
                    {
                        var ordTypeStr = ord.Type.ToString().ToLower().Replace("order", "");
                        ordersList.Add(new {
                            ticket = ord.TicketNumber,
                            symbol = ord.Symbol ?? "",
                            type = ordTypeStr,
                            lots = Math.Round(ord.Lots, 2),
                            request_lots = Math.Round(ord.RequestLots, 2),
                            price = ord.Price,
                            sl = ord.StopLoss,
                            tp = ord.TakeProfit,
                            open_time = ord.OpenTimeAsDateTime.ToString("yyyy.MM.dd HH:mm:ss"),
                            execution_time = ord.ExecutionTimeAsDateTime.ToString("yyyy.MM.dd HH:mm:ss"),
                            state = ord.State.ToString().ToLower(),
                            comment = ord.Comment ?? ""
                        });
                    }
                }

                if (hist?.InternalDeals != null)
                {
                    foreach (var deal in hist.InternalDeals)
                    {
                        var dealTypeStr = deal.Type.ToString();
                        bool isTradeType = dealTypeStr.Contains("Buy", StringComparison.OrdinalIgnoreCase)
                                        || dealTypeStr.Contains("Sell", StringComparison.OrdinalIgnoreCase);
                        bool isBalanceType = dealTypeStr.Contains("Balance", StringComparison.OrdinalIgnoreCase)
                                          || dealTypeStr.Contains("Credit", StringComparison.OrdinalIgnoreCase);

                        ulong dTicket = (ulong)deal.TicketNumber;
                        ulong dOrder = (ulong)deal.OrderTicket;
                        long dPosition = deal.PositionTicket;
                        string dTimeStr = deal.OpenTimeAsDateTime.ToString("yyyy.MM.dd HH:mm:ss");
                        string dDirection = deal.Direction.ToString().ToLower();
                        string cleanType = dealTypeStr.ToLower().Replace("deal", "");

                        if (isTradeType)
                        {
                            // Always include trade deals
                            var dealSymbol = deal.Symbol ?? "UNKNOWN";
                            var dealFees = deal.Commission + deal.Fee;
                            pnl  += deal.Profit;
                            swap += deal.Swap;
                            fees += dealFees;
                            count++;
                            if (!bySymbol.ContainsKey(dealSymbol))
                                bySymbol[dealSymbol] = new double[5];
                            bySymbol[dealSymbol][0] += deal.Profit;
                            bySymbol[dealSymbol][1] += deal.Swap;
                            bySymbol[dealSymbol][2] += dealFees;
                            bySymbol[dealSymbol][3] += 1;
                            bySymbol[dealSymbol][4] += deal.Lots;

                            dealsList.Add(new {
                                ticket = dTicket,
                                order = dOrder,
                                position = dPosition,
                                symbol = dealSymbol,
                                type = cleanType,
                                direction = dDirection,
                                lots = Math.Round(deal.Lots, 2),
                                price = deal.Price,
                                open_price = deal.OpenPrice,
                                close_price = deal.Price,
                                open_time = dTimeStr,
                                close_time = dTimeStr,
                                profit = Math.Round(deal.Profit, 2),
                                swap = Math.Round(deal.Swap, 2),
                                commission = Math.Round(deal.Commission, 2),
                                fee = Math.Round(deal.Fee, 2),
                                comment = deal.Comment ?? ""
                            });
                        }
                        else
                        {
                            // Non-trade deal (Balance, Credit, Charge, etc.)
                            var dealComment = deal.Comment ?? "";
                            bool isFee = IsFeeDeal(dealComment, dealTypeStr, feeKeywords);

                            if (isFee)
                            {
                                var feeSymbol = ExtractFeeSymbol(dealComment, deal.Symbol);
                                var feeAmount = deal.Profit + deal.Commission + deal.Fee;
                                fees += feeAmount;
                                count++;
                                if (!bySymbol.ContainsKey(feeSymbol))
                                    bySymbol[feeSymbol] = new double[5];
                                bySymbol[feeSymbol][2] += feeAmount;
                                bySymbol[feeSymbol][3] += 1;

                                bool isStorage = dealComment.Contains("storage", StringComparison.OrdinalIgnoreCase);
                                dealsList.Add(new {
                                    ticket = dTicket,
                                    order = dOrder,
                                    position = dPosition,
                                    symbol = feeSymbol,
                                    type = cleanType,
                                    direction = "",
                                    lots = 0.0,
                                    price = 0.0,
                                    open_price = 0.0,
                                    close_price = 0.0,
                                    open_time = dTimeStr,
                                    close_time = dTimeStr,
                                    profit = Math.Round(deal.Profit, 2),
                                    swap = 0.0,
                                    commission = Math.Round(deal.Commission, 2),
                                    fee = Math.Round(deal.Fee, 2),
                                    comment = dealComment,
                                    is_fee = true,
                                    fee_type = isStorage ? "storage_fee" : "fee"
                                });
                            }
                            else if (!excludeBalance)
                            {
                                dealsList.Add(new {
                                    ticket = dTicket,
                                    order = dOrder,
                                    position = dPosition,
                                    symbol = deal.Symbol ?? "",
                                    type = cleanType,
                                    direction = "",
                                    lots = 0.0,
                                    price = 0.0,
                                    open_price = 0.0,
                                    close_price = 0.0,
                                    open_time = dTimeStr,
                                    close_time = dTimeStr,
                                    profit = Math.Round(deal.Profit, 2),
                                    swap = 0.0,
                                    commission = Math.Round(deal.Commission, 2),
                                    fee = Math.Round(deal.Fee, 2),
                                    comment = dealComment,
                                    is_fee = false,
                                    fee_type = "balance"
                                });
                            }
                            else
                            {
                                skippedBalance++;
                            }
                        }

                    }
                }
                if (skippedBalance > 0)
                    _logger.LogInformation("[{Id}] GetDealHistory: skipped {Count} balance/non-fee operation(s)", Config.Id, skippedBalance);

                var bySymbolResult = new Dictionary<string, object>();
                foreach (var (sym, vals) in bySymbol)
                {
                    bySymbolResult[sym] = new {
                        pnl = Math.Round(vals[0], 2),
                        swap = Math.Round(vals[1], 2),
                        fees = Math.Round(vals[2], 2),
                        count = (int)vals[3],
                        lots = Math.Round(vals[4], 2)
                    };
                }
                return new { pnl = Math.Round(pnl, 2), swap = Math.Round(swap, 2), fees = Math.Round(fees, 2), deal_count = count, by_symbol = bySymbolResult, positions = positionsList, orders = ordersList, deals = dealsList };
            }
            else if (_mt4 != null)
            {
                var hist = _mt4.DownloadOrderHistory(from, to);
                double pnl = 0, swap = 0, fees = 0;
                int count = 0;
                var bySymbol = new Dictionary<string, double[]>(); // [pnl, swap, fees, count, lots]
                var dealsList = new List<object>();
                foreach (var order in hist)
                {
                    if (order.Type == TradingAPI.MT4Server.Op.Buy || order.Type == TradingAPI.MT4Server.Op.Sell)
                    {
                        // Trade order — always include
                        var dealSymbol = order.Symbol ?? "UNKNOWN";
                        pnl  += order.Profit;
                        swap += order.Swap;
                        fees += order.Commission;
                        count++;
                        if (!bySymbol.ContainsKey(dealSymbol))
                            bySymbol[dealSymbol] = new double[5];
                        bySymbol[dealSymbol][0] += order.Profit;
                        bySymbol[dealSymbol][1] += order.Swap;
                        bySymbol[dealSymbol][2] += order.Commission;
                        bySymbol[dealSymbol][3] += 1;
                        bySymbol[dealSymbol][4] += order.Lots;

                        dealsList.Add(new {
                            ticket = order.Ticket,
                            symbol = dealSymbol,
                            type = order.Type.ToString(),
                            lots = Math.Round(order.Lots, 2),
                            open_price = order.OpenPrice,
                            close_price = order.ClosePrice,
                            open_time = order.OpenTime.ToString("yyyy.MM.dd HH:mm:ss"),
                            close_time = order.CloseTime.ToString("yyyy.MM.dd HH:mm:ss"),
                            profit = Math.Round(order.Profit, 2),
                            swap = Math.Round(order.Swap, 2),
                            commission = Math.Round(order.Commission, 2),
                            comment = order.Comment ?? ""
                        });
                    }
                    else
                    {
                        // Non-trade order (Balance=6, Credit=7, or broker-specific Charge type)
                        var opStr = order.Type.ToString();
                        var comment = order.Comment ?? "";
                        if (!string.IsNullOrEmpty(order.Symbol)) {
                            _logger.LogInformation("[{Id}] Non-trade order with symbol: Type={Type} Symbol={Sym} Comment={Cmt} Profit={P}", Config.Id, opStr, order.Symbol, comment, order.Profit);
                        }
                        bool isFee = IsFeeDeal(comment, opStr, feeKeywords);

                        if (isFee)
                        {
                            var feeSymbol = ExtractFeeSymbol(comment, order.Symbol);
                            fees += order.Profit;
                            count++;
                            if (!bySymbol.ContainsKey(feeSymbol))
                                bySymbol[feeSymbol] = new double[5];
                            bySymbol[feeSymbol][2] += order.Profit;
                            bySymbol[feeSymbol][3] += 1;

                            bool isStorage = comment.Contains("storage", StringComparison.OrdinalIgnoreCase);
                            dealsList.Add(new {
                                ticket = order.Ticket,
                                symbol = feeSymbol,
                                type = opStr,
                                lots = 0.0,
                                open_price = 0.0,
                                close_price = 0.0,
                                open_time = order.OpenTime.ToString("yyyy.MM.dd HH:mm:ss"),
                                close_time = order.CloseTime.ToString("yyyy.MM.dd HH:mm:ss"),
                                profit = Math.Round(order.Profit, 2),
                                swap = 0.0,
                                commission = Math.Round(order.Commission, 2),
                                comment = comment,
                                is_fee = true,
                                fee_type = isStorage ? "storage_fee" : "fee"
                            });
                        }
                        else if (!excludeBalance)
                        {
                            dealsList.Add(new {
                                ticket = order.Ticket,
                                symbol = order.Symbol ?? "",
                                type = opStr,
                                lots = 0.0,
                                open_price = 0.0,
                                close_price = 0.0,
                                open_time = order.OpenTime.ToString("yyyy.MM.dd HH:mm:ss"),
                                close_time = order.CloseTime.ToString("yyyy.MM.dd HH:mm:ss"),
                                profit = Math.Round(order.Profit, 2),
                                swap = 0.0,
                                commission = Math.Round(order.Commission, 2),
                                comment = comment,
                                is_fee = false,
                                fee_type = "balance"
                            });
                        }
                    }

                }
                var bySymbolResult = new Dictionary<string, object>();
                foreach (var (sym, vals) in bySymbol)
                {
                    bySymbolResult[sym] = new {
                        pnl = Math.Round(vals[0], 2),
                        swap = Math.Round(vals[1], 2),
                        fees = Math.Round(vals[2], 2),
                        count = (int)vals[3],
                        lots = Math.Round(vals[4], 2)
                    };
                }
                return new { pnl = Math.Round(pnl, 2), swap = Math.Round(swap, 2), fees = Math.Round(fees, 2), deal_count = count, by_symbol = bySymbolResult, deals = dealsList };
            }
            return null;
        }
        catch (Exception ex)
        {
            _logger.LogError("[{Id}] GetDealHistory error: {Err}", Config.Id, ex.Message);
            return new { error = ex.Message };
        }
    }
}

// ═══════════════════════════════════════════════════════════════════════════
// Data Models
// ═══════════════════════════════════════════════════════════════════════════

public record QuoteData(string Symbol, double Bid, double Ask, double Spread, DateTime ReceivedAt);

public class PositionData
{
    public long Ticket { get; init; }
    public string Symbol { get; init; } = "";
    public string Side { get; init; } = "";
    public double Lots { get; init; }
    public double OpenPrice { get; init; }
    public string OpenTime { get; init; } = "";
    public double Profit { get; init; }
    public double Swap { get; init; }
    public string Comment { get; init; } = "";
    public double TakeProfit { get; init; }
    public double StopLoss { get; init; }
}
