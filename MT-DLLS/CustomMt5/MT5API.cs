using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using mtapi.mt5.Internal;
using mtapi.mt5.Struct;

namespace mtapi.mt5;

public class MT5API
{
	internal enum TradeAction
	{
		Buy,
		Sell,
		Close
	}

	private class HistoryRequest
	{
		public ManualResetEvent Event = new ManualResetEvent(initialState: false);

		public List<Bar> Bars = null;

		public Exception Error = null;
	}

	private readonly ConcurrentDictionary<string, byte> DirtyProfitSymbols = new ConcurrentDictionary<string, byte>();

	private int ProfitFlushScheduled;

	private DateTime LastProfitFlush;

	private readonly SemaphoreSlim ProfitUpdateGate = new SemaphoreSlim(1, 1);

	internal readonly ConcurrentDictionary<string, DateTime> ConversionQuoteMissing = new ConcurrentDictionary<string, DateTime>();

	internal static readonly TimeSpan ConversionQuoteRetry = TimeSpan.FromSeconds(60.0);

	public int ProfitUpdateIntervalMs = 100;

	private readonly ConcurrentDictionary<string, DateTime> ProfitIssueLogged = new ConcurrentDictionary<string, DateTime>();

	private static readonly TimeSpan ProfitIssueLogInterval = TimeSpan.FromMinutes(10.0);

	private DateTime LastCalcMargin;

	public static Func<IPAddress, bool> ConnectAddressFilter;

	public static int DefaultConnectTimeout = 30000;

	private const int GI_SIZE = 3160;

	private const int GI_TYPE = 0;

	private const int GI_NAME = 128;

	private const int GI_CURRENCY = 512;

	private const int GI_ACCMETHOD = 580;

	private const int GI_LEVERAGE = 584;

	private const int GI_DEPOSIT = 588;

	private const int GI_FLAGS = 596;

	private const int AGREE_SIZE = 1284;

	private static readonly byte[] DemoCommonKey = new byte[16]
	{
		100, 60, 67, 87, 51, 157, 232, 190, 25, 216,
		13, 9, 138, 170, 59, 162
	};

	private const short DEMO_CLIENT_BUILD = 5500;

	private const short SIGNATURE_QM = 20813;

	public static short LastServerBuild;

	internal ConcurrentDictionary<OnOrderProgress, byte> ProgressWaiters = new ConcurrentDictionary<OnOrderProgress, byte>();

	internal ConcurrentDictionary<OnOrderUpdate, byte> UpdateWaiters = new ConcurrentDictionary<OnOrderUpdate, byte>();

	public int ExecutionTimeout = 30000;

	public PlacedType PlacedType = PlacedType.Manually;

	private static int RequestId = 1;

	private static readonly object RequestIdLock = new object();

	public string LoginIdPath = "http://loginid-mt5.mtapi.io";

	public int LoginIdWebServerTimeout = 30000;

	public string ApiKey = "5a5a59f3-c4a1-4150-91b0-f823427ad3ca";

	public string CheckLoginIdUrl = "https://lic5.mtapi.io";

	public bool EncryptLicenseCalls = true;

	public string LicenseEncKid = null;

	public string LicenseEncPublicKeyModulus = null;

	public string LicenseEncPublicKeyExponent = null;

	public bool Fb80SendSuccessIsPlaced = true;

	public bool UseFb80Handshake = true;

	public int ExpectedServerBuild = 0;

	public bool Fb80RequestSymbols = true;

	public string[] ExLoginManagers;

	public string[] ExLoginProxies;

	public bool DisallowLocalConnections = false;

	public bool UseConnectTask = true;

	public bool ProxyEnable;

	public string ProxyHost;

	public int ProxyPort;

	public string ProxyUser;

	public string ProxyPassword;

	public ProxyTypes ProxyType;

	private byte[] _CommonKey;

	public int GetQuoteTimeoutMs = 10000;

	public int ProcessEventTimeoutMs = 30000;

	public int DownloadOrderHistoryTimeout = 30000;

	public readonly Symbols Symbols;

	private ConcurrentDictionary<string, OrderProfit.TickValues> _lastTickValues;

	private byte[] HardId;

	internal ConcurrentDictionary<long, int> RequestIds = new ConcurrentDictionary<long, int>();

	public int NoServerMessagesTimeout = 30000;

	private double _AccountProfit;

	private double _AccountMargin;

	public DateTime LastServerMessageTime = DateTime.Now;

	internal Logger Log;

	internal CmdHandler CmdHandler;

	internal Connection Connection;

	internal Subscriber Subscriber;

	internal OpenedClosedOrders Orders;

	internal OrderHistory OrderHistory;

	internal Mail Mail;

	internal OrderBook OrderBook;

	internal OrderProfit OrderProfit;

	internal Connector Connector;

	internal ConnectorTask ConnectorTask;

	public string Server;

	private OrderHistoryEventArgsInternal DownloadedOrderHistory = new OrderHistoryEventArgsInternal();

	private object OrdHistLock = new object();

	private DateTime LastOrdHistResp;

	private DateTime OrderHistoryFrom;

	private DateTime OrderHistoryTo;

	private bool OrderHistoryRequestedByMonth;

	private int OrderHistoryRequestCount;

	private ConcurrentDictionary<byte, byte> DownloadOrderHistoryRunning = new ConcurrentDictionary<byte, byte>();

	public int ConnectTimeout = DefaultConnectTimeout;

	public int ConnectTimeoutForOneClusterMember = 20000;

	public bool ConnectToNearestByPing = false;

	public int PingTimeoutMs = 3000;

	private ConcurrentDictionary<string, AsyncBroadcastEvent> GetQuoteEvents = new ConcurrentDictionary<string, AsyncBroadcastEvent>();

	private ConcurrentDictionary<string, HistoryRequest> ActiveRequests = new ConcurrentDictionary<string, HistoryRequest>();

	private ConcurrentDictionary<string, ManualResetEvent> DownloadQuoteHistoryLock = new ConcurrentDictionary<string, ManualResetEvent>();

	internal volatile TaskCompletionSource<Msg> ChangePasswordResult;

	private static readonly ConditionalWeakTable<MT5API, TimesAndSalesManager> TimesAndSalesManagers = new ConditionalWeakTable<MT5API, TimesAndSalesManager>();

	internal ConcurrentDictionary<string, TickHistReq> TickHistRequests = new ConcurrentDictionary<string, TickHistReq>();

	public AccountRec Account { get; internal set; }

	public string OtpPassword { get; set; } = null;


	public DateTime ConnectTime { get; internal set; }

	public bool ProcessServerMessagesInThread { get; set; } = false;


	public string Id { get; set; }

	public string Host { get; set; }

	public int Port { get; set; }

	public byte[] PfxFile { get; set; }

	public string PfxFilePassword { get; set; }

	public byte[] CommonKey
	{
		get
		{
			return _CommonKey;
		}
		set
		{
			if (value != null && value.Length != 15)
			{
				throw new ArgumentException("CommonKey must be 15 bytes length");
			}
			_CommonKey = value;
		}
	}

	internal ConcurrentDictionary<string, OrderProfit.TickValues> LastTickValues => LazyInitializer.EnsureInitialized(ref _lastTickValues);

	public DateTime LastQuoteTime { get; internal set; }

	public DateTime ServerTime => DateTime.UtcNow.AddMinutes(ServerDetails.Key.TimeZone).AddHours(ServerDetails.Key.DST);

	public byte[] HardwareId
	{
		get
		{
			return HardId;
		}
		set
		{
			if (value != null)
			{
				if (value.Length != 16)
				{
					throw new ArgumentException("HardwaredId should be 16 bytes length");
				}
				value[0] = 0;
				for (int i = 1; i < 16; i++)
				{
					value[0] += value[i];
				}
			}
			HardId = value;
		}
	}

	public ulong SoftwareId { get; set; }

	public int ServerTimeZoneInMinutes => ServerDetails.Key.TimeZone + ServerDetails.Key.DST * 60;

	internal KeyValuePair<ServerRec, KeyValuePair<AccessInfo, AddressRec[]>[]> ServerDetails { get; set; } = default(KeyValuePair<ServerRec, KeyValuePair<AccessInfo, AddressRec[]>[]>);


	public ServerRec ClusterSummary
	{
		get
		{
			if (ServerDetails.Equals(default(KeyValuePair<ServerRec, KeyValuePair<AccessInfo, AddressRec[]>[]>)))
			{
				return null;
			}
			return ServerDetails.Key;
		}
	}

	public Dictionary<AccessInfo, AddressRec[]> ClusterMembers
	{
		get
		{
			if (ServerDetails.Equals(default(KeyValuePair<ServerRec, KeyValuePair<AccessInfo, AddressRec[]>[]>)))
			{
				return null;
			}
			Dictionary<AccessInfo, AddressRec[]> dictionary = new Dictionary<AccessInfo, AddressRec[]>();
			KeyValuePair<AccessInfo, AddressRec[]>[] value = ServerDetails.Value;
			for (int i = 0; i < value.Length; i++)
			{
				KeyValuePair<AccessInfo, AddressRec[]> keyValuePair = value[i];
				dictionary.Add(keyValuePair.Key, keyValuePair.Value);
			}
			return dictionary;
		}
	}

	public string AccountCurrency => Symbols.Base.Currency;

	public short ServerBuild
	{
		get
		{
			if (Connection == null)
			{
				throw new ConnectException("Not connected");
			}
			return Connection.TradeBuild;
		}
	}

	public string AccountCompanyName
	{
		get
		{
			if (Symbols.Base == null)
			{
				throw new ConnectException("Not connected");
			}
			return Symbols.Base.CompanyName;
		}
	}

	public AccMethod AccountMethod
	{
		get
		{
			if (Symbols.Base == null)
			{
				throw new ConnectException("Not connected");
			}
			return Symbols.Base.AccMethod;
		}
	}

	public double AccountProfit => _AccountProfit;

	public double AccountMargin => _AccountMargin;

	public double MarginLevel
	{
		get
		{
			if (AccountMargin == 0.0)
			{
				return 0.0;
			}
			return AccountEquity / AccountMargin * 100.0;
		}
	}

	public double AccountFreeMargin => AccountEquity - AccountMargin;

	public double AccountEquity => Account.Balance + AccountProfit + Account.Credit;

	public bool Connected
	{
		get
		{
			CmdHandler cmdHandler = CmdHandler;
			if (cmdHandler == null)
			{
				return false;
			}
			if (!cmdHandler.GotAccountInfo)
			{
				return false;
			}
			if (cmdHandler.Cts.IsCancellationRequested)
			{
				return false;
			}
			Connection connection = Connection;
			if (connection == null)
			{
				return false;
			}
			Socket sock = connection.Sock;
			if (sock == null)
			{
				return false;
			}
			if (!sock.Connected)
			{
				return false;
			}
			return cmdHandler.Running;
		}
	}

	public ulong User { get; set; }

	public string Password { get; set; }

	public int Build { get; set; } = 6207;


	public bool EnableAllOrderUpdates { get; set; } = false;


	public bool IsInvestor
	{
		get
		{
			if (Account == null)
			{
				return false;
			}
			int num = 8;
			if ((Account.TradeFlags & num) != 0)
			{
				return true;
			}
			return false;
		}
	}

	public bool IsTradeDisableOnServer
	{
		get
		{
			if (Account == null)
			{
				return false;
			}
			int num = 4;
			if ((Account.TradeFlags & num) != 0)
			{
				return true;
			}
			return false;
		}
	}

	public bool IsNotConfirmedAccount
	{
		get
		{
			if (Account == null)
			{
				return false;
			}
			int num = 512;
			if ((Account.TradeFlags & num) != 0)
			{
				return true;
			}
			return false;
		}
	}

	public bool IsTradeAllowed => !IsInvestor && !IsTradeDisableOnServer && !IsNotConfirmedAccount && (Symbols.Base.s9C & 0x10) == 0;

	public List<MailMessage> Mails => Mail.Messages;

	private TimesAndSalesManager TimesAndSales => TimesAndSalesManagers.GetValue(this, (MT5API api) => new TimesAndSalesManager(api));

	public event OnQuote OnQuote;

	public event OnOrderHistory OnOrderHistory;

	public event OnOrderUpdate OnOrderUpdate;

	public event OnSymbolUpdate OnSymbolUpdate;

	public event OnConnectProgress OnConnectProgress;

	public event OnSymbolsUpdate OnSymbolsUpdate;

	public event OnOrderProgress OnOrderProgress;

	public event OnQuoteHistory OnQuoteHistory;

	public event OnTickHistory OnTickHistory;

	public event OnMail OnMail;

	public event OnOrderBook OnOrderBook;

	public event OnTimesAndSales OnTimesAndSales;

	public event OnTimesAndSalesHistory OnTimesAndSalesHistory;

	public void UpdateProfits(Quote quote = null)
	{
		UpdateOrderProfits((quote == null) ? null : new HashSet<string> { quote.Symbol }).Wait();
		UpdateAccountProfit();
		CalcMarginAsync(force: true).Wait();
	}

	public async Task UpdateProfitsAsync(Quote quote = null)
	{
		if (quote != null && ProfitUpdateIntervalMs > 0)
		{
			DirtyProfitSymbols[quote.Symbol] = 0;
			if (Interlocked.CompareExchange(ref ProfitFlushScheduled, 1, 0) != 0)
			{
				return;
			}
			int wait = ProfitUpdateIntervalMs - (int)DateTime.UtcNow.Subtract(LastProfitFlush).TotalMilliseconds;
			if (wait > 0)
			{
				await Task.Delay(wait).ConfigureAwait(continueOnCapturedContext: false);
			}
			Interlocked.Exchange(ref ProfitFlushScheduled, 0);
			HashSet<string> symbols = new HashSet<string>();
			foreach (string symbol in DirtyProfitSymbols.Keys)
			{
				if (DirtyProfitSymbols.TryRemove(symbol, out var _))
				{
					symbols.Add(symbol);
				}
			}
			if (symbols.Count != 0)
			{
				LastProfitFlush = DateTime.UtcNow;
				await RunProfitUpdate(symbols, forceMargin: false).ConfigureAwait(continueOnCapturedContext: false);
			}
		}
		else
		{
			await RunProfitUpdate((quote == null) ? null : new HashSet<string> { quote.Symbol }, quote == null).ConfigureAwait(continueOnCapturedContext: false);
		}
	}

	private async Task RunProfitUpdate(HashSet<string> symbols, bool forceMargin)
	{
		await ProfitUpdateGate.WaitAsync().ConfigureAwait(continueOnCapturedContext: false);
		try
		{
			await UpdateOrderProfits(symbols);
			UpdateAccountProfit();
			await CalcMarginAsync(forceMargin);
		}
		catch (Exception ex2)
		{
			Exception ex = ex2;
			LogProfitIssue(ex.GetType().Name, ex);
		}
		finally
		{
			ProfitUpdateGate.Release();
		}
	}

	private void LogProfitIssue(string cause, Exception ex = null)
	{
		string key = cause + " " + ex?.Message;
		DateTime utcNow = DateTime.UtcNow;
		if (!ProfitIssueLogged.TryGetValue(key, out var value) || !(utcNow - value < ProfitIssueLogInterval))
		{
			ProfitIssueLogged[key] = utcNow;
			Logger log = Log;
			TimeSpan profitIssueLogInterval = ProfitIssueLogInterval;
			log.warn(new Exception($"Profit/margin update: {cause} (repeats muted for {profitIssueLogInterval.TotalMinutes} min)", ex), this);
		}
	}

	private string UnpricedOrderCause(Order order)
	{
		if (string.IsNullOrEmpty(order.Symbol))
		{
			return $"order {order.Ticket} has no symbol";
		}
		if (!Symbols.Exist(order.Symbol))
		{
			return $"order {order.Ticket}: symbol {order.Symbol} not found";
		}
		return null;
	}

	private void UpdateAccountProfit()
	{
		double num = 0.0;
		Order[] openedOrders = GetOpenedOrders();
		Order[] array = openedOrders;
		foreach (Order order in array)
		{
			if (order.DealInternalIn == null)
			{
				continue;
			}
			try
			{
				if (order.Commission > 0.0 && Symbols.Exist(order.Symbol))
				{
					order.Commission = CommissionOrZero(order.Commission, order.OpenPrice, Symbols.GetInfo(order.Symbol).Digits, GetTickSize(order.Symbol));
					if (order.DealInternalIn != null)
					{
						order.DealInternalIn.Commission = CommissionOrZero(order.DealInternalIn.Commission, order.DealInternalIn.OpenPrice, Symbols.GetInfo(order.Symbol).Digits, GetTickSize(order.Symbol));
					}
				}
			}
			catch
			{
			}
			num += order.Profit + order.Commission + order.Swap;
		}
		_AccountProfit = num;
	}

	private static bool NearlyEqual(double a, double b, double tol)
	{
		return Math.Abs(a - b) <= tol;
	}

	private static double CommissionOrZero(double commission, double openPrice, int symbolDigits, double tickSize)
	{
		int num = DigitsBeforePoint(openPrice);
		double tol = ((num > 4) ? 5000.0 : ((num > 3) ? 500.0 : ((num > 2) ? 50.0 : ((num <= 1) ? (100.0 * Math.Pow(10.0, -Math.Max(symbolDigits, 0))) : 5.0))));
		if (NearlyEqual(commission, openPrice, tol))
		{
			return 0.0;
		}
		if (Math.Abs(commission) < 1E-08)
		{
			return 0.0;
		}
		return commission;
	}

	private static int DigitsBeforePoint(double value)
	{
		value = Math.Abs(value);
		if (value < 1.0)
		{
			return 1;
		}
		return (int)Math.Floor(Math.Log10(value)) + 1;
	}

	public double UpdateAccountProfit(List<Order> orders)
	{
		double num = 0.0;
		foreach (Order order in orders)
		{
			if (order.DealInternalIn == null)
			{
				continue;
			}
			try
			{
				if (order.Commission > 0.0 && Symbols.Exist(order.Symbol))
				{
					order.Commission = CommissionOrZero(order.Commission, order.OpenPrice, Symbols.GetInfo(order.Symbol).Digits, GetTickSize(order.Symbol));
					if (order.DealInternalIn != null)
					{
						order.DealInternalIn.Commission = CommissionOrZero(order.DealInternalIn.Commission, order.DealInternalIn.OpenPrice, Symbols.GetInfo(order.Symbol).Digits, GetTickSize(order.Symbol));
					}
				}
			}
			catch
			{
			}
			num += order.Profit + order.Commission + order.Swap;
		}
		_AccountProfit = num;
		return num;
	}

	private async Task UpdateOrderProfits(HashSet<string> symbols)
	{
		Order[] openedOrders = GetOpenedOrders();
		foreach (Order item in openedOrders)
		{
			string unpriced = UnpricedOrderCause(item);
			if (unpriced != null)
			{
				LogProfitIssue(unpriced + ", profit skipped");
				continue;
			}
			if (symbols != null)
			{
				if ((item.OrderType == OrderType.Buy || item.OrderType == OrderType.Sell) && !Subscriber.Subscribed(item.Symbol))
				{
					Subscriber.Subscribe(item.Symbol);
				}
				if (!symbols.Contains(item.Symbol))
				{
					SymbolInfo info = Symbols.GetInfo(item.Symbol);
					string baseCurrency = Symbols.Base.Currency;
					bool converts = false;
					foreach (string ticked in symbols)
					{
						if (!string.IsNullOrEmpty(info.ProfitCurrency) && !string.IsNullOrEmpty(baseCurrency) && ticked.Contains(info.ProfitCurrency) && ticked.Contains(baseCurrency))
						{
							converts = true;
							break;
						}
					}
					if (!converts)
					{
						continue;
					}
				}
			}
			if (item.OrderType == OrderType.Buy || item.OrderType == OrderType.Sell)
			{
				await Subscriber.ResubscribeIfStale(item.Symbol);
				Quote q = await GetQuoteInternal(item.Symbol, GetQuoteTimeoutMs);
				if (q != null)
				{
					await OrderProfit.Update(item, q.Bid, q.Ask);
				}
			}
		}
	}

	internal async Task CalcMarginAsync(bool force)
	{
		if (force || !(DateTime.Now.Subtract(LastCalcMargin).TotalMilliseconds < 500.0))
		{
			LastCalcMargin = DateTime.Now;
			_AccountMargin = await CalcMargin(GetOpenedOrders());
		}
	}

	private async Task<double> CalcMargin(Order[] orders, int extraDigits = 0)
	{
		int digits = (Symbols.Base?.Digits ?? 2) + extraDigits;
		Dictionary<string, SymbolMargin> syms = new Dictionary<string, SymbolMargin>();
		foreach (Order order in orders)
		{
			string unpriced = UnpricedOrderCause(order);
			if (unpriced != null)
			{
				LogProfitIssue(unpriced + ", margin skipped");
				continue;
			}
			if (!syms.ContainsKey(order.Symbol))
			{
				syms.Add(order.Symbol, new SymbolMargin(this, order.Symbol, digits));
			}
			if (order.DealInternalIn != null)
			{
				DealInternal deal = new DealInternal
				{
					Volume = order.Volume,
					Price = order.DealInternalIn.Price,
					OpenPrice = order.DealInternalIn.OpenPrice,
					VolumeRate = order.DealInternalIn.VolumeRate,
					Type = order.DealInternalIn.Type
				};
				syms[order.Symbol].AcceptDeal(deal);
			}
			else if (order.OrderInternal != null)
			{
				await syms[order.Symbol].AcceptOrder(order.OrderInternal, bOrder: false);
			}
		}
		double sum = 0.0;
		Dictionary<FloatingLeverageRule, List<SymbolMargin>> groups = new Dictionary<FloatingLeverageRule, List<SymbolMargin>>();
		foreach (SymbolMargin item in syms.Values)
		{
			double margin = await item.GetTradeMargin();
			if (item.IsGroupLeverage)
			{
				if (!groups.TryGetValue(item.LeverageRule, out var list))
				{
					FloatingLeverageRule leverageRule = item.LeverageRule;
					List<SymbolMargin> value;
					list = (value = new List<SymbolMargin>());
					groups.Add(leverageRule, value);
				}
				list.Add(item);
				list = null;
			}
			else
			{
				sum = SymbolMargin.Round(sum + margin, digits);
			}
		}
		foreach (KeyValuePair<FloatingLeverageRule, List<SymbolMargin>> group in groups)
		{
			sum = SymbolMargin.Round(sum + SymbolMargin.GetGroupTradeMargin(group.Key, group.Value, digits), digits);
		}
		return sum;
	}

	public async Task<double> RequiredMargin(string symbol, double lots, DealType type = DealType.DealBuy, double price = 0.0)
	{
		if (string.IsNullOrEmpty(symbol))
		{
			throw new InvalidSymbolException("Cannot calculate required margin: symbol is empty");
		}
		if (!Symbols.Exist(symbol))
		{
			throw new InvalidSymbolException("Cannot calculate required margin: symbol not found: " + symbol);
		}
		if (price == 0.0)
		{
			price = ((type != 0) ? (await GetQuoteAsync(symbol, GetQuoteTimeoutMs)).Bid : (await GetQuoteAsync(symbol, GetQuoteTimeoutMs)).Ask);
		}
		new Dictionary<string, SymbolMargin>();
		Order order = new Order
		{
			Symbol = symbol,
			Lots = lots,
			DealType = type
		};
		string margin_currency = Symbols.GetInfo(symbol).MarginCurrency;
		string account_currency = ((AccountCurrency == "USC") ? "USD" : ((AccountCurrency == "EUC") ? "EUR" : AccountCurrency));
		if (string.IsNullOrEmpty(margin_currency))
		{
			throw new InvalidSymbolException("Cannot calculate required margin: " + symbol + ": margin currency unknown");
		}
		SymbolMargin rates = new SymbolMargin(this, symbol, Symbols.Base?.Digits ?? 2);
		double num = ((type != 0) ? (await rates.GetBidProfitRate(margin_currency, account_currency, price)) : (await rates.GetAskProfitRate(margin_currency, account_currency, price)));
		double volumeRate = num;
		if (!(volumeRate > 0.0) || double.IsInfinity(volumeRate))
		{
			throw new Exception("Cannot calculate required margin: no " + margin_currency + " to " + account_currency + " rate");
		}
		ulong volume = (ulong)Math.Round(lots * 100000000.0);
		if (Symbols.GetInfo(symbol).CalcMode == CalculationMode.Collateral)
		{
			order.DealInternalIn = new DealInternal
			{
				Symbol = symbol,
				Volume = volume,
				Price = price,
				OpenPrice = price,
				VolumeRate = volumeRate,
				Type = type
			};
		}
		else
		{
			order.OrderInternal = new OrderInternal
			{
				Type = ((type != 0) ? OrderType.Sell : OrderType.Buy),
				RequestVolume = volume,
				Price = price,
				OpenPrice = price,
				ProfitRate = volumeRate
			};
		}
		bool cent = AccountCurrency == "USC" || AccountCurrency == "EUC";
		int extraDigits = (cent ? 2 : 0);
		Order[] orders = GetOpenedOrders();
		double before = await CalcMargin(orders, extraDigits);
		Array.Resize(ref orders, orders.Length + 1);
		orders[^1] = order;
		double res = await CalcMargin(orders, extraDigits) - before;
		if (cent)
		{
			res *= 100.0;
		}
		return SymbolMargin.Round(res, Symbols.Base?.Digits ?? 2);
	}

	public double CalculateOrderProfit(string symbol, double openPrice, double closePrice, double lots, bool buy)
	{
		Order order = new Order
		{
			Symbol = symbol,
			OpenPrice = openPrice,
			ClosePrice = closePrice,
			Lots = lots
		};
		if (buy)
		{
			order.OrderType = OrderType.Buy;
		}
		else
		{
			order.OrderType = OrderType.Sell;
		}
		order.DealInternalIn = new DealInternal
		{
			Symbol = symbol,
			Price = openPrice,
			OpenPrice = openPrice,
			Type = ((!buy) ? DealType.DealSell : DealType.DealBuy),
			Volume = (ulong)Math.Round(lots * 100000000.0, 0)
		};
		OrderProfit.Update(order, closePrice, closePrice).Wait();
		return order.Profit;
	}

	internal static IPAddress NormalizeAddress(IPAddress ip)
	{
		return (ip != null && ip.IsIPv4MappedToIPv6) ? ip.MapToIPv4() : ip;
	}

	public static AccountAnswer RequestDemoAccount(AccountRequest req, string host, int port)
	{
		return RequestDemoAccount(req, host, port, null, 0, null, null, ProxyTypes.Socks5);
	}

	public static AccountAnswer RequestDemoAccount(AccountRequest req, string host, int port, string proxyHost, int proxyPort, string proxyUser, string proxyPassword, ProxyTypes proxyType, string depositCurrency = "USD", string companyName = "")
	{
		bool hedge = false;
		List<DemoGroup> list = DiscoverDemoGroups(host, port, proxyHost, proxyPort, proxyUser, proxyPassword, proxyType, companyName);
		if (list.Count > 0)
		{
			DemoGroup demoGroup = ((!string.IsNullOrEmpty(req.AccType)) ? SelectGroupByType(list, req.AccType) : SelectGroup(list, depositCurrency, hedge));
			if (demoGroup == null)
			{
				StringBuilder stringBuilder = new StringBuilder();
				foreach (DemoGroup item in list)
				{
					stringBuilder.Append("\n  ").Append(item);
				}
				string text = ((!string.IsNullOrEmpty(req.AccType)) ? ("account type '" + req.AccType + "'") : ("currency '" + depositCurrency + "'"));
				throw new Exception("No selectable demo group for " + text + ". Available:" + stringBuilder);
			}
			req.AccType = demoGroup.Type;
			if (req.Deposit == 0.0)
			{
				req.Deposit = ((demoGroup.Deposit != 0.0) ? demoGroup.Deposit : 10000.0);
			}
			if (req.Leverage == 0)
			{
				req.Leverage = ((demoGroup.Leverage != 0) ? demoGroup.Leverage : 100);
			}
		}
		else if (string.IsNullOrEmpty(req.AccType))
		{
			throw new Exception("No demo groups advertised by " + host + ":" + port + " (company='" + companyName + "'). Pass the broker's exact company name, or set req.AccType explicitly.");
		}
		return CreateDemoAccount(req, host, port, proxyHost, proxyPort, proxyUser, proxyPassword, proxyType);
	}

	public static List<DemoGroup> DiscoverDemoGroups(string host, int port, string proxyHost, int proxyPort, string proxyUser, string proxyPassword, ProxyTypes proxyType, string companyName = "")
	{
		Connection connection = OpenConnection(host, port, proxyHost, proxyPort, proxyUser, proxyPassword, proxyType);
		try
		{
			byte[] array = new byte[34];
			array[0] = (byte)DateTime.Now.Ticks;
			array[1] = 65;
			BitConverter.GetBytes((short)5500).CopyTo(array, 2);
			BitConverter.GetBytes((short)20813).CopyTo(array, 4);
			BitConverter.GetBytes(0uL).CopyTo(array, 6);
			DemoCommonKey.CopyTo(array, 14);
			BitConverter.GetBytes(new Random().Next()).CopyTo(array, 30);
			SendPacket(connection, 0, array);
			BuildRec buildRec = RecvBuildRec(connection);
			short num = (LastServerBuild = buildRec.Build);
			List<byte> list = new List<byte>();
			list.Add(77);
			list.Add(76);
			AddWStringZ(list, companyName);
			list.Add(75);
			list.Add(93);
			if (num >= 2692)
			{
				list.Add(61);
			}
			SendPacket(connection, 12, list.ToArray(), encrypt: false);
			byte[] cfg = RecvConfig(connection, 12);
			return ParseGroups(cfg);
		}
		finally
		{
			connection.Close();
		}
	}

	private static AccountAnswer CreateDemoAccount(AccountRequest req, string host, int port, string proxyHost, int proxyPort, string proxyUser, string proxyPassword, ProxyTypes proxyType)
	{
		req.Random = (byte)DateTime.Now.Ticks;
		req.Type = 0;
		req.Revision = 5500;
		req.Signature = 20813;
		req.Time = (int)ConvertTo.Long(DateTime.Now);
		req.Key = DemoCommonKey;
		req.Flags = 1;
		req.RanddomTail = new byte[32];
		OutBuf outBuf = new OutBuf();
		outBuf.Add(req.Random);
		outBuf.Add(req.Type);
		outBuf.Add(req.Revision);
		outBuf.Add(req.Signature);
		outBuf.Add(req.Key);
		outBuf.Add(req.Time);
		outBuf.Add(req.UserName, 64);
		outBuf.Add(req.AccType, 32);
		outBuf.Add(req.s19A, 16);
		outBuf.Add(req.Country, 16);
		outBuf.Add(req.City, 16);
		outBuf.Add(req.State, 16);
		outBuf.Add(req.ZipCode, 8);
		outBuf.Add(req.Address, 64);
		outBuf.Add(req.Phone, 16);
		outBuf.Add(req.Email, 32);
		outBuf.Add(req.CompanyName, 32);
		outBuf.Add(req.Deposit);
		outBuf.Add(req.Leverage);
		outBuf.Add(req.LanguageId);
		outBuf.Add(req.UtmCampaign, 16);
		outBuf.Add(req.Flags);
		outBuf.Add(req.PushID);
		outBuf.Add(req.NetAddr, 20);
		outBuf.Add(req.AgreeFlags);
		outBuf.Add(req.RanddomTail, 32);
		Connection connection = OpenConnection(host, port, proxyHost, proxyPort, proxyUser, proxyPassword, proxyType);
		try
		{
			SendPacket(connection, 4, outBuf.ToArray());
			byte[] result = connection.Receive(9).Result;
			PacketHdr packetHdr = UDT.ReadStruct<PacketHdr>(result, 0, 9);
			if (packetHdr.Type != 4)
			{
				throw new Exception("hdr.Type != 4");
			}
			byte[] buf = Crypt.EasyDecrypt(connection.Receive(packetHdr.PacketSize).Result);
			InBuf inBuf = new InBuf(buf, 0);
			AccountAnswer accountAnswer = new AccountAnswer
			{
				s0 = inBuf.Int(),
				Status = (Msg)inBuf.Int(),
				Login = inBuf.ULong(),
				Password = ConvertTo.String(inBuf.Bytes(32)),
				Investor = ConvertTo.String(inBuf.Bytes(32))
			};
			if (accountAnswer.Status != 0)
			{
				throw new ServerException(accountAnswer.Status);
			}
			return accountAnswer;
		}
		finally
		{
			connection.Close();
		}
	}

	private static DemoGroup SelectGroupByType(List<DemoGroup> groups, string want)
	{
		if (string.IsNullOrEmpty(want))
		{
			return null;
		}
		DemoGroup result = null;
		foreach (DemoGroup group in groups)
		{
			string text = group.Type ?? "";
			int num = text.LastIndexOf('\\');
			if (num >= 0)
			{
				text = text.Substring(num + 1);
			}
			if (string.Equals(group.Name, want, StringComparison.OrdinalIgnoreCase) || string.Equals(group.Type, want, StringComparison.OrdinalIgnoreCase) || string.Equals(text, want, StringComparison.OrdinalIgnoreCase))
			{
				if ((group.Flags & 0xC) == 0)
				{
					return group;
				}
				result = group;
			}
		}
		return result;
	}

	private static DemoGroup SelectGroup(List<DemoGroup> groups, string currency, bool hedge)
	{
		DemoGroup demoGroup = null;
		foreach (DemoGroup group in groups)
		{
			if ((group.Flags & 0xC) == 0 && string.Equals(group.Currency, currency, StringComparison.OrdinalIgnoreCase))
			{
				bool flag = group.AccMethod == 1;
				if (flag == hedge)
				{
					return group;
				}
				if (demoGroup == null)
				{
					demoGroup = group;
				}
			}
		}
		return demoGroup;
	}

	private static Connection OpenConnection(string host, int port, string proxyHost, int proxyPort, string proxyUser, string proxyPassword, ProxyTypes proxyType)
	{
		bool flag = !string.IsNullOrEmpty(proxyHost);
		MT5API mT5API = (flag ? new MT5API(0uL, "", host, port, proxyHost, proxyPort, proxyUser, proxyPassword, proxyType) : new MT5API(0uL, "", host, port));
		mT5API.Build = 5500;
		Connection connection = new Connection(mT5API);
		CancellationToken token = new CancellationTokenSource(TimeSpan.FromMilliseconds(mT5API.ConnectTimeout)).Token;
		if (flag)
		{
			connection.Connect(host, port, proxyHost, proxyPort, proxyUser, proxyPassword, proxyType, token).Wait();
		}
		else
		{
			connection.Connect(host, port, token).Wait();
		}
		return connection;
	}

	private static void SendPacket(Connection con, byte type, byte[] body, bool encrypt = true)
	{
		byte[] array = (encrypt ? Crypt.EasyCrypt((byte[])body.Clone()) : body);
		byte[] array2 = new byte[9 + array.Length];
		array2[0] = type;
		BitConverter.GetBytes(array.Length).CopyTo(array2, 1);
		BitConverter.GetBytes((ushort)0).CopyTo(array2, 5);
		BitConverter.GetBytes((ushort)2).CopyTo(array2, 7);
		array.CopyTo(array2, 9);
		con.Send(array2).Wait();
	}

	private static BuildRec RecvBuildRec(Connection con)
	{
		byte[] result = con.Receive(9).Result;
		PacketHdr packetHdr = UDT.ReadStruct<PacketHdr>(result, 0, 9);
		if (packetHdr.Type != 0 || packetHdr.PacketSize != 32)
		{
			throw new Exception("expected build record (type 0, size 32), got type " + packetHdr.Type + " size " + packetHdr.PacketSize);
		}
		byte[] data = Crypt.EasyDecrypt(con.Receive(packetHdr.PacketSize).Result);
		BuildRec buildRec = UDT.ReadStruct<BuildRec>(data, 0, 32);
		if (buildRec.StatusCode != 0)
		{
			throw new ServerException(buildRec.StatusCode);
		}
		return buildRec;
	}

	private static byte[] RecvConfig(Connection con, byte wantType)
	{
		List<byte> list = new List<byte>();
		PacketHdr packetHdr;
		do
		{
			byte[] result = con.Receive(9).Result;
			packetHdr = UDT.ReadStruct<PacketHdr>(result, 0, 9);
			byte[] array = ((packetHdr.PacketSize > 0) ? con.Receive(packetHdr.PacketSize).Result : new byte[0]);
			if (packetHdr.Type == wantType)
			{
				if (((uint)packetHdr.Flags & (true ? 1u : 0u)) != 0)
				{
					InBuf inBuf = new InBuf(array, 0);
					int maxSize = inBuf.Int();
					int count = inBuf.Int();
					array = Decompressor.Decompress(inBuf.Bytes(count), maxSize);
				}
				list.AddRange(array);
			}
		}
		while ((packetHdr.Flags & 2) == 0);
		return list.ToArray();
	}

	private static List<DemoGroup> ParseGroups(byte[] cfg)
	{
		List<DemoGroup> list = new List<DemoGroup>();
		InBuf inBuf = new InBuf(cfg, 0);
		while (inBuf.Left >= 4)
		{
			if (inBuf.Int() != 0)
			{
				continue;
			}
			if (inBuf.Left < 1)
			{
				break;
			}
			switch (inBuf.Byte())
			{
			case 61:
			case 75:
				ReadWStringZ(inBuf);
				break;
			case 77:
				if (inBuf.Left >= 4)
				{
					inBuf.Int();
				}
				break;
			case 93:
				if (inBuf.Left >= 8)
				{
					inBuf.Bytes(8);
				}
				break;
			case 76:
			{
				if (inBuf.Left < 4)
				{
					return list;
				}
				int num = inBuf.Int();
				for (int i = 0; i < num; i++)
				{
					if (inBuf.Left < 3160)
					{
						break;
					}
					byte[] array = inBuf.Bytes(3160);
					DemoGroup demoGroup = new DemoGroup
					{
						Type = WStr(array, 0, 64),
						Name = WStr(array, 128, 64),
						Currency = WStr(array, 512, 32),
						AccMethod = BitConverter.ToInt32(array, 580),
						Leverage = BitConverter.ToInt32(array, 584),
						Deposit = BitConverter.ToDouble(array, 588),
						Flags = BitConverter.ToUInt32(array, 596)
					};
					if (demoGroup.Type != null && demoGroup.Type.IndexOf("demo", StringComparison.OrdinalIgnoreCase) >= 0)
					{
						list.Add(demoGroup);
					}
					if (inBuf.Left < 4)
					{
						return list;
					}
					int num2 = inBuf.Int();
					for (int j = 0; j < num2; j++)
					{
						if (inBuf.Left < 1284)
						{
							break;
						}
						inBuf.Bytes(1284);
					}
				}
				break;
			}
			default:
				return list;
			}
		}
		return list;
	}

	private static void AddWStringZ(List<byte> buf, string s)
	{
		if (!string.IsNullOrEmpty(s))
		{
			buf.AddRange(Encoding.Unicode.GetBytes(s));
		}
		buf.Add(0);
		buf.Add(0);
	}

	private static string ReadWStringZ(InBuf ib)
	{
		StringBuilder stringBuilder = new StringBuilder();
		while (ib.Left >= 2)
		{
			ushort num = ib.UShort();
			if (num == 0 || num == 10)
			{
				break;
			}
			stringBuilder.Append((char)num);
		}
		return stringBuilder.ToString();
	}

	private static string WStr(byte[] b, int off, int wcount)
	{
		StringBuilder stringBuilder = new StringBuilder();
		for (int i = 0; i < wcount; i++)
		{
			ushort num = BitConverter.ToUInt16(b, off + i * 2);
			if (num == 0)
			{
				break;
			}
			stringBuilder.Append((char)num);
		}
		return stringBuilder.ToString();
	}

	public int GetRequestId()
	{
		lock (RequestIdLock)
		{
			if (RequestId == int.MaxValue)
			{
				RequestId = 1;
			}
			return RequestId++;
		}
	}

	public void OrderSendAsync(int requestId, string symbol, double lots, double price, OrderType type, double sl = 0.0, double tp = 0.0, ulong deviation = 0uL, string comment = null, long expertID = 0L, FillPolicy fillPolicy = FillPolicy.Any, TradeType tradeType = TradeType.Transfer, double stoplimit = 0.0, Expiration expiration = null, long closeByTicket = 0L, PlacedType placedType = PlacedType.Manually)
	{
		TradeAction action = TradeAction.Buy;
		if (type == OrderType.Sell || type == OrderType.SellStop || type == OrderType.SellLimit || type == OrderType.SellStopLimit)
		{
			action = TradeAction.Sell;
		}
		EnsureTradingAllowed(symbol, action);
		if (placedType == PlacedType.Manually)
		{
			placedType = PlacedType;
		}
		TradeRequest tradeRequest = new TradeRequest();
		tradeRequest.ByCloseTicket = closeByTicket;
		tradeRequest.Flags &= -257L;
		tradeRequest.Flags &= -513L;
		tradeRequest.PlacedType = placedType;
		tradeRequest.Login = User;
		tradeRequest.Digits = Symbols.GetInfo(symbol).Digits;
		tradeRequest.OrderPrice = stoplimit;
		tradeRequest.Price = Math.Round(price, 8);
		bool flag = (type == OrderType.Buy || type == OrderType.Sell) && closeByTicket == 0;
		if (closeByTicket != 0)
		{
			tradeRequest.Flags = 3L;
		}
		else if (flag)
		{
			tradeRequest.Flags = 2L;
			SymGroup group = Symbols.GetGroup(symbol);
			if (group == null || group.TradeType != ExecutionType.Instant)
			{
				tradeRequest.Price = 0.0;
			}
		}
		tradeRequest.Volume = (ulong)Math.Round(lots * 100000000.0, 0);
		tradeRequest.Currency = symbol;
		tradeRequest.RequestId = requestId;
		if (tradeType == TradeType.Transfer)
		{
			if (type == OrderType.Buy || type == OrderType.Sell)
			{
				tradeRequest.TradeType = (TradeType)(Symbols.GetGroup(symbol).TradeType + 1);
			}
			else
			{
				tradeRequest.TradeType = TradeType.SetOrder;
			}
		}
		else
		{
			tradeRequest.TradeType = tradeType;
		}
		if (closeByTicket != 0)
		{
			tradeRequest.OrderType = OrderType.CloseBy;
		}
		else
		{
			tradeRequest.OrderType = type;
		}
		tradeRequest.StopLoss = sl;
		tradeRequest.TakeProfit = tp;
		tradeRequest.Deviation = deviation;
		tradeRequest.Comment = comment;
		tradeRequest.ExpertId = expertID;
		if (fillPolicy == FillPolicy.Any)
		{
			tradeRequest.FillPolicy = GetFP(symbol, type);
		}
		if (expiration != null)
		{
			tradeRequest.ExpirationType = expiration.Type;
			if (expiration.DateTime != default(DateTime))
			{
				tradeRequest.ExpirationTime = ConvertTo.Long(expiration.DateTime);
			}
		}
		new OrderSender(Connection).Send(tradeRequest);
	}

	public Order OrderSend(string symbol, double lots, double price, OrderType type, double sl = 0.0, double tp = 0.0, ulong deviation = 0uL, string comment = null, long expertID = 0L, FillPolicy fillPolicy = FillPolicy.Any, TradeType tradeType = TradeType.Transfer, double stoplimit = 0.0, Expiration expiration = null, long closeByTicket = 0L, PlacedType placedType = PlacedType.Manually)
	{
		if (placedType == PlacedType.Manually)
		{
			placedType = PlacedType;
		}
		int requestId = GetRequestId();
		Order order;
		if (type == OrderType.Buy || type == OrderType.Sell)
		{
			MarketOpenWaiter marketOpenWaiter = new MarketOpenWaiter(this, requestId, ExecutionTimeout);
			OrderSendAsync(requestId, symbol, lots, price, type, sl, tp, deviation, comment, expertID, fillPolicy, tradeType, stoplimit, expiration, closeByTicket, placedType);
			try
			{
				order = marketOpenWaiter.Wait();
			}
			catch (TradeTimeoutException) when (Fb80SendSuccessIsPlaced)
			{
				order = new Order(new DealInternal[0], requestId, this)
				{
					RequestId = requestId
				};
			}
			if (!Subscriber.Subscribed(symbol))
			{
				Subscriber.Subscribe(symbol);
			}
		}
		else
		{
			PendingOpenWaiter pendingOpenWaiter = new PendingOpenWaiter(this, requestId, ExecutionTimeout);
			OrderSendAsync(requestId, symbol, lots, price, type, sl, tp, deviation, comment, expertID, fillPolicy, tradeType, stoplimit, expiration, closeByTicket, placedType);
			order = pendingOpenWaiter.Wait();
		}
		CacheSentOrder(order);
		UpdateProfitsAsync();
		return order;
	}

	internal void CacheSentOrder(Order order)
	{
		if (AccountMethod == AccMethod.Hedging && order.Ticket != 0)
		{
			if (Orders.Opened.TryGetValue(order.Ticket, out var value))
			{
				value.Update(order);
			}
			else
			{
				Orders.Opened.TryAdd(order.Ticket, order);
			}
		}
	}

	public async Task<Order> OrderSendAsyncTask(string symbol, double lots, double price, OrderType type, double sl = 0.0, double tp = 0.0, ulong deviation = 0uL, string comment = null, long expertID = 0L, FillPolicy fillPolicy = FillPolicy.Any, TradeType tradeType = TradeType.Transfer, double stoplimit = 0.0, Expiration expiration = null, long closeByTicket = 0L, PlacedType placedType = PlacedType.Manually)
	{
		if (placedType == PlacedType.Manually)
		{
			placedType = PlacedType;
		}
		int id = GetRequestId();
		Order order;
		if (type == OrderType.Buy || type == OrderType.Sell)
		{
			using (MarketOpenWaiterAsync marketOpenWaiterAsync = new MarketOpenWaiterAsync(this, id, ExecutionTimeout))
			{
				OrderSendAsync(id, symbol, lots, price, type, sl, tp, deviation, comment, expertID, fillPolicy, tradeType, stoplimit, expiration, closeByTicket, placedType);
				try
				{
					order = await marketOpenWaiterAsync.WaitAsync();
				}
				catch (TradeTimeoutException) when (Fb80SendSuccessIsPlaced)
				{
					order = new Order(new DealInternal[0], id, this)
					{
						RequestId = id
					};
				}
			}
			if (!Subscriber.Subscribed(symbol))
			{
				Subscriber.Subscribe(symbol);
			}
		}
		else
		{
			using PendingOpenWaiterAsync waiter = new PendingOpenWaiterAsync(this, id, ExecutionTimeout);
			OrderSendAsync(id, symbol, lots, price, type, sl, tp, deviation, comment, expertID, fillPolicy, tradeType, stoplimit, expiration, closeByTicket, placedType);
			order = await waiter.WaitAsync();
		}
		CacheSentOrder(order);
		UpdateProfitsAsync();
		return order;
	}

	public void OrderCloseAsync(int requestId, long ticket, string symbol, double price, double lots, OrderType type, ulong deviation = 0uL, FillPolicy fillPolicy = FillPolicy.Any, long expertId = 0L, string comment = null, long closeByTicket = 0L, PlacedType placedType = PlacedType.Manually)
	{
		EnsureTradingAllowed(symbol, TradeAction.Close);
		if (placedType == PlacedType.Manually)
		{
			placedType = PlacedType;
		}
		TradeRequest tradeRequest = new TradeRequest();
		tradeRequest.ByCloseTicket = closeByTicket;
		tradeRequest.Flags &= -257L;
		tradeRequest.Flags &= -513L;
		tradeRequest.PlacedType = placedType;
		tradeRequest.Login = User;
		tradeRequest.Digits = Symbols.GetInfo(symbol).Digits;
		tradeRequest.RequestId = requestId;
		tradeRequest.Volume = (ulong)Math.Round(lots * 100000000.0, 0);
		tradeRequest.ExpertId = expertId;
		tradeRequest.Comment = comment;
		if (tradeRequest.Volume == 0)
		{
			throw new Exception("Request Lots = 0 ");
		}
		tradeRequest.Currency = symbol;
		if (fillPolicy == FillPolicy.Any)
		{
			tradeRequest.FillPolicy = GetFP(symbol, type);
		}
		if (type == OrderType.Buy || type == OrderType.Sell)
		{
			tradeRequest.Price = Math.Round(price, 8);
			tradeRequest.DealTicket = ticket;
			tradeRequest.TradeType = (TradeType)(Symbols.GetGroup(symbol).TradeType + 1);
			if (closeByTicket != 0)
			{
				tradeRequest.TradeType = TradeType.ClosePosition;
				tradeRequest.OrderType = OrderType.Buy;
			}
			else
			{
				switch (type)
				{
				case OrderType.Buy:
					tradeRequest.OrderType = OrderType.Sell;
					break;
				case OrderType.Sell:
					tradeRequest.OrderType = OrderType.Buy;
					break;
				}
			}
			tradeRequest.Deviation = deviation;
		}
		else
		{
			tradeRequest.OrderTicket = ticket;
			tradeRequest.TradeType = TradeType.CancelOrder;
			tradeRequest.OrderType = type;
		}
		new OrderSender(Connection).Send(tradeRequest);
	}

	public void OrderCancelAsync(int requestId, long ticket, string symbol, double lots, OrderType type, FillPolicy fillPolicy = FillPolicy.Any, long expertId = 0L, string comment = null, PlacedType placedType = PlacedType.Manually)
	{
		EnsureTradingAllowed(symbol, TradeAction.Close);
		if (placedType == PlacedType.Manually)
		{
			placedType = PlacedType;
		}
		TradeRequest tradeRequest = new TradeRequest();
		tradeRequest.Flags &= -257L;
		tradeRequest.Flags &= -513L;
		tradeRequest.PlacedType = placedType;
		tradeRequest.Login = User;
		tradeRequest.Digits = Symbols.GetInfo(symbol).Digits;
		tradeRequest.RequestId = requestId;
		tradeRequest.Volume = (ulong)Math.Round(lots * 100000000.0, 0);
		tradeRequest.ExpertId = expertId;
		tradeRequest.Comment = comment;
		if (tradeRequest.Volume == 0)
		{
			throw new Exception("Request Lots = 0 ");
		}
		tradeRequest.Currency = symbol;
		if (fillPolicy == FillPolicy.Any)
		{
			tradeRequest.FillPolicy = GetFP(symbol, type);
		}
		tradeRequest.OrderTicket = ticket;
		tradeRequest.TradeType = TradeType.CancelOrder;
		tradeRequest.OrderType = type;
		new OrderSender(Connection).Send(tradeRequest);
	}

	public Order OrderClose(long ticket, string symbol, double price, double lots, OrderType type, ulong deviation = 0uL, FillPolicy fillPolicy = FillPolicy.Any, long expertId = 0L, string comment = null, long closeByTicket = 0L, PlacedType placedType = PlacedType.Manually)
	{
		if (placedType == PlacedType.Manually)
		{
			placedType = PlacedType;
		}
		if (type == OrderType.Buy || type == OrderType.Sell)
		{
			int requestId = GetRequestId();
			bool notPartialClose = false;
			if (Orders.Opened.TryGetValue(ticket, out var value) && Math.Round(value.Lots, 8) == Math.Round(lots, 8))
			{
				notPartialClose = true;
			}
			MarketCloseWaiter marketCloseWaiter = new MarketCloseWaiter(this, requestId, ExecutionTimeout, ticket, notPartialClose, price);
			OrderCloseAsync(requestId, ticket, symbol, price, lots, type, deviation, fillPolicy, expertId, comment, closeByTicket, placedType);
			return marketCloseWaiter.Wait();
		}
		int requestId2 = GetRequestId();
		PendingCloseWaiter pendingCloseWaiter = new PendingCloseWaiter(this, requestId2, ExecutionTimeout, ticket);
		OrderCloseAsync(requestId2, ticket, symbol, price, lots, type, deviation, fillPolicy, expertId, comment, closeByTicket, placedType);
		return pendingCloseWaiter.Wait();
	}

	public async Task<Order> OrderCloseAsyncTask(long ticket, string symbol, double price, double lots, OrderType type, ulong deviation = 0uL, FillPolicy fillPolicy = FillPolicy.Any, long expertId = 0L, string comment = null, long closeByTicket = 0L, PlacedType placedType = PlacedType.Manually)
	{
		if (placedType == PlacedType.Manually)
		{
			placedType = PlacedType;
		}
		if (type == OrderType.Buy || type == OrderType.Sell)
		{
			int id = GetRequestId();
			bool notPartialClose = false;
			if (Orders.Opened.TryGetValue(ticket, out var order) && Math.Round(order.Lots, 8) == Math.Round(lots, 8))
			{
				notPartialClose = true;
			}
			using MarketCloseWaiterAsync waiter = new MarketCloseWaiterAsync(this, id, ExecutionTimeout, ticket, notPartialClose);
			OrderCloseAsync(id, ticket, symbol, price, lots, type, deviation, fillPolicy, expertId, comment, closeByTicket, placedType);
			return await waiter.WaitAsync();
		}
		int id2 = GetRequestId();
		using PendingCloseWaiterAsync pendingCloseWaiterAsync = new PendingCloseWaiterAsync(this, id2, ExecutionTimeout, ticket);
		OrderCloseAsync(id2, ticket, symbol, price, lots, type, deviation, fillPolicy, expertId, comment, closeByTicket, placedType);
		return await pendingCloseWaiterAsync.WaitAsync();
	}

	public async Task<Order> OrderCancelAsyncTask(long ticket, string symbol, double lots, OrderType type, FillPolicy fillPolicy = FillPolicy.Any, long expertId = 0L, string comment = null, PlacedType placedType = PlacedType.Manually)
	{
		if (placedType == PlacedType.Manually)
		{
			placedType = PlacedType;
		}
		int id = GetRequestId();
		using PendingCloseWaiterAsync waiter = new PendingCloseWaiterAsync(this, id, ExecutionTimeout, ticket);
		OrderCancelAsync(id, ticket, symbol, lots, type, fillPolicy, expertId, comment, placedType);
		return await waiter.WaitAsync();
	}

	public void OrderModify(long ticket, string symbol, double lots, double price, OrderType type, double sl, double tp, long expertID = 0L, double stoplimit = 0.0, Expiration expiration = null, string comment = null)
	{
		int requestId = GetRequestId();
		ModifyWaiter modifyWaiter = new ModifyWaiter(this, requestId, ExecutionTimeout);
		OrderModifyAsync(requestId, ticket, symbol, lots, price, type, sl, tp, expertID, stoplimit, expiration, comment);
		modifyWaiter.Wait();
	}

	public async Task OrderModifyAsyncTask(long ticket, string symbol, double lots, double price, OrderType type, double sl, double tp, long expertID = 0L, double stoplimit = 0.0, Expiration expiration = null, string comment = null)
	{
		int id = GetRequestId();
		using ModifyWaiterAsync waiter = new ModifyWaiterAsync(this, id, ExecutionTimeout);
		OrderModifyAsync(id, ticket, symbol, lots, price, type, sl, tp, expertID, stoplimit, expiration, comment);
		await waiter.WaitAsync();
	}

	public void OrderModifyAsync(int requestId, long ticket, string symbol, double lots, double price, OrderType type, double sl, double tp, long expertID = 0L, double stoplimit = 0.0, Expiration expiration = null, string comment = null)
	{
		TradeRequest tradeRequest = new TradeRequest();
		tradeRequest.Price = price;
		tradeRequest.RequestId = requestId;
		tradeRequest.OrderPrice = stoplimit;
		tradeRequest.Digits = Symbols.GetInfo(symbol).Digits;
		tradeRequest.Volume = (ulong)Math.Round(lots * 100000000.0, 0);
		tradeRequest.Currency = symbol;
		tradeRequest.OrderType = type;
		if (type == OrderType.Buy || type == OrderType.Sell)
		{
			tradeRequest.DealTicket = ticket;
			tradeRequest.TradeType = TradeType.ModifyDeal;
		}
		else
		{
			tradeRequest.OrderTicket = ticket;
			tradeRequest.TradeType = TradeType.ModifyOrder;
		}
		tradeRequest.Comment = comment;
		tradeRequest.StopLoss = sl;
		tradeRequest.TakeProfit = tp;
		tradeRequest.ExpertId = expertID;
		if (expiration != null)
		{
			tradeRequest.ExpirationType = expiration.Type;
			if (expiration.DateTime != default(DateTime))
			{
				tradeRequest.ExpirationTime = ConvertTo.Long(expiration.DateTime);
			}
		}
		new OrderSender(Connection).Send(tradeRequest);
	}

	private FillPolicy GetFP(string symbol, OrderType type)
	{
		bool flag = true;
		if (type == OrderType.Buy || type == OrderType.Sell || type == OrderType.CloseBy)
		{
			flag = false;
		}
		SymGroup group = Symbols.GetGroup(symbol);
		if (group.TradeType == ExecutionType.Request || group.TradeType == ExecutionType.Instant)
		{
			if (flag)
			{
				return FillPolicy.FlashFill;
			}
			return FillPolicy.FillOrKill;
		}
		if (flag)
		{
			return FillPolicy.FlashFill;
		}
		if ((group.FillPolicy & FillingFlags.IOC) != 0)
		{
			return FillPolicy.ImmediateOrCancel;
		}
		return FillPolicy.FillOrKill;
	}

	private void EnsureTradingAllowed(string symbol, TradeAction action)
	{
		if (Account == null)
		{
			throw new Exception("Account not loaded");
		}
		if (IsInvestor)
		{
			throw new InvestorModeException("Trading is disabled: account is in Investor (read-only) mode");
		}
		if (IsTradeDisableOnServer)
		{
			throw new TradeDiabledException("Trading is disabled for this account");
		}
		SymbolInfo info = Symbols.GetInfo(symbol);
		SymGroup group = Symbols.GetGroup(symbol);
		if (info == null)
		{
			throw new InvalidSymbolException("Symbol not found: " + symbol);
		}
		switch (group.TradeMode)
		{
		case TradeMode.Disabled:
			throw new TradeDiabledException("Trading is disabled for symbol " + symbol);
		case TradeMode.CloseOnly:
			if (action != TradeAction.Close)
			{
				throw new TradeDiabledException("Trading is close-only for " + symbol);
			}
			break;
		case TradeMode.LongOnly:
			if (action == TradeAction.Sell)
			{
				throw new TradeDiabledException("Sell operations are forbidden for " + symbol + " (Long-Only mode)");
			}
			break;
		case TradeMode.ShortOnly:
			if (action == TradeAction.Buy)
			{
				throw new TradeDiabledException("Buy operations are forbidden for " + symbol + " (Short-Only mode)");
			}
			break;
		case TradeMode.FullAccess:
			break;
		}
	}

	internal void ForgetTickValues(string symbol = null)
	{
		ConcurrentDictionary<string, OrderProfit.TickValues> lastTickValues = _lastTickValues;
		if (lastTickValues != null)
		{
			if (symbol == null)
			{
				lastTickValues.Clear();
			}
			else
			{
				lastTickValues.TryRemove(symbol, out var _);
			}
		}
	}

	public bool IsSubscribed(string symbol)
	{
		return Subscriber.Subscribed(symbol);
	}

	public static Server[] LoadServersDat(string path)
	{
		return new ServersDatLoader().Load(path);
	}

	public static Server[] LoadServersDat(byte[] bytes)
	{
		return new ServersDatLoader().Load(bytes);
	}

	public static byte[] SaveServersDat(Server[] servers)
	{
		DatHeader datHeader = new DatHeader();
		datHeader.ObjNumber = servers.Length;
		return new ServersDatSaver().Save(servers, datHeader);
	}

	public MT5API()
	{
		Trial.check(ApiKey);
		Log = new Logger(this);
		Subscriber = new Subscriber(this, Log);
		Orders = new OpenedClosedOrders(this, Log);
		OrderHistory = new OrderHistory(this, Log);
		OrderProfit = new OrderProfit(this);
		Connector = new Connector(this);
		ConnectorTask = new ConnectorTask(this);
		Mail = new Mail(this);
		OrderBook = new OrderBook(this);
		Symbols = new Symbols(this);
	}

	public MT5API(ulong user, string password, string host, int port, byte[] pfxFile = null, string pfxFilePassword = null)
	{
		Trial.check(ApiKey);
		Log = new Logger(this);
		User = user;
		Password = password;
		Host = host;
		Port = port;
		PfxFile = pfxFile;
		PfxFilePassword = pfxFilePassword;
		Subscriber = new Subscriber(this, Log);
		Orders = new OpenedClosedOrders(this, Log);
		OrderHistory = new OrderHistory(this, Log);
		OrderProfit = new OrderProfit(this);
		ConnectorTask = new ConnectorTask(this);
		Connector = new Connector(this);
		Mail = new Mail(this);
		OrderBook = new OrderBook(this);
		Symbols = new Symbols(this);
	}

	private static string BuildServerNotFoundMessage(string server, IList<Broker.Company> brokers)
	{
		List<string> list = new List<string>();
		if (brokers != null)
		{
			foreach (Broker.Company broker in brokers)
			{
				if (broker?.results == null)
				{
					continue;
				}
				foreach (Broker.Result result in broker.results)
				{
					if (!string.IsNullOrEmpty(result?.name) && !list.Contains(result.name))
					{
						list.Add(result.name);
					}
				}
			}
		}
		if (list.Count == 0)
		{
			return "Server '" + server + "' not found: the broker directory returned no servers for this name.";
		}
		list.Sort((string a, string b) => NameSimilarity(server, b).CompareTo(NameSimilarity(server, a)));
		List<string> list2 = ((list.Count > 5) ? list.GetRange(0, 5) : list);
		string text = ((list.Count > list2.Count) ? $" (+{list.Count - list2.Count} more)" : "");
		return "Server '" + server + "' not found. The name must match exactly. Did you mean '" + list[0] + "'? Available: " + string.Join(", ", list2) + text;
	}

	private static double NameSimilarity(string a, string b)
	{
		if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b))
		{
			return 0.0;
		}
		a = a.ToLowerInvariant();
		b = b.ToLowerInvariant();
		int[,] array = new int[a.Length + 1, b.Length + 1];
		for (int i = 0; i <= a.Length; i++)
		{
			array[i, 0] = i;
		}
		for (int j = 0; j <= b.Length; j++)
		{
			array[0, j] = j;
		}
		for (int k = 1; k <= a.Length; k++)
		{
			for (int l = 1; l <= b.Length; l++)
			{
				array[k, l] = Math.Min(Math.Min(array[k - 1, l] + 1, array[k, l - 1] + 1), array[k - 1, l - 1] + ((a[k - 1] != b[l - 1]) ? 1 : 0));
			}
		}
		return 1.0 - (double)array[a.Length, b.Length] / (double)Math.Max(a.Length, b.Length);
	}

	public MT5API(ulong user, string password, string server, byte[] pfxFile = null, string pfxFilePassword = null)
	{
		Trial.check(ApiKey);
		Log = new Logger(this);
		User = user;
		Password = password;
		if (server == null)
		{
			throw new ArgumentNullException("Server parameter is null");
		}
		server = server.Trim();
		IList<Broker.Company> list = null;
		if (Broker.SearchHistory == null)
		{
			Broker.SearchHistory = new ConcurrentDictionary<string, KeyValuePair<IList<Broker.Company>, DateTime>>();
		}
		if (Broker.SearchHistory.TryGetValue(server, out var value) && DateTime.Now.Subtract(value.Value).TotalHours < 4.0)
		{
			list = value.Key;
		}
		if (list == null && Broker.IsRecentlyNotFound(server))
		{
			throw new ServerNotFoundException("Server '" + server + "' not found: neither directory has it (cached for up to " + $"{Broker.NotFoundCacheMinutes} min). Use the exact server name shown in the MT5 terminal.");
		}
		if (list == null)
		{
			try
			{
				Task<IList<Broker.Company>> task = Broker.SearchAsync(server);
				if (!task.Wait(Broker.SearchTimeoutMs + 2000))
				{
					throw new TimeoutException("Broker search timeout");
				}
				list = task.Result;
				if (list == null)
				{
					throw new NullReferenceException("Broker.SearchAsync returned null");
				}
				Broker.SearchHistory[server] = new KeyValuePair<IList<Broker.Company>, DateTime>(list, DateTime.Now);
			}
			catch (Exception)
			{
				try
				{
					list = Broker.SearchMQ(server);
					if (list == null)
					{
						throw new NullReferenceException("Broker.SearchMQ returned null");
					}
					Broker.SearchHistory[server] = new KeyValuePair<IList<Broker.Company>, DateTime>(list, DateTime.Now);
				}
				catch (Exception)
				{
					if (!Broker.SearchHistory.TryGetValue(server, out var value2))
					{
						Broker.MarkNotFound(server);
						throw new ServerNotFoundException("Server '" + server + "' not found: neither /Search nor /SearchMQ has it. Use the exact server name shown in the MT5 terminal.");
					}
					list = value2.Key;
				}
			}
		}
		if (list == null)
		{
			throw new ServerNotFoundException("Server not found by /Search and /SearchMQ: " + server);
		}
		KeyValuePair<AccessInfo, AddressRec[]>[] array = null;
		foreach (Broker.Company item in list)
		{
			if (item?.results == null)
			{
				continue;
			}
			foreach (Broker.Result result in item.results)
			{
				if (result.name.ToLower() == server.Trim().ToLower())
				{
					array = new KeyValuePair<AccessInfo, AddressRec[]>[result.access.Count];
					for (int i = 0; i < result.access.Count; i++)
					{
						array[i] = new KeyValuePair<AccessInfo, AddressRec[]>(new AccessInfo(), new AddressRec[1]
						{
							new AddressRec
							{
								Address = result.access[i]
							}
						});
					}
				}
			}
		}
		if (array == null)
		{
			throw new ServerNotFoundException(BuildServerNotFoundMessage(server, list));
		}
		ServerDetails = new KeyValuePair<ServerRec, KeyValuePair<AccessInfo, AddressRec[]>[]>(new ServerRec(), array);
		PfxFile = pfxFile;
		PfxFilePassword = pfxFilePassword;
		Subscriber = new Subscriber(this, Log);
		Orders = new OpenedClosedOrders(this, Log);
		OrderHistory = new OrderHistory(this, Log);
		OrderProfit = new OrderProfit(this);
		Connector = new Connector(this);
		ConnectorTask = new ConnectorTask(this);
		Mail = new Mail(this);
		OrderBook = new OrderBook(this);
		Symbols = new Symbols(this);
	}

	public MT5API(ulong user, string password, string host, int port)
	{
		Trial.check(ApiKey);
		Log = new Logger(this);
		User = user;
		Password = password;
		Host = host;
		Port = port;
		Subscriber = new Subscriber(this, Log);
		Orders = new OpenedClosedOrders(this, Log);
		OrderHistory = new OrderHistory(this, Log);
		OrderProfit = new OrderProfit(this);
		Mail = new Mail(this);
		Connector = new Connector(this);
		ConnectorTask = new ConnectorTask(this);
		OrderBook = new OrderBook(this);
		Symbols = new Symbols(this);
	}

	public MT5API(ulong user, string password, string host, int port, string proxyHost, int proxyPort, string proxyUser, string proxyPassword, ProxyTypes type)
	{
		Trial.check(ApiKey);
		Log = new Logger(this);
		User = user;
		Password = password;
		Host = host;
		Port = port;
		ProxyUser = proxyUser;
		ProxyPassword = proxyPassword;
		ProxyHost = proxyHost;
		ProxyPort = proxyPort;
		ProxyType = type;
		ProxyEnable = true;
		Connection = new Connection(this);
		Subscriber = new Subscriber(this, Log);
		Orders = new OpenedClosedOrders(this, Log);
		OrderHistory = new OrderHistory(this, Log);
		OrderProfit = new OrderProfit(this);
		Connector = new Connector(this);
		ConnectorTask = new ConnectorTask(this);
		Mail = new Mail(this);
		OrderBook = new OrderBook(this);
		Symbols = new Symbols(this);
	}

	public double GetContractSize(string symbol)
	{
		return Symbols.GetInfo(symbol).ContractSize;
	}

	public void RequestPendingOrderHistory(DateTime from, DateTime to)
	{
		Log.trace("RequestPendingOrderHistory");
		if (DownloadOrderHistoryRunning.TryGetValue(0, out var _))
		{
			throw new Exception("Download Order History Running");
		}
		if (!Connected)
		{
			throw new Exception("Not connected");
		}
		OrderHistory.RequestPending(from, to, 0, 0L).Wait();
	}

	public void RequestOrderHistory(DateTime from, DateTime to)
	{
		Log.trace("RequestOrderHistory");
		if (DownloadOrderHistoryRunning.TryGetValue(0, out var _))
		{
			throw new Exception("Download Order History Running");
		}
		if (!Connected)
		{
			throw new Exception("Not connected");
		}
		OrderHistory.Request(from, to, null, null).Wait();
	}

	public void RequestOrderHistory(int year, int month, List<DealInternal> partialResponse = null)
	{
		Log.trace("RequestOrderHistory");
		if (DownloadOrderHistoryRunning.TryGetValue(0, out var _))
		{
			throw new Exception("Download Order History Running");
		}
		if (!Connected)
		{
			Connect();
		}
		DateTime from = new DateTime(year, month, 1);
		DateTime to = from.AddMonths(1).AddSeconds(-1.0);
		OrderHistory.Request(from, to, partialResponse.ToArray(), null).Wait();
		Thread.Sleep(100);
	}

	private void RequestOrderHistoryInternal(DateTime from, DateTime to, DealInternal[] partiaReponse, DealInternal[] exist)
	{
		Log.trace("RequestOrderHistoryInternal");
		if (!Connected)
		{
			throw new Exception("Not connected");
		}
		OrderHistory.Request(from, to, partiaReponse, exist).Wait();
	}

	public void RequestDealHistory(int year, int month, List<DealInternal> partialResponse)
	{
		Log.trace("RequestDealHistoryMonth");
		if (!Connected)
		{
			Connect();
		}
		DateTime from = new DateTime(year, month, 1, 0, 0, 0);
		DateTime to = from.AddMonths(1).AddSeconds(-1.0);
		OrderHistory.Request(from, to, partialResponse.ToArray(), null).Wait();
	}

	public void RequestPendingHistory(int year, int month, List<OrderInternal> exist)
	{
		Log.trace("RequestPendingHistoryMonth");
		if (!Connected)
		{
			Connect();
		}
		DateTime from = new DateTime(year, month, 1, 0, 0, 0);
		DateTime to = from.AddMonths(1).AddSeconds(-1.0);
		if (exist == null)
		{
			OrderHistory.RequestPending(from, to, 0, 0L).Wait();
			return;
		}
		long num = 0L;
		foreach (OrderInternal item in exist)
		{
			if (item.HistoryTime > num)
			{
				num = item.HistoryTime;
			}
		}
		OrderHistory.RequestPending(from, to, exist.Count, num).Wait();
	}

	private void RequestPendingOrderHistoryInternal(DateTime from, DateTime to)
	{
		Log.trace("RequestOrderHistoryInternal");
		if (!Connected)
		{
			throw new Exception("Not connected");
		}
		OrderHistory.RequestPending(from, to, 0, 0L).Wait();
	}

	public void RequestPendingOrderHistory(int year, int month, List<DealInternal> exist = null)
	{
		Log.trace("RequestOrderHistory");
		if (DownloadOrderHistoryRunning.TryGetValue(0, out var _))
		{
			throw new Exception("Download Order History Running");
		}
		if (!Connected)
		{
			Connect();
		}
		DateTime from = new DateTime(year, month, 1);
		DateTime to = from.AddMonths(1).AddSeconds(-1.0);
		if (exist == null)
		{
			OrderHistory.RequestPending(from, to, 0, 0L).Wait();
		}
		else
		{
			long num = 0L;
			foreach (DealInternal item in exist)
			{
				if (item.HistoryTime > num)
				{
					num = item.HistoryTime;
				}
			}
			OrderHistory.RequestPending(from, to, exist.Count, num).Wait();
		}
		Thread.Sleep(100);
	}

	public async Task<OrderHistoryEventArgs> DownloadOrderHistoryAsync(DateTime from, DateTime to, OrderSort sort = OrderSort.OpenTime, bool ascending = true, DealInternal[] existDeals = null, CancellationToken cancellation = default(CancellationToken))
	{
		OrderHistoryEventArgs res;
		while (true)
		{
			cancellation.ThrowIfCancellationRequested();
			res = DownloadOrderHistoryInternal(from, to, sort, ascending, existDeals);
			if (res != null)
			{
				break;
			}
			await Task.Delay(100, cancellation);
		}
		return res;
	}

	private readonly object _orderHistorySync = new object();

	public OrderHistoryEventArgs DownloadOrderHistory(DateTime from, DateTime to, OrderSort sort = OrderSort.OpenTime, bool ascending = true)
	{
		lock (_orderHistorySync)
		{
			for (int retries = 0; retries < 30; retries++)
			{
				OrderHistoryEventArgs orderHistoryEventArgs = DownloadOrderHistoryInternal(from, to, sort, ascending);
				if (orderHistoryEventArgs != null)
				{
					return orderHistoryEventArgs;
				}
				Thread.Sleep(200);
			}
			throw new DoubleRequestException("Download Order History Running");
		}
	}

	internal OrderHistoryEventArgs DownloadOrderHistoryInternal(DateTime from, DateTime to, OrderSort sort = OrderSort.OpenTime, bool ascending = true, DealInternal[] existDeals = null)
	{
		if (!DownloadOrderHistoryRunning.TryAdd(0, 0))
		{
			return null;
		}
		try
		{
			Log.trace("DownloadOrderHistory in");
			OrderHistoryFrom = from;
			OrderHistoryTo = to;
			OrderHistoryRequestedByMonth = false;
			OnOrderHistory += MT5API_OnOrderHistory;
			ClearOrdHist();
			OrderHistoryRequestCount = 1;
			RequestOrderHistoryInternal(from, to, null, existDeals);
			DateTime now = DateTime.Now;
			while (LastOrdHistResp == default(DateTime))
			{
				if (DateTime.Now.Subtract(now).TotalMilliseconds > (double)DownloadOrderHistoryTimeout)
				{
					throw new TimeoutException("DownloadOrderHistoryTimeout");
				}
				Thread.Sleep(100);
			}
			OnOrderHistory -= MT5API_OnOrderHistory;
			OrderHistoryEventArgs orderHistoryEventArgs = new OrderHistoryEventArgs();
			orderHistoryEventArgs.Action = DownloadedOrderHistory.Action;
			orderHistoryEventArgs.Orders = DownloadedOrderHistory.Orders.Values.ToList();
			orderHistoryEventArgs.InternalDeals = DownloadedOrderHistory.InternalDeals.Values.ToList();
			orderHistoryEventArgs.InternalOrders = DownloadedOrderHistory.InternalOrders.Values.ToList();
			List<Order> list = new List<Order>();
			foreach (Order order in orderHistoryEventArgs.Orders)
			{
				if (order.CloseTime == default(DateTime) && (order.OpenTime < from || order.OpenTime > to))
				{
					list.Add(order);
				}
				if (order.CloseTime != ConvertTo.StartTime && order.CloseTime != default(DateTime) && order.CloseTime < from)
				{
					list.Add(order);
				}
				if (order.CloseTime != ConvertTo.StartTime && order.CloseTime != default(DateTime) && order.CloseTime > to)
				{
					list.Add(order);
				}
				if (order.OpenTime == default(DateTime))
				{
					list.Add(order);
				}
			}
			foreach (Order item in list)
			{
				orderHistoryEventArgs.Orders.Remove(item);
			}
			List<DealInternal> list2 = new List<DealInternal>();
			foreach (DealInternal internalDeal in orderHistoryEventArgs.InternalDeals)
			{
				if (ConvertTo.DateTime(internalDeal.OpenTime) < from || ConvertTo.DateTime(internalDeal.OpenTime) > to)
				{
					list2.Add(internalDeal);
				}
			}
			foreach (DealInternal item2 in list2)
			{
				orderHistoryEventArgs.InternalDeals.Remove(item2);
			}
			List<OrderInternal> list3 = new List<OrderInternal>();
			foreach (OrderInternal internalOrder in orderHistoryEventArgs.InternalOrders)
			{
				if (ConvertTo.DateTime(internalOrder.OpenTime) < from || ConvertTo.DateTime(internalOrder.OpenTime) > to)
				{
					list3.Add(internalOrder);
				}
			}
			foreach (OrderInternal item3 in list3)
			{
				orderHistoryEventArgs.InternalOrders.Remove(item3);
			}
			switch (sort)
			{
			case OrderSort.CloseTime:
				if (ascending)
				{
					orderHistoryEventArgs.Orders.Sort((Order s1, Order s2) => s1.CloseTime.CompareTo(s2.CloseTime));
				}
				else
				{
					orderHistoryEventArgs.Orders.Sort((Order s1, Order s2) => s2.CloseTime.CompareTo(s1.CloseTime));
				}
				break;
			case OrderSort.OpenTime:
				if (ascending)
				{
					orderHistoryEventArgs.Orders.Sort((Order s1, Order s2) => s1.OpenTime.CompareTo(s2.OpenTime));
				}
				else
				{
					orderHistoryEventArgs.Orders.Sort((Order s1, Order s2) => s2.OpenTime.CompareTo(s1.OpenTime));
				}
				break;
			}
			foreach (Order order2 in orderHistoryEventArgs.Orders)
			{
				order2.CloseLots = Math.Round(order2.CloseLots, 8);
			}
			return orderHistoryEventArgs;
		}
		finally
		{
			DownloadOrderHistoryRunning.TryRemove(0, out var _);
			Log.trace("DownloadOrderHistory out");
		}
	}

	public Task<List<OrderInternal>> DownloadPendingOrderHistoryAsync(DateTime from, DateTime to, bool ascending = true)
	{
		return Task.Run(async delegate
		{
			List<OrderInternal> res;
			while (true)
			{
				res = DownloadPendingOrderHistoryInternal(from, to, ascending);
				if (res != null)
				{
					break;
				}
				await Task.Delay(100);
			}
			return res;
		});
	}

	public List<OrderInternal> DownloadPendingOrderHistory(DateTime from, DateTime to, bool ascending = true)
	{
		List<OrderInternal> list = DownloadPendingOrderHistoryInternal(from, to, ascending);
		if (list == null)
		{
			throw new DoubleRequestException("Download Order History Running");
		}
		return list;
	}

	internal List<OrderInternal> DownloadPendingOrderHistoryInternal(DateTime from, DateTime to, bool ascending = true)
	{
		if (!DownloadOrderHistoryRunning.TryAdd(0, 0))
		{
			return null;
		}
		try
		{
			Log.trace("DownloadOrderHistory");
			OrderHistoryTo = to;
			OnOrderHistory += MT5API_OnOrderHistory;
			ClearOrdHist();
			OrderHistoryRequestCount = 1;
			RequestPendingOrderHistoryInternal(from, to);
			DateTime now = DateTime.Now;
			while (LastOrdHistResp == default(DateTime))
			{
				if (DateTime.Now.Subtract(now).TotalMilliseconds > (double)DownloadOrderHistoryTimeout)
				{
					throw new TimeoutException("DownloadOrderHistoryTimeout");
				}
				Thread.Sleep(100);
			}
			OnOrderHistory -= MT5API_OnOrderHistory;
			OrderHistoryEventArgs orderHistoryEventArgs = new OrderHistoryEventArgs();
			orderHistoryEventArgs.Action = DownloadedOrderHistory.Action;
			orderHistoryEventArgs.Orders = DownloadedOrderHistory.Orders.Values.ToList();
			orderHistoryEventArgs.InternalDeals = DownloadedOrderHistory.InternalDeals.Values.ToList();
			orderHistoryEventArgs.InternalOrders = DownloadedOrderHistory.InternalOrders.Values.ToList();
			List<OrderInternal> list = new List<OrderInternal>();
			foreach (OrderInternal internalOrder in orderHistoryEventArgs.InternalOrders)
			{
				if (ConvertTo.DateTime(internalOrder.OpenTime) < from || ConvertTo.DateTime(internalOrder.OpenTime) > to)
				{
					list.Add(internalOrder);
				}
			}
			foreach (OrderInternal item in list)
			{
				orderHistoryEventArgs.InternalOrders.Remove(item);
			}
			if (ascending)
			{
				orderHistoryEventArgs.InternalOrders.Sort((OrderInternal s1, OrderInternal s2) => s1.OpenTime.CompareTo(s2.OpenTime));
			}
			else
			{
				orderHistoryEventArgs.InternalOrders.Sort((OrderInternal s1, OrderInternal s2) => s2.OpenTime.CompareTo(s1.OpenTime));
			}
			return orderHistoryEventArgs.InternalOrders;
		}
		finally
		{
			DownloadOrderHistoryRunning.TryRemove(0, out var _);
		}
	}

	private void ClearOrdHist()
	{
		LastOrdHistResp = default(DateTime);
		DownloadedOrderHistory = new OrderHistoryEventArgsInternal();
		DownloadedOrderHistory.Orders = new ConcurrentDictionary<long, Order>();
		DownloadedOrderHistory.InternalDeals = new ConcurrentDictionary<long, DealInternal>();
		DownloadedOrderHistory.InternalOrders = new ConcurrentDictionary<long, OrderInternal>();
	}

	private bool HasCloseDealWithoutOpenDeal(OrderHistoryEventArgs OrdHist, DateTime from, DateTime to)
	{
		foreach (Order order in OrdHist.Orders)
		{
			if (order.DealInternalIn == null && order.DealInternalOut != null)
			{
				DealInternal dealInternalOut = order.DealInternalOut;
				if ((dealInternalOut.Type == DealType.DealBuy || dealInternalOut.Type == DealType.DealSell) && (dealInternalOut.Direction == Direction.Out || dealInternalOut.Direction == Direction.OutBy) && dealInternalOut.OpenTimeAsDateTime > from && dealInternalOut.OpenTimeAsDateTime < to)
				{
					return true;
				}
			}
		}
		return false;
	}

	private void MT5API_OnOrderHistory(MT5API sender, OrderHistoryEventArgs args)
	{
		if (!DownloadOrderHistoryRunning.ContainsKey(0))
		{
			return;
		}
		DownloadedOrderHistory.Action = args.Action;
		if (args.Orders != null)
		{
			foreach (Order order in args.Orders)
			{
				DownloadedOrderHistory.Orders.TryAdd(order.Ticket, order);
			}
		}
		if (args.InternalDeals != null)
		{
			foreach (DealInternal internalDeal in args.InternalDeals)
			{
				if (internalDeal.TicketNumber != 0)
				{
					DownloadedOrderHistory.InternalDeals.TryAdd(internalDeal.TicketNumber, internalDeal);
				}
				else
				{
					DownloadedOrderHistory.InternalDeals.TryAdd(internalDeal.OrderTicket, internalDeal);
				}
			}
		}
		if (args.InternalOrders != null)
		{
			foreach (OrderInternal internalOrder in args.InternalOrders)
			{
				DownloadedOrderHistory.InternalOrders.TryAdd(internalOrder.Ticket, internalOrder);
			}
		}
		if (args.PartialResponse)
		{
			if (args.InternalDeals != null && args.InternalDeals.Count > 0)
			{
				DealInternal dealInternal = args.InternalDeals[args.InternalDeals.Count - 1];
				DateTime dateTime = new DateTime(dealInternal.OpenTimeAsDateTime.Year, dealInternal.OpenTimeAsDateTime.Month, 1);
				OrderHistoryRequestCount++;
				RequestDealHistory(dateTime.Year, dateTime.Month, args.InternalDeals);
				if (!OrderHistoryRequestedByMonth)
				{
					OrderHistoryRequestedByMonth = true;
					while (dateTime < DateTime.Now)
					{
						dateTime = dateTime.AddMonths(1);
						if (dateTime < ServerTime)
						{
							OrderHistoryRequestCount++;
							RequestDealHistory(dateTime.Year, dateTime.Month, args.InternalDeals);
							Thread.Sleep(100);
						}
					}
				}
			}
			if (args.InternalOrders != null && args.InternalOrders.Count > 0)
			{
				OrderInternal orderInternal = args.InternalOrders[args.InternalOrders.Count - 1];
				DateTime dateTime2 = new DateTime(orderInternal.OpenTimeAsDateTime.Year, orderInternal.OpenTimeAsDateTime.Month, 1);
				OrderHistoryRequestCount++;
				RequestPendingHistory(dateTime2.Year, dateTime2.Month, args.InternalOrders);
				if (!OrderHistoryRequestedByMonth)
				{
					OrderHistoryRequestedByMonth = true;
					while (dateTime2 < DateTime.Now)
					{
						dateTime2 = dateTime2.AddMonths(1);
						if (dateTime2 < ServerTime)
						{
							OrderHistoryRequestCount++;
							RequestPendingHistory(dateTime2.Year, dateTime2.Month, args.InternalOrders);
							Thread.Sleep(100);
						}
					}
				}
			}
		}
		OrderHistoryRequestCount--;
		if (OrderHistoryRequestCount == 0)
		{
			LastOrdHistResp = DateTime.Now;
		}
	}

	private void ConnectInThread(int connectTimeout)
	{
		Exception ex = null;
		int msTotalTimeout = connectTimeout;
		DateTime now = DateTime.Now;
		if (Host != null)
		{
			try
			{
				int num = connectTimeout;
				if (!ServerDetails.Equals(default(KeyValuePair<ServerRec, KeyValuePair<AccessInfo, AddressRec[]>[]>)) && num > ConnectTimeoutForOneClusterMember)
				{
					num = ConnectTimeoutForOneClusterMember;
				}
				Connector.run(num, Host, Port, msTotalTimeout);
				return;
			}
			catch (ServerException ex2)
			{
				ex = ex2;
				if (ex2.Code == Msg.INVALID_ACCOUNT)
				{
					throw;
				}
			}
			catch (Exception ex3)
			{
				ex = ex3;
			}
		}
		connectTimeout -= (int)DateTime.Now.Subtract(now).TotalMilliseconds;
		if (connectTimeout > 0 && !ServerDetails.Equals(default(KeyValuePair<ServerRec, KeyValuePair<AccessInfo, AddressRec[]>[]>)))
		{
			List<KeyValuePair<AccessInfo, AddressRec[]>> list = ServerDetails.Value.ToList();
			List<KeyValuePair<AccessInfo, AddressRec[]>> list2;
			if (ConnectToNearestByPing)
			{
				list2 = OrderMembersByPingAsync(list).GetAwaiter().GetResult();
			}
			else
			{
				Random random = new Random();
				list2 = list.OrderBy((KeyValuePair<AccessInfo, AddressRec[]> _) => random.Next()).ToList();
			}
			foreach (KeyValuePair<AccessInfo, AddressRec[]> item in list2)
			{
				now = DateTime.Now;
				try
				{
					KeyValuePair<string, int> keyValuePair = HostAndPort.Parse(item.Value[0].Address);
					if (IsLocalNetwork(keyValuePair.Key))
					{
						continue;
					}
					int num2 = connectTimeout;
					if (num2 > ConnectTimeoutForOneClusterMember)
					{
						num2 = ConnectTimeoutForOneClusterMember;
					}
					Connector.run(num2, keyValuePair.Key, keyValuePair.Value, msTotalTimeout);
					return;
				}
				catch (ServerException ex4)
				{
					if (ex4.Code == Msg.INVALID_ACCOUNT)
					{
						throw;
					}
					ex = ex4;
					goto IL_0225;
				}
				catch (Exception ex5)
				{
					ex = ex5;
					goto IL_0225;
				}
				IL_0225:
				connectTimeout -= (int)DateTime.Now.Subtract(now).TotalMilliseconds;
				if (connectTimeout <= 0)
				{
					break;
				}
			}
		}
		if (!Connected)
		{
			if (ex != null)
			{
				throw ex;
			}
			throw new ConnectException("ServerDetails and host not specified or connectTimeout too small");
		}
	}

	private bool IsLocalNetwork(string host)
	{
		try
		{
			IPAddress address;
			IPAddress[] array = ((!IPAddress.TryParse(host, out address)) ? Dns.GetHostAddresses(host) : new IPAddress[1] { address });
			IPAddress[] array2 = array;
			foreach (IPAddress iPAddress in array2)
			{
				if (iPAddress.AddressFamily == AddressFamily.InterNetwork)
				{
					byte[] addressBytes = iPAddress.GetAddressBytes();
					if (addressBytes[0] == 10 || (addressBytes[0] == 172 && addressBytes[1] >= 16 && addressBytes[1] <= 31) || (addressBytes[0] == 192 && addressBytes[1] == 168))
					{
						return true;
					}
				}
				if (iPAddress.IsIPv6LinkLocal || iPAddress.IsIPv6SiteLocal)
				{
					return true;
				}
			}
		}
		catch
		{
		}
		return false;
	}

	private async Task ConnectInTask(CancellationToken cancellation)
	{
		Exception ex = null;
		if (Host != null)
		{
			try
			{
				await ConnectorTask.run(Host, Port, cancellation);
				return;
			}
			catch (ServerException ex2)
			{
				ServerException e3 = ex2;
				ex = e3;
				if (e3.Code == Msg.INVALID_ACCOUNT)
				{
					throw;
				}
				if (ServerDetails.Equals(default(KeyValuePair<ServerRec, KeyValuePair<AccessInfo, AddressRec[]>[]>)))
				{
					throw;
				}
			}
			catch (Exception ex3)
			{
				Exception e4 = ex3;
				ex = e4;
				if (ServerDetails.Equals(default(KeyValuePair<ServerRec, KeyValuePair<AccessInfo, AddressRec[]>[]>)))
				{
					throw;
				}
			}
		}
		if (!ServerDetails.Equals(default(KeyValuePair<ServerRec, KeyValuePair<AccessInfo, AddressRec[]>[]>)))
		{
			List<KeyValuePair<AccessInfo, AddressRec[]>> serverList = ServerDetails.Value.ToList();
			List<KeyValuePair<AccessInfo, AddressRec[]>> orderedServers;
			if (ConnectToNearestByPing)
			{
				orderedServers = await OrderMembersByPingAsync(serverList).ConfigureAwait(continueOnCapturedContext: false);
			}
			else
			{
				Random random = new Random();
				orderedServers = serverList.OrderBy((KeyValuePair<AccessInfo, AddressRec[]> _) => random.Next()).ToList();
			}
			foreach (KeyValuePair<AccessInfo, AddressRec[]> item in orderedServers)
			{
				if (item.Value == null || item.Value.Length == 0)
				{
					continue;
				}
				try
				{
					KeyValuePair<string, int> hostport = HostAndPort.Parse(item.Value[0].Address);
					if (IsLocalNetwork(hostport.Key))
					{
						continue;
					}
					using (CancellationTokenSource perServerCts = CancellationTokenSource.CreateLinkedTokenSource(new CancellationToken[1] { cancellation }))
					{
						perServerCts.CancelAfter(ConnectTimeoutForOneClusterMember);
						await ConnectorTask.run(hostport.Key, hostport.Value, perServerCts.Token);
					}
					return;
				}
				catch (ServerException ex2)
				{
					ServerException e2 = ex2;
					ex = e2;
					if (e2.Code == Msg.INVALID_ACCOUNT)
					{
						throw;
					}
					goto IL_04ba;
				}
				catch (Exception ex3)
				{
					Exception e = ex3;
					ex = e;
					goto IL_04ba;
				}
				IL_04ba:
				if (cancellation.IsCancellationRequested)
				{
					break;
				}
			}
		}
		if (!Connected)
		{
			if (ex != null)
			{
				throw ex;
			}
			throw new ConnectException("ServerDetails and host not specified");
		}
	}

	public virtual void Connect()
	{
		if (UseConnectTask)
		{
			try
			{
				CancellationToken token = new CancellationTokenSource(TimeSpan.FromMilliseconds(ConnectTimeout)).Token;
				ConnectInTask(token).Wait();
				return;
			}
			catch (Exception ex)
			{
				if (ex.InnerException != null)
				{
					throw ex.InnerException;
				}
				throw;
			}
		}
		ConnectInThread(ConnectTimeout);
	}

	public async Task ConnectAsync(CancellationToken cancellation)
	{
		UseConnectTask = true;
		await ConnectInTask(cancellation);
	}

	public async Task ConnectAsync(int timeoutMs)
	{
		UseConnectTask = true;
		CancellationToken cancellation = new CancellationTokenSource(timeoutMs).Token;
		await ConnectInTask(cancellation);
	}

	public async Task ConnectAsync()
	{
		UseConnectTask = true;
		CancellationToken cancellation = new CancellationTokenSource(ConnectTimeout).Token;
		await ConnectInTask(cancellation);
	}

	public double GetTickSize(string symbol)
	{
		SymbolInfo info = Symbols.GetInfo(symbol);
		if (info.TickSize == 0.0)
		{
			return info.Points;
		}
		return info.TickSize;
	}

	public double GetTickValue(string symbol, int msGetQuoteTimeout = 10000)
	{
		return GetTickValueAsync(symbol, msGetQuoteTimeout).GetAwaiter().GetResult();
	}

	public async Task<double> GetTickValueAsync(string symbol, int msGetQuoteTimeout = 10000)
	{
		SymbolInfo i = Symbols.GetInfo(symbol);
		OrderProfit.TickValues tv = new OrderProfit.TickValues();
		await new OrderProfit(this).UpdateSymbolTick(i, tv, msGetQuoteTimeout);
		return (tv.Ask + tv.Bid) / 2.0;
	}

	public double GetPipValue(string symbol, double lots = 1.0)
	{
		return GetPipValueAsync(symbol, lots).GetAwaiter().GetResult();
	}

	public async Task<double> GetPipValueAsync(string symbol, double lots = 1.0)
	{
		SymbolInfo info = Symbols.GetInfo(symbol);
		Quote quote = await GetQuoteAsync(symbol, GetQuoteTimeoutMs);
		double price = ((quote != null && quote.Bid > 0.0) ? quote.Bid : 1.0);
		double pipSize = ((info.CalcMode != 0 && info.CalcMode != CalculationMode.CalcMode5) ? 1.0 : ((info.Digits == 3 || info.Digits == 5) ? (10.0 * info.Points) : ((info.Points > 0.0) ? info.Points : 0.0001)));
		return CalculateOrderProfit(symbol, price, price + pipSize, lots, buy: true);
	}

	public double GetBidTickValue(Quote quote)
	{
		SymbolInfo info = Symbols.GetInfo(quote.Symbol);
		OrderProfit.TickValues tickValues = new OrderProfit.TickValues();
		new OrderProfit(this).UpdateSymbolTick(info, tickValues, GetQuoteTimeoutMs).Wait();
		return tickValues.Bid;
	}

	public async Task<double> GetBidTickValueAsync(Quote quote)
	{
		SymbolInfo i = Symbols.GetInfo(quote.Symbol);
		OrderProfit.TickValues tv = new OrderProfit.TickValues();
		await new OrderProfit(this).UpdateSymbolTick(i, tv, GetQuoteTimeoutMs);
		return tv.Bid;
	}

	public double GetAskTickValue(Quote quote)
	{
		SymbolInfo info = Symbols.GetInfo(quote.Symbol);
		OrderProfit.TickValues tickValues = new OrderProfit.TickValues();
		new OrderProfit(this).UpdateSymbolTick(info, tickValues, GetQuoteTimeoutMs).Wait();
		return tickValues.Ask;
	}

	public async Task<double> GetAskTickValueAsync(Quote quote)
	{
		SymbolInfo i = Symbols.GetInfo(quote.Symbol);
		OrderProfit.TickValues tv = new OrderProfit.TickValues();
		await new OrderProfit(this).UpdateSymbolTick(i, tv, GetQuoteTimeoutMs);
		return tv.Ask;
	}

	public void Disconnect()
	{
		Symbols.RemoveInstance(ClusterSummary?.ServerName, Symbols);
		CmdHandler cmdHandler = CmdHandler;
		if (cmdHandler != null)
		{
			cmdHandler.StopCmdHandler();
			cmdHandler.HandlerTask?.Wait(1000);
		}
		else
		{
			Connection?.Close();
		}
		Symbols.Base = null;
		Symbols.Groups = null;
		Symbols.Sessions = null;
		Symbols.SymGroups = null;
		Symbols.Infos = null;
		Symbols.InfosById = null;
		Symbols.ResetShared();
		ForgetTickValues();
	}

	internal void OnConnectCall(Exception exception, ConnectProgress progress)
	{
		ConnectEventArgs state = new ConnectEventArgs
		{
			Exception = exception,
			Progress = progress
		};
		ThreadPool.QueueUserWorkItem(OnConnectThread, state, ProcessEventTimeoutMs);
	}

	internal void OnMailCall(MailMessage msg)
	{
		ThreadPool.QueueUserWorkItem(onMail, msg, ProcessEventTimeoutMs);
	}

	private void onMail(object args)
	{
		try
		{
			if (this.OnMail != null && Connected)
			{
				this.OnMail(this, (MailMessage)args);
			}
		}
		catch (Exception ex)
		{
			Log.exception(ex, this);
		}
	}

	internal void OnDisconnect(Exception ex)
	{
		if (ex != null)
		{
			Log.exception(ex, this);
		}
		else
		{
			Log.trace("onDisconnect");
		}
		OnConnectCall(ex, ConnectProgress.Disconnect);
	}

	internal void OnQuoteHistoryCall(string symbol, List<Bar> bars)
	{
		QuoteHistoryEventArgs quoteHistoryEventArgs = default(QuoteHistoryEventArgs);
		quoteHistoryEventArgs.Symbol = symbol;
		quoteHistoryEventArgs.Bars = bars;
		QuoteHistoryEventArgs quoteHistoryEventArgs2 = quoteHistoryEventArgs;
		ThreadPool.QueueUserWorkItem(onQuoteHist, quoteHistoryEventArgs2, ProcessEventTimeoutMs);
	}

	private void onQuoteHist(object args)
	{
		try
		{
			DownloadQuoteHistoryUpdate(this, (QuoteHistoryEventArgs)args);
			if (this.OnQuoteHistory != null)
			{
				this.OnQuoteHistory(this, (QuoteHistoryEventArgs)args);
			}
		}
		catch (Exception ex)
		{
			Log.exception(ex, this);
		}
	}

	internal void OnTickHistoryCall(string symbol, TickBar[] bars)
	{
		TickHistoryEventArgs tickHistoryEventArgs = default(TickHistoryEventArgs);
		tickHistoryEventArgs.Symbol = symbol;
		tickHistoryEventArgs.Bars = bars;
		TickHistoryEventArgs tickHistoryEventArgs2 = tickHistoryEventArgs;
		HandleTimesAndSalesHistory(tickHistoryEventArgs2);
		ThreadPool.QueueUserWorkItem(onTickHist, tickHistoryEventArgs2, ProcessEventTimeoutMs);
	}

	private void onTickHist(object args)
	{
		try
		{
			if (this.OnTickHistory != null)
			{
				this.OnTickHistory(this, (TickHistoryEventArgs)args);
			}
		}
		catch (Exception ex)
		{
			Log.exception(ex, this);
		}
	}

	internal void OnOrderBookCall(SymbolBook rec)
	{
		ThreadPool.QueueUserWorkItem(onOrderBook, rec, ProcessEventTimeoutMs);
	}

	private void onOrderBook(object args)
	{
		try
		{
			if (this.OnOrderBook != null)
			{
				this.OnOrderBook(this, (SymbolBook)args);
			}
		}
		catch (Exception ex)
		{
			Log.exception(ex, this);
		}
	}

	public void RequestQuoteHistoryMonth(string symbol, int year, int month, int day)
	{
		if (!Symbols.Exist(symbol))
		{
			throw new InvalidSymbolException(symbol + " not exist");
		}
		QuoteHistory.ReqSend(Connection, symbol, Date.Convert(4, 1, 1), Date.Convert(day, month, year - 1970)).Wait();
	}

	public void RequestQuoteHistoryToday(string symbol)
	{
		if (!Symbols.Exist(symbol))
		{
			throw new InvalidSymbolException(symbol + " not exist");
		}
		QuoteHistory.ReqStart(Connection, symbol, 33).Wait();
	}

	public void Subscribe(string symbol)
	{
		SubscribeAsync(symbol).Wait();
	}

	public async Task SubscribeAsync(string symbol)
	{
		Log.trace("Subscribe");
		if (!Connected)
		{
			Connect();
		}
		if (!Symbols.Exist(symbol))
		{
			throw new InvalidSymbolException(symbol + " not exist");
		}
		await Subscriber.Subscribe(symbol);
	}

	public void SubscribeOrderBook(string symbol)
	{
		Log.trace("SubscribeOrderBook");
		if (!Connected)
		{
			Connect();
		}
		if (!Symbols.Exist(symbol))
		{
			throw new InvalidSymbolException(symbol + " not exist");
		}
		OrderBook.Subscribe(symbol);
	}

	public void UnsubscribeOrderBook(string symbol)
	{
		Log.trace("SubscribeOrderBook");
		if (!Connected)
		{
			Connect();
		}
		if (!Symbols.Exist(symbol))
		{
			throw new InvalidSymbolException(symbol + " not exist");
		}
		OrderBook.Unsubscribe(symbol);
	}

	public void Subscribe(string[] symbols)
	{
		SubscribeAsync(symbols).Wait();
	}

	public async Task SubscribeAsync(string[] symbols)
	{
		Log.trace("Subscribe many");
		if (!Connected)
		{
			Connect();
		}
		foreach (string symbol in symbols)
		{
			if (!Symbols.Exist(symbol))
			{
				throw new InvalidSymbolException(symbol + " not exist");
			}
		}
		await Subscriber.Subscribe(symbols);
	}

	public async Task SubscribeIgnoreNotExistAsync(string[] symbols)
	{
		Log.trace("Subscribe many");
		if (!Connected)
		{
			Connect();
		}
		List<string> existing = new List<string>();
		foreach (string symbol in symbols)
		{
			if (Symbols.Exist(symbol))
			{
				existing.Add(symbol);
			}
		}
		await Subscriber.Subscribe(existing.ToArray());
	}

	public void SubscribeForce(string[] symbols)
	{
		SubscribeForceAsync(symbols).Wait();
	}

	public async Task SubscribeForceAsync(string[] symbols)
	{
		Log.trace("Subscribe force");
		if (!Connected)
		{
			Connect();
		}
		foreach (string symbol in symbols)
		{
			if (!Symbols.Exist(symbol))
			{
				throw new InvalidSymbolException(symbol + " not exist");
			}
		}
		await Subscriber.SubscribeForce(symbols);
	}

	public async Task SubscribeForceIgnoreNotExistAsync(string[] symbols)
	{
		Log.trace("Subscribe force");
		if (!Connected)
		{
			Connect();
		}
		List<string> existing = new List<string>();
		foreach (string symbol in symbols)
		{
			if (Symbols.Exist(symbol))
			{
				existing.Add(symbol);
			}
		}
		await Subscriber.SubscribeForce(existing.ToArray());
	}

	public void SubscribeForceIgnoreNotExist(string[] symbols)
	{
		SubscribeForceIgnoreNotExistAsync(symbols).Wait();
	}

	public void Unsubscribe(string symbol)
	{
		Log.trace("Unsubscribe");
		if (!Connected)
		{
			throw new Exception("Not connected");
		}
		Subscriber.Unsubscribe(symbol).Wait();
	}

	public void Unsubscribe(string[] symbols)
	{
		Log.trace("Unsubscribe");
		if (!Connected)
		{
			throw new Exception("Not connected");
		}
		Subscriber.Unsubscribe(symbols).Wait();
	}

	public string[] Subscriptions()
	{
		Log.trace("Subscriptions");
		if (!Connected)
		{
			throw new Exception("Not connected");
		}
		return Subscriber.Subscriptions();
	}

	public async Task<Quote> GetQuoteAsync(string symbol, int msTimeout = 5000, int msNotOlder = 0)
	{
		if (!Symbols.Exist(symbol))
		{
			throw new InvalidSymbolException("Symbol " + symbol + " not exist");
		}
		DateTime start = DateTime.Now;
		while (true)
		{
			Quote quote = await Subscriber.GetQuote(symbol, msNotOlder);
			if (quote != null && quote.Bid != 0.0 && quote.Ask != 0.0 && !double.IsNaN(quote.Bid) && !double.IsNaN(quote.Ask) && !double.IsInfinity(quote.Bid) && !double.IsInfinity(quote.Ask))
			{
				return quote;
			}
			if (DateTime.Now.Subtract(start).TotalMilliseconds >= (double)msTimeout)
			{
				break;
			}
			GetQuoteEvents.TryAdd(symbol, new AsyncBroadcastEvent());
			if (GetQuoteEvents.TryGetValue(symbol, out var evnt))
			{
				await Task.WhenAny(new Task[2]
				{
					evnt.WaitAsync(),
					Task.Delay(500)
				});
			}
			evnt = null;
		}
		throw new TimeoutException("Cannot get quote in " + msTimeout + " ms");
	}

	public async Task<Quote> GetQuoteTask(string symbol, int msTimeout = 5000, int msNotOlder = 0)
	{
		return await GetQuoteAsync(symbol, msTimeout, msNotOlder);
	}

	public Quote GetQuote(string symbol, int msTimeout = 0, int msNotOlder = 0)
	{
		if (!Connected)
		{
			Connect();
		}
		if (!Symbols.Exist(symbol))
		{
			throw new InvalidSymbolException("Symbol " + symbol + " not exist");
		}
		DateTime now = DateTime.Now;
		bool flag = false;
		while (true)
		{
			Quote result = Subscriber.GetQuote(symbol, msNotOlder).Result;
			if (result == null && msTimeout == 0)
			{
				return null;
			}
			if (result != null && result.Bid != 0.0 && result.Ask != 0.0 && !double.IsNaN(result.Bid) && !double.IsNaN(result.Ask) && !double.IsInfinity(result.Bid) && !double.IsInfinity(result.Ask))
			{
				return result;
			}
			if (DateTime.Now.Subtract(now).TotalMilliseconds > (double)msTimeout)
			{
				break;
			}
			if (DateTime.Now.Subtract(now).TotalMilliseconds >= (double)(msTimeout / 2) && !flag)
			{
				Subscriber.Quotes.TryRemove(symbol, out var _);
				Subscriber.SubscribeForce(Subscriptions()).Wait();
				Thread.Sleep(100);
				Subscriber.Subscribe(symbol).Wait();
				flag = true;
			}
			GetQuoteEvents.TryAdd(symbol, new AsyncBroadcastEvent());
			if (GetQuoteEvents.TryGetValue(symbol, out var value2))
			{
				value2.WaitAsync().Wait(500);
			}
		}
		throw new TimeoutException($"Cannot get quote for {symbol} in {msTimeout} ms. SubscribeForceCalled = " + flag + ", msNotOlder = " + msNotOlder);
	}

	public Quote GetQuoteFromAnyServer(string symbol)
	{
		return Subscriber.GetQuoteFromAnyServer(symbol);
	}

	internal async Task<Quote> GetQuoteInternal(string symbol, int msTimeout)
	{
		if (!Symbols.Exist(symbol))
		{
			return null;
		}
		DateTime start = DateTime.Now;
		while (true)
		{
			Quote quote = await Subscriber.GetQuoteInternal(symbol);
			if (quote != null && quote.Bid != 0.0 && quote.Ask != 0.0)
			{
				return quote;
			}
			if (DateTime.Now.Subtract(start).TotalMilliseconds > (double)msTimeout)
			{
				break;
			}
			GetQuoteEvents.TryAdd(symbol, new AsyncBroadcastEvent());
			if (GetQuoteEvents.TryGetValue(symbol, out var evnt))
			{
				await Task.WhenAny(new Task[2]
				{
					evnt.WaitAsync(),
					Task.Delay(500)
				});
			}
			evnt = null;
		}
		return null;
	}

	public MarketWatch GetMarketWatch(string symbol)
	{
		GetQuote(symbol, GetQuoteTimeoutMs);
		return Subscriber.GetMarketWatch(symbol).Result;
	}

	public async Task<MarketWatch> GetMarketWatchAsync(string symbol)
	{
		return await GetMarketWatchAsync(symbol, GetQuoteTimeoutMs);
	}

	public async Task<MarketWatch> GetMarketWatchAsync(string symbol, int msTimeout)
	{
		await GetQuoteAsync(symbol, msTimeout);
		return await Subscriber.GetMarketWatch(symbol);
	}

	public List<Bar> ConvertToTimeframe(List<Bar> bars, int minutes)
	{
		if (minutes == 1)
		{
			return bars;
		}
		if (minutes > 60 && minutes % 60 != 0)
		{
			throw new Exception("If timeframe > 60 it should be in whole hours");
		}
		if (bars.Count == 0)
		{
			return new List<Bar>();
		}
		int i = 0;
		if (minutes <= 60)
		{
			for (; bars[i].Time.Minute % minutes > 0; i++)
			{
				if (i >= bars.Count)
				{
					return new List<Bar>();
				}
			}
		}
		if (i >= bars.Count)
		{
			return new List<Bar>();
		}
		List<Bar> list = new List<Bar>();
		Bar bar = new Bar();
		bar.OpenPrice = bars[i].OpenPrice;
		bar.HighPrice = bars[i].HighPrice;
		bar.LowPrice = bars[i].LowPrice;
		bar.ClosePrice = bars[i].ClosePrice;
		bar.Time = SnapToTimeframe(bars[i].Time, minutes);
		bar.Volume = bars[i].Volume;
		bar.TickVolume = bars[i].TickVolume;
		DateTime dateTime = bar.Time.AddMinutes(minutes);
		if (minutes == 1440)
		{
			dateTime = new DateTime(dateTime.Year, dateTime.Month, dateTime.Day);
		}
		if (minutes == 10080)
		{
			int dayOfWeek = (int)dateTime.DayOfWeek;
			int num = (7 - dayOfWeek) % 7;
			if (num == 0)
			{
				num = 7;
			}
			dateTime = new DateTime(dateTime.Year, dateTime.Month, dateTime.Day).AddDays(num);
		}
		if (minutes >= 43200)
		{
			dateTime = new DateTime(dateTime.Year, dateTime.Month, 1);
		}
		for (i++; i < bars.Count; i++)
		{
			if (i == bars.Count - 1 && bars[i].Time < dateTime)
			{
				bar.ClosePrice = bars[i].ClosePrice;
				list.Add(bar);
			}
			else if (bars[i].Time >= dateTime)
			{
				bar.ClosePrice = bars[i - 1].ClosePrice;
				list.Add(bar);
				bar = new Bar();
				bar.OpenPrice = bars[i].OpenPrice;
				bar.HighPrice = bars[i].HighPrice;
				bar.LowPrice = bars[i].LowPrice;
				bar.ClosePrice = bars[i].ClosePrice;
				bar.Time = SnapToTimeframe(bars[i].Time, minutes);
				while (dateTime <= bar.Time)
				{
					dateTime = dateTime.AddMinutes(minutes);
				}
				if (minutes == 1440)
				{
					DateTime dateTime2 = bars[i].Time.AddHours(24.0);
					dateTime = new DateTime(dateTime2.Year, dateTime2.Month, dateTime2.Day);
				}
				else if (minutes == 10080)
				{
					int dayOfWeek2 = (int)dateTime.DayOfWeek;
					int num2 = (7 - dayOfWeek2) % 7;
					if (num2 == 0)
					{
						num2 = 7;
					}
					dateTime = new DateTime(dateTime.Year, dateTime.Month, dateTime.Day).AddDays(num2);
				}
				else if (minutes >= 43200)
				{
					dateTime = new DateTime(dateTime.Year, dateTime.Month, 1);
				}
			}
			if (bars[i].HighPrice > bar.HighPrice)
			{
				bar.HighPrice = bars[i].HighPrice;
			}
			if (bars[i].LowPrice < bar.LowPrice)
			{
				bar.LowPrice = bars[i].LowPrice;
			}
			bar.Volume += bars[i].Volume;
			bar.TickVolume += bars[i].TickVolume;
		}
		bar.ClosePrice = bars[i - 1].ClosePrice;
		list.Add(bar);
		foreach (Bar item in list)
		{
			if (item.Volume == 0)
			{
				item.Volume = item.TickVolume;
			}
			if (item.HighPrice == 0.0)
			{
				Math.Max(item.ClosePrice, Math.Max(item.OpenPrice, item.LowPrice));
			}
			if (item.ClosePrice == 0.0)
			{
				Math.Max(item.OpenPrice, Math.Max(item.HighPrice, item.LowPrice));
			}
			if (item.OpenPrice == 0.0)
			{
				Math.Max(item.ClosePrice, Math.Max(item.HighPrice, item.LowPrice));
			}
			if (item.LowPrice == 0.0)
			{
				Math.Min(item.ClosePrice, Math.Max(item.OpenPrice, item.HighPrice));
			}
		}
		return list;
	}

	private static DateTime SnapToTimeframe(DateTime time, int minutes)
	{
		if (minutes >= 43200)
		{
			return new DateTime(time.Year, time.Month, 1);
		}
		if (minutes >= 10080)
		{
			int dayOfWeek = (int)time.DayOfWeek;
			return new DateTime(time.Year, time.Month, time.Day).AddDays(-dayOfWeek);
		}
		if (minutes >= 1440)
		{
			return new DateTime(time.Year, time.Month, time.Day);
		}
		int num = time.Hour * 60 + time.Minute;
		int num2 = num / minutes * minutes;
		return new DateTime(time.Year, time.Month, time.Day, num2 / 60, num2 % 60, 0);
	}

	public static List<Bar> ConvertToW1FromDaily(List<Bar> dailyBars)
	{
		if (dailyBars == null || dailyBars.Count == 0)
		{
			return new List<Bar>();
		}
		List<Bar> list = new List<Bar>();
		Bar bar = null;
		DateTime nextSunday = GetNextSunday(dailyBars[0].Time);
		for (int i = 0; i < dailyBars.Count; i++)
		{
			Bar bar2 = dailyBars[i];
			if (!(bar2.Time == default(DateTime)))
			{
				if (bar == null)
				{
					bar = new Bar
					{
						Time = SnapToSunday(bar2.Time),
						OpenPrice = bar2.OpenPrice,
						HighPrice = bar2.OpenPrice,
						LowPrice = bar2.OpenPrice,
						ClosePrice = bar2.ClosePrice,
						Spread = bar2.Spread,
						TickVolume = 0uL,
						Volume = 0uL
					};
				}
				if (bar2.HighPrice > bar.HighPrice)
				{
					bar.HighPrice = bar2.HighPrice;
				}
				if (bar2.LowPrice < bar.LowPrice)
				{
					bar.LowPrice = bar2.LowPrice;
				}
				if (bar2.Spread < bar.Spread)
				{
					bar.Spread = bar2.Spread;
				}
				bar.TickVolume += bar2.TickVolume;
				bar.Volume += bar2.Volume;
				if (i + 1 >= dailyBars.Count)
				{
					bar.ClosePrice = bar2.ClosePrice;
					list.Add(bar);
					break;
				}
				Bar bar3 = dailyBars[i + 1];
				if (bar3.Time >= nextSunday)
				{
					bar.ClosePrice = bar2.ClosePrice;
					list.Add(bar);
					nextSunday = GetNextSunday(bar3.Time);
					bar = null;
				}
			}
		}
		FixZeroPrices(list);
		return list;
	}

	public static List<Bar> ConvertToMNFromDaily(List<Bar> dailyBars)
	{
		if (dailyBars == null || dailyBars.Count == 0)
		{
			return new List<Bar>();
		}
		List<Bar> list = new List<Bar>();
		Bar bar = null;
		DateTime nextMonth = GetNextMonth(dailyBars[0].Time);
		for (int i = 0; i < dailyBars.Count; i++)
		{
			Bar bar2 = dailyBars[i];
			if (!(bar2.Time == default(DateTime)))
			{
				if (bar == null)
				{
					bar = new Bar
					{
						Time = new DateTime(bar2.Time.Year, bar2.Time.Month, 1),
						OpenPrice = bar2.OpenPrice,
						HighPrice = bar2.OpenPrice,
						LowPrice = bar2.OpenPrice,
						ClosePrice = bar2.ClosePrice,
						Spread = bar2.Spread,
						TickVolume = 0uL,
						Volume = 0uL
					};
				}
				if (bar2.HighPrice > bar.HighPrice)
				{
					bar.HighPrice = bar2.HighPrice;
				}
				if (bar2.LowPrice < bar.LowPrice)
				{
					bar.LowPrice = bar2.LowPrice;
				}
				if (bar2.Spread < bar.Spread)
				{
					bar.Spread = bar2.Spread;
				}
				bar.TickVolume += bar2.TickVolume;
				bar.Volume += bar2.Volume;
				if (i + 1 >= dailyBars.Count)
				{
					bar.ClosePrice = bar2.ClosePrice;
					list.Add(bar);
					break;
				}
				Bar bar3 = dailyBars[i + 1];
				if (bar3.Time >= nextMonth)
				{
					bar.ClosePrice = bar2.ClosePrice;
					list.Add(bar);
					nextMonth = GetNextMonth(bar3.Time);
					bar = null;
				}
			}
		}
		FixZeroPrices(list);
		return list;
	}

	private static DateTime SnapToSunday(DateTime time)
	{
		int dayOfWeek = (int)time.DayOfWeek;
		return new DateTime(time.Year, time.Month, time.Day).AddDays(-dayOfWeek);
	}

	private static DateTime GetNextSunday(DateTime time)
	{
		int dayOfWeek = (int)time.DayOfWeek;
		int num = (7 - dayOfWeek) % 7;
		if (num == 0)
		{
			num = 7;
		}
		return new DateTime(time.Year, time.Month, time.Day).AddDays(num);
	}

	private static DateTime GetNextMonth(DateTime time)
	{
		if (time.Month >= 12)
		{
			return new DateTime(time.Year + 1, 1, 1);
		}
		return new DateTime(time.Year, time.Month + 1, 1);
	}

	private static void FixZeroPrices(List<Bar> bars)
	{
		foreach (Bar bar in bars)
		{
			if (bar.Volume == 0)
			{
				bar.Volume = bar.TickVolume;
			}
			if (bar.HighPrice == 0.0)
			{
				bar.HighPrice = Math.Max(bar.ClosePrice, Math.Max(bar.OpenPrice, bar.LowPrice));
			}
			if (bar.ClosePrice == 0.0)
			{
				bar.ClosePrice = Math.Max(bar.OpenPrice, Math.Max(bar.HighPrice, bar.LowPrice));
			}
			if (bar.OpenPrice == 0.0)
			{
				bar.OpenPrice = Math.Max(bar.ClosePrice, Math.Max(bar.HighPrice, bar.LowPrice));
			}
			if (bar.LowPrice == 0.0)
			{
				bar.LowPrice = Math.Min(bar.ClosePrice, Math.Min(bar.OpenPrice, bar.HighPrice));
			}
		}
	}

	private void RequestQuoteHistoryMonthInternal(string symbol, int year, int month, int day)
	{
		if (!Symbols.Exist(symbol))
		{
			throw new InvalidSymbolException(symbol + " not exist");
		}
		QuoteHistory.ReqSend(Connection, symbol, Date.Convert(4, 1, 1), Date.Convert(day, month, year - 1970)).Wait();
	}

	public void RequestQuoteHistoryTodayInternal(string symbol)
	{
		if (!Symbols.Exist(symbol))
		{
			throw new InvalidSymbolException(symbol + " not exist");
		}
		QuoteHistory.ReqStart(Connection, symbol, 33).Wait();
	}

	public Task<List<Bar>> DownloadQuoteHistoryMonthAsync(string symbol, int year, int month, int day, int timeFrame, int timeoutMs = 15000)
	{
		return Task.Run(async delegate
		{
			DateTime start = DateTime.Now;
			while (true)
			{
				try
				{
					return DownloadQuoteHistoryMonth(symbol, year, month, day, timeFrame, timeoutMs);
				}
				catch (DoubleRequestException)
				{
					if (DateTime.Now.Subtract(start).TotalMilliseconds > (double)timeoutMs)
					{
						throw new TimeoutException("Cannot DownloadQuoteHistory in " + timeoutMs + " ms");
					}
					await Task.Delay(100);
				}
			}
		});
	}

	public List<Bar> DownloadQuoteHistoryMonth(string symbol, int year, int month, int day, int timeFrame, int timeoutMs = 15000)
	{
		if (!DownloadQuoteHistoryLock.TryAdd(symbol, new ManualResetEvent(initialState: false)))
		{
			throw new DoubleRequestException("Another quote history request for " + symbol + " still running");
		}
		try
		{
			Log.trace("DownloadQuoteHistoryMonth");
			if (!Symbols.Exist(symbol))
			{
				throw new InvalidSymbolException(symbol + " not exist");
			}
			if (!Connected)
			{
				Connect();
			}
			HistoryRequest historyRequest = new HistoryRequest();
			if (!ActiveRequests.TryAdd(symbol, historyRequest))
			{
				throw new DoubleRequestException("Previuos request still running for " + symbol);
			}
			try
			{
				RequestQuoteHistoryMonthInternal(symbol, year, month, day);
				if (!historyRequest.Event.WaitOne(timeoutMs))
				{
					throw new TimeoutException("Cannot DownloadQuoteHistory in " + timeoutMs + " ms");
				}
				if (historyRequest.Error != null)
				{
					ExceptionDispatchInfo.Capture(historyRequest.Error).Throw();
				}
				if (timeFrame >= 10080)
				{
					List<Bar> dailyBars = ConvertToTimeframe(historyRequest.Bars, 1440);
					if (timeFrame >= 43200)
					{
						return ConvertToMNFromDaily(dailyBars);
					}
					return ConvertToW1FromDaily(dailyBars);
				}
				return ConvertToTimeframe(historyRequest.Bars, timeFrame);
			}
			finally
			{
				ActiveRequests.TryRemove(symbol, out var _);
			}
		}
		finally
		{
			if (DownloadQuoteHistoryLock.TryRemove(symbol, out var value2))
			{
				value2.Set();
			}
		}
	}

	public Task<List<Bar>> DownloadQuoteHistoryTodayAsync(string symbol, int timeFrame, int timeoutMs = 15000)
	{
		return Task.Run(async delegate
		{
			DateTime start = DateTime.Now;
			while (true)
			{
				try
				{
					return DownloadQuoteHistoryToday(symbol, timeFrame, timeoutMs);
				}
				catch (DoubleRequestException)
				{
					if (DateTime.Now.Subtract(start).TotalMilliseconds > (double)timeoutMs)
					{
						throw new TimeoutException("Cannot DownloadQuoteHistory in " + timeoutMs + " ms");
					}
					await Task.Delay(100);
				}
			}
		});
	}

	public List<Bar> DownloadQuoteHistoryToday(string symbol, int timeFrame, int timeoutMs = 15000)
	{
		if (!DownloadQuoteHistoryLock.TryAdd(symbol, new ManualResetEvent(initialState: false)))
		{
			throw new DoubleRequestException("Another quote history request for " + symbol + " still running");
		}
		try
		{
			Log.trace("DownloadQuoteHistoryToday");
			if (!Symbols.Exist(symbol))
			{
				throw new InvalidSymbolException(symbol + " not exist");
			}
			if (!Connected)
			{
				Connect();
			}
			HistoryRequest historyRequest = new HistoryRequest();
			if (!ActiveRequests.TryAdd(symbol, historyRequest))
			{
				throw new DoubleRequestException("Previuos request still running");
			}
			try
			{
				RequestQuoteHistoryTodayInternal(symbol);
				if (!historyRequest.Event.WaitOne(timeoutMs))
				{
					throw new TimeoutException("Cannot DownloadQuoteHistory in " + timeoutMs + " ms");
				}
				if (historyRequest.Error != null)
				{
					ExceptionDispatchInfo.Capture(historyRequest.Error).Throw();
				}
				if (timeFrame >= 10080)
				{
					List<Bar> dailyBars = ConvertToTimeframe(historyRequest.Bars, 1440);
					if (timeFrame >= 43200)
					{
						return ConvertToMNFromDaily(dailyBars);
					}
					return ConvertToW1FromDaily(dailyBars);
				}
				return ConvertToTimeframe(historyRequest.Bars, timeFrame);
			}
			finally
			{
				ActiveRequests.TryRemove(symbol, out var _);
			}
		}
		finally
		{
			if (DownloadQuoteHistoryLock.TryRemove(symbol, out var value2))
			{
				value2.Set();
			}
		}
	}

	private void DownloadQuoteHistoryUpdate(MT5API sender, QuoteHistoryEventArgs progress)
	{
		if (ActiveRequests.TryGetValue(progress.Symbol, out var value))
		{
			value.Bars = progress.Bars;
			value.Event.Set();
		}
	}

	internal void OnQuoteHistoryErrorCall(string symbol, Exception ex)
	{
		Log.warn("Quote history for " + symbol + " failed: " + ex.Message);
		if (ActiveRequests.TryGetValue(symbol, out var value))
		{
			value.Error = ex;
			value.Event.Set();
		}
	}

	public Order[] GetOpenedOrders(OrderSort sort = OrderSort.OpenTime, bool ascending = true)
	{
		Orders.Opened.TryRemove(0L, out var _);
		List<Order> list = Orders.Opened.Values.ToList();
		switch (sort)
		{
		case OrderSort.CloseTime:
			if (ascending)
			{
				list.Sort((Order s1, Order s2) => s1.CloseTime.CompareTo(s2.CloseTime));
			}
			else
			{
				list.Sort((Order s1, Order s2) => s2.CloseTime.CompareTo(s1.CloseTime));
			}
			break;
		case OrderSort.OpenTime:
			if (ascending)
			{
				list.Sort((Order s1, Order s2) => s1.OpenTime.CompareTo(s2.OpenTime));
			}
			else
			{
				list.Sort((Order s1, Order s2) => s2.OpenTime.CompareTo(s1.OpenTime));
			}
			break;
		}
		foreach (Order item in list)
		{
			try
			{
				if (Symbols.Exist(item.Symbol) && item.Commission > 0.0 && (Symbols.Infos?.Count ?? 0) > 0)
				{
					item.Commission = CommissionOrZero(item.Commission, item.OpenPrice, Symbols.GetInfo(item.Symbol).Digits, GetTickSize(item.Symbol));
					if (item.DealInternalIn != null)
					{
						item.DealInternalIn.Commission = CommissionOrZero(item.DealInternalIn.Commission, item.DealInternalIn.OpenPrice, Symbols.GetInfo(item.Symbol).Digits, GetTickSize(item.Symbol));
					}
				}
				if (item.Commission == 0.0 && item.DealInternalIn != null && Symbols.Exist(item.Symbol))
				{
					double num = CalculateCommissionFromRules(item.Symbol, item.Lots, item.OpenPrice);
					if (num != 0.0)
					{
						item.Commission = num;
						item.DealInternalIn.Commission = num;
					}
				}
			}
			catch
			{
			}
		}
		return list.ToArray();
	}

	internal double CalculateCommissionFromRules(string symbol, double lots, double openPrice)
	{
		try
		{
			ComissionInfo comission = Symbols.GetComission(symbol);
			if (comission == null || comission.Comissions == null || comission.Comissions.Length == 0)
			{
				return 0.0;
			}
			if (comission.Period != CommissionPeriod.vPerInstantCommission)
			{
				return 0.0;
			}
			if (comission.InstantType == InstantCommissionType.vOutDealsCommission)
			{
				return 0.0;
			}
			Comission comission2 = comission.Comissions[0];
			double value = 0.0;
			switch (comission2.UnitMode)
			{
			case vCommissionUnitMode.vPerDealCommission:
				value = comission2.UnitValue;
				break;
			case vCommissionUnitMode.vPerLotCommission:
				value = comission2.UnitValue * lots;
				break;
			case vCommissionUnitMode.vPerValueCommission:
			{
				SymbolInfo info = Symbols.GetInfo(symbol);
				value = comission2.UnitValue * lots * info.ContractSize * openPrice / 1000000.0;
				break;
			}
			}
			if (comission2.MinValue > 0.0 && Math.Abs(value) < comission2.MinValue)
			{
				value = comission2.MinValue;
			}
			if (comission2.MaxValue > 0.0 && Math.Abs(value) > comission2.MaxValue)
			{
				value = comission2.MaxValue;
			}
			return 0.0 - Math.Abs(value);
		}
		catch
		{
			return 0.0;
		}
	}

	public Order GetOpenedOrder(long ticket)
	{
		lock (Orders)
		{
			if (Orders.Opened.TryGetValue(ticket, out var value))
			{
				return value;
			}
			return null;
		}
	}

	private void OnConnectThread(object args)
	{
		try
		{
			this.OnConnectProgress?.Invoke(this, (ConnectEventArgs)args);
		}
		catch (Exception ex)
		{
			Log.exception(ex, this);
		}
	}

	internal void OnOrderHisotyCall(OrderHistoryEventArgs args)
	{
		ThreadPool.QueueUserWorkItem(OnOrderHisotyThread, args, ProcessEventTimeoutMs);
	}

	private void OnOrderHisotyThread(object args)
	{
		try
		{
			this.OnOrderHistory?.Invoke(this, (OrderHistoryEventArgs)args);
		}
		catch (Exception ex)
		{
			Log.exception(ex, this);
		}
	}

	internal async Task OnQuoteCall(Quote quote)
	{
		UpdateProfitsAsync(quote);
		LastQuoteTime = quote.Time;
		HandleTimesAndSalesQuote(quote);
		if (GetQuoteEvents.TryGetValue(quote.Symbol, out var evnt))
		{
			evnt.Pulse();
		}
		ThreadPool.QueueUserWorkItem(OnQuoteThread, quote, ProcessEventTimeoutMs);
	}

	private void OnQuoteThread(object args)
	{
		try
		{
			this.OnQuote?.Invoke(this, (Quote)args);
		}
		catch (Exception ex)
		{
			Log.exception(ex, this);
		}
	}

	internal void OnSymbolsUpdateCall()
	{
		ThreadPool.QueueUserWorkItem(OnSymbolsUpdateThread, null, ProcessEventTimeoutMs);
	}

	private void OnSymbolsUpdateThread(object args)
	{
		try
		{
			this.OnSymbolsUpdate?.Invoke(this);
		}
		catch (Exception ex)
		{
			Log.exception(ex, this);
		}
	}

	internal void OnOrderUpdateCall(OrderUpdate[] update)
	{
		foreach (OnOrderUpdate key in UpdateWaiters.Keys)
		{
			foreach (OrderUpdate update2 in update)
			{
				try
				{
					key(this, update2);
				}
				catch (Exception ex)
				{
					Log.exception(ex, this);
				}
			}
		}
		try
		{
			foreach (OrderUpdate update3 in update)
			{
				Orders.Api_OnOrderUpdate(this, update3);
			}
		}
		catch (Exception ex2)
		{
			Log.exception(ex2, this);
		}
		try
		{
			foreach (OrderUpdate orderUpdate in update)
			{
				if (orderUpdate.Order != null && RequestIds.TryGetValue(orderUpdate.Order.Ticket, out var value))
				{
					orderUpdate.Order.RequestId = value;
				}
			}
		}
		catch (Exception ex3)
		{
			Log.exception(ex3, this);
		}
		try
		{
			Order[] openedOrders = GetOpenedOrders();
			foreach (Order order in openedOrders)
			{
				if ((order.OrderType == OrderType.Buy || order.OrderType == OrderType.Sell) && Symbols.Exist(order.Symbol))
				{
					if (!Subscriber.Subscribed(order.Symbol))
					{
						Subscribe(order.Symbol);
					}
					else
					{
						Subscriber.ResubscribeIfStale(order.Symbol);
					}
				}
			}
		}
		catch (Exception ex4)
		{
			Log.exception(ex4, this);
		}
		ThreadPool.QueueUserWorkItem(OnOrderUpdateThread, update, ProcessEventTimeoutMs);
	}

	private async void OnOrderUpdateThread(object args)
	{
		try
		{
			OrderUpdate[] update = (OrderUpdate[])args;
			OrderUpdate[] array = update;
			foreach (OrderUpdate item in array)
			{
				if (item.Type != UpdateType.Cancelling && item.Type != UpdateType.Started && item.Type != UpdateType.Filled && item.Type != 0)
				{
					await UpdateProfitsAsync();
					this.OnOrderUpdate?.Invoke(this, item);
				}
				else if (EnableAllOrderUpdates)
				{
					this.OnOrderUpdate?.Invoke(this, item);
				}
			}
		}
		catch (Exception ex2)
		{
			Exception ex = ex2;
			Log.exception(ex, this);
		}
	}

	internal void OnSymbolUpdateCall(SymbolUpdate update)
	{
		ThreadPool.QueueUserWorkItem(OnSymbolUpdateThread, update, ProcessEventTimeoutMs);
	}

	private void OnSymbolUpdateThread(object args)
	{
		try
		{
			this.OnSymbolUpdate?.Invoke(this, (SymbolUpdate)args);
		}
		catch (Exception ex)
		{
			Log.exception(ex, this);
		}
	}

	internal void OnOrderProgressCall(OrderProgress[] progress)
	{
		try
		{
			foreach (OrderProgress orderProgress in progress)
			{
				long num = orderProgress.TradeResult.TicketNumber;
				if (orderProgress.TradeRequest.DealTicket != 0)
				{
					num = orderProgress.TradeRequest.DealTicket;
				}
				else if (orderProgress.TradeRequest.OrderTicket != 0)
				{
					num = orderProgress.TradeRequest.OrderTicket;
				}
				if (num != 0)
				{
					if (RequestIds.TryGetValue(num, out var value))
					{
						RequestIds.TryUpdate(num, orderProgress.TradeRequest.RequestId, value);
					}
					else
					{
						RequestIds.TryAdd(num, orderProgress.TradeRequest.RequestId);
					}
				}
			}
		}
		catch (Exception ex)
		{
			Log.exception(ex, this);
		}
		foreach (OnOrderProgress key in ProgressWaiters.Keys)
		{
			foreach (OrderProgress progress2 in progress)
			{
				try
				{
					key(this, progress2);
				}
				catch (Exception ex2)
				{
					Log.exception(ex2, this);
				}
			}
		}
		if (this.OnOrderProgress != null)
		{
			ThreadPool.QueueUserWorkItem(OnOrderProgressThread, progress, ProcessEventTimeoutMs);
		}
	}

	private void OnOrderProgressThread(object args)
	{
		try
		{
			OrderProgress[] array = (OrderProgress[])args;
			OrderProgress[] array2 = array;
			foreach (OrderProgress progress in array2)
			{
				this.OnOrderProgress?.Invoke(this, progress);
			}
		}
		catch (Exception ex)
		{
			Log.exception(ex, this);
		}
	}

	public void ChangePassword(string password, bool isInvestor = false)
	{
		if (password.Length > 16)
		{
			password = password.Substring(0, 16);
		}
		OutBuf outBuf = new OutBuf();
		outBuf.ByteToBuffer(12);
		if (isInvestor)
		{
			outBuf.ByteToBuffer(1);
		}
		else
		{
			outBuf.ByteToBuffer(0);
		}
		outBuf.Add(AuthenticationHash(password));
		byte[] array = new byte[256];
		Encoding.Unicode.GetBytes(password).CopyTo(array, 0);
		Random random = new Random();
		for (int i = (password.Length + 1) * 2; i < array.Length; i += 2)
		{
			BitConverter.GetBytes((ushort)random.Next(0, 65535)).CopyTo(array, i);
		}
		outBuf.Add(Crypt.Encode(array, AuthenticationHash(Password)));
		TaskCompletionSource<Msg> taskCompletionSource = (ChangePasswordResult = new TaskCompletionSource<Msg>(TaskCreationOptions.RunContinuationsAsynchronously));
		try
		{
			Connection.SendPacket(107, outBuf).Wait();
			if (!taskCompletionSource.Task.Wait(30000))
			{
				throw new TimeoutException("No reply to change password request");
			}
		}
		finally
		{
			ChangePasswordResult = null;
		}
		if (taskCompletionSource.Task.Result != 0)
		{
			throw new ServerException(taskCompletionSource.Task.Result);
		}
		if (!isInvestor)
		{
			Password = password;
		}
	}

	private byte[] AuthenticationHash(string password)
	{
		if (password.Length > 16)
		{
			password = password.Substring(0, 16);
		}
		byte[] array = new byte[8 + password.Length * 2 + 4];
		BitConverter.GetBytes(User).CopyTo(array, 0);
		Encoding.Unicode.GetBytes(password).CopyTo(array, 8);
		Encoding.Unicode.GetBytes("MQ").CopyTo(array, 8 + password.Length * 2);
		MD5Managed mD5Managed = new MD5Managed();
		mD5Managed.HashCore(array, 0, array.Length);
		mD5Managed.HashFinal();
		return mD5Managed.Hash;
	}

	[MethodImpl(MethodImplOptions.Synchronized)]
	internal void SetConnection(Connection connection, CmdHandler cmdHandler)
	{
		if (CmdHandler != null && CmdHandler != cmdHandler)
		{
			CmdHandler.StopCmdHandler();
		}
		if (Connection != null && Connection != connection)
		{
			Connection.Close();
		}
		Connection = connection;
		CmdHandler = cmdHandler;
	}

	public bool IsQuoteSession(string symbol)
	{
		List<Session>[] quotes = Symbols.Sessions[symbol].Quotes;
		List<Session> list = quotes[(int)ServerTime.DayOfWeek];
		foreach (Session item in list)
		{
			if (ServerTime.TimeOfDay.TotalMinutes > (double)item.StartTime && ServerTime.TimeOfDay.TotalMinutes < (double)item.EndTime)
			{
				return true;
			}
		}
		return false;
	}

	public bool IsTradeSession(string symbol)
	{
		List<Session>[] trades = Symbols.Sessions[symbol].Trades;
		List<Session> list = trades[(int)ServerTime.DayOfWeek];
		foreach (Session item in list)
		{
			if (ServerTime.TimeOfDay.TotalMinutes > (double)item.StartTime && ServerTime.TimeOfDay.TotalMinutes < (double)item.EndTime)
			{
				return true;
			}
		}
		return false;
	}

	public static int PingHost(string host, int port = 443)
	{
		DateTime now = DateTime.Now;
		using (TcpClient tcpClient = new TcpClient())
		{
			tcpClient.Connect(host, port);
		}
		int num = (int)(DateTime.Now.Subtract(now).TotalMinutes * 60.0 * 1000.0);
		return num * 2;
	}

	private static async Task<int> PingAddressAsync(string host, int port, int timeoutMs)
	{
		DateTime start = DateTime.UtcNow;
		try
		{
			IPAddress allowed = null;
			Func<IPAddress, bool> filter = ConnectAddressFilter;
			if (filter != null)
			{
				using CancellationTokenSource cts = new CancellationTokenSource(timeoutMs);
				allowed = (await SecureSocket.ResolveAllowed(host, filter, cts.Token).ConfigureAwait(continueOnCapturedContext: false))[0];
			}
			using TcpClient client = ((allowed != null) ? new TcpClient(allowed.AddressFamily) : new TcpClient());
			Task connectTask = ((allowed != null) ? client.ConnectAsync(allowed, port) : client.ConnectAsync(host, port));
			if (await Task.WhenAny(new Task[2]
			{
				connectTask,
				Task.Delay(timeoutMs)
			}).ConfigureAwait(continueOnCapturedContext: false) != connectTask)
			{
				return int.MaxValue;
			}
			await connectTask.ConfigureAwait(continueOnCapturedContext: false);
			if (!client.Connected)
			{
				return int.MaxValue;
			}
			return (int)(DateTime.UtcNow - start).TotalMilliseconds;
		}
		catch
		{
			return int.MaxValue;
		}
	}

	private async Task<List<KeyValuePair<AccessInfo, AddressRec[]>>> OrderMembersByPingAsync(List<KeyValuePair<AccessInfo, AddressRec[]>> serverList)
	{
		List<KeyValuePair<AccessInfo, AddressRec[]>> valid = serverList.Where((KeyValuePair<AccessInfo, AddressRec[]> i) => i.Value != null && i.Value.Length != 0).ToList();
		if (valid.Count <= 1)
		{
			return valid;
		}
		IEnumerable<Task<KeyValuePair<int, KeyValuePair<AccessInfo, AddressRec[]>>>> pingTasks = valid.Select(async delegate(KeyValuePair<AccessInfo, AddressRec[]> item)
		{
			int ping = int.MaxValue;
			try
			{
				KeyValuePair<string, int> hp = HostAndPort.Parse(item.Value[0].Address);
				if (!IsLocalNetwork(hp.Key))
				{
					ping = await PingAddressAsync(hp.Key, hp.Value, PingTimeoutMs).ConfigureAwait(continueOnCapturedContext: false);
				}
			}
			catch
			{
			}
			return new KeyValuePair<int, KeyValuePair<AccessInfo, AddressRec[]>>(ping, item);
		});
		List<KeyValuePair<AccessInfo, AddressRec[]>> ordered = (from r in await Task.WhenAll(pingTasks).ConfigureAwait(continueOnCapturedContext: false)
			where r.Key != int.MaxValue
			orderby r.Key
			select r.Value).ToList();
		return (ordered.Count > 0) ? ordered : valid;
	}

	public ClusterDetails ClusterDetails()
	{
		if (ClusterSummary != null)
		{
			ClusterDetails clusterDetails = new ClusterDetails
			{
				General = ClusterSummary
			};
			clusterDetails.Servers = new Dictionary<string, AddressRec[]>();
			foreach (KeyValuePair<AccessInfo, AddressRec[]> clusterMember in ClusterMembers)
			{
				if (!clusterDetails.Servers.ContainsKey(clusterMember.Key.ServerName))
				{
					clusterDetails.Servers.Add(clusterMember.Key.ServerName, clusterMember.Value);
					continue;
				}
				for (int i = 0; i < int.MaxValue; i++)
				{
					if (!clusterDetails.Servers.ContainsKey(clusterMember.Key.ServerName + " " + i))
					{
						clusterDetails.Servers.Add(clusterMember.Key.ServerName + " " + i, clusterMember.Value);
						break;
					}
				}
			}
			return clusterDetails;
		}
		return null;
	}

	public Bar[] DownloadQuoteHistory(string symbol, DateTime from, DateTime to, int timeFrame)
	{
		DateTime dateTime = to;
		SortedDictionary<DateTime, Bar> sortedDictionary = new SortedDictionary<DateTime, Bar>();
		if (from > ServerTime.AddHours(24.0))
		{
			List<Bar> list = DownloadQuoteHistoryToday(symbol, timeFrame);
			foreach (Bar item in list)
			{
				if (item.Time >= from && item.Time <= dateTime && !sortedDictionary.ContainsKey(item.Time))
				{
					sortedDictionary.Add(item.Time, item);
				}
			}
		}
		else
		{
			List<Bar> list2 = new List<Bar>();
			while (dateTime > from)
			{
				list2.AddRange(DownloadQuoteHistoryMonth(symbol, dateTime.Year, dateTime.Month, dateTime.Day, 1));
				dateTime = dateTime.AddMonths(-1);
			}
			list2.Sort((Bar s1, Bar s2) => s1.Time.CompareTo(s2.Time));
			list2 = ConvertToTimeframe(list2, timeFrame);
			foreach (Bar item2 in list2)
			{
				if (item2.Time >= from && item2.Time <= to && !sortedDictionary.ContainsKey(item2.Time))
				{
					sortedDictionary.Add(item2.Time, item2);
				}
			}
		}
		return sortedDictionary.Values.ToArray();
	}

	public Task<Bar[]> DownloadQuoteHistoryAsync(string symbol, DateTime from, DateTime to, int timeFrame)
	{
		return Task.Run(async delegate
		{
			while (true)
			{
				try
				{
					return DownloadQuoteHistory(symbol, from, to, timeFrame);
				}
				catch (DoubleRequestException)
				{
					await Task.Delay(100);
				}
			}
		});
	}

	public void MailBodyRequest(long id)
	{
		Mail.SendMailRequest(id);
	}

	public List<EquityPoint> CalculateEquityHistory(DateTime from, MT5API api, EquityTimeframe timeframe, bool excludeSameBars = true)
	{
		List<EquityPoint> list = new EquityHistory().CalculateEquityHistory(from, api, timeframe, excludeSameBars);
		CalculateDrawdown(list);
		return list;
	}

	internal void CalculateDrawdown(List<EquityPoint> portfolioValues)
	{
		double balance = portfolioValues[0].Balance;
		double equity = portfolioValues[0].Equity;
		foreach (EquityPoint portfolioValue in portfolioValues)
		{
			if (portfolioValue.Balance > balance)
			{
				balance = portfolioValue.Balance;
			}
			if (balance > 0.0)
			{
				portfolioValue.BalanceDrawdownRelative = (balance - portfolioValue.Balance) / balance;
			}
			portfolioValue.BalanceDrawdownRaw = balance - portfolioValue.Balance;
			if (portfolioValue.Equity > equity)
			{
				equity = portfolioValue.Equity;
			}
			if (equity > 0.0)
			{
				portfolioValue.EquityDrawdownRelative = (equity - portfolioValue.Equity) / equity;
			}
			portfolioValue.EquityDrawdownRaw = equity - portfolioValue.Equity;
		}
	}

	public Order[] ClosedOrders()
	{
		return Orders.Closed.Values.ToArray();
	}

	public void SubscribeTimesAndSales(string symbol, int cacheCapacity = 1000)
	{
		SubscribeTimesAndSalesAsync(symbol, cacheCapacity).Wait();
	}

	public Task SubscribeTimesAndSalesAsync(string symbol, int cacheCapacity = 1000)
	{
		return TimesAndSales.SubscribeAsync(symbol, cacheCapacity);
	}

	public void SubscribeTimesAndSales(string[] symbols, int cacheCapacity = 1000)
	{
		SubscribeTimesAndSalesAsync(symbols, cacheCapacity).Wait();
	}

	public async Task SubscribeTimesAndSalesAsync(string[] symbols, int cacheCapacity = 1000)
	{
		if (symbols == null)
		{
			throw new ArgumentNullException("symbols");
		}
		foreach (string symbol in symbols.Where((string s) => !string.IsNullOrWhiteSpace(s)).Distinct<string>(StringComparer.InvariantCultureIgnoreCase))
		{
			await SubscribeTimesAndSalesAsync(symbol, cacheCapacity).ConfigureAwait(continueOnCapturedContext: false);
		}
	}

	public void UnsubscribeTimesAndSales(string symbol)
	{
		TimesAndSales.Unsubscribe(symbol);
	}

	public void UnsubscribeTimesAndSales(string[] symbols)
	{
		TimesAndSales.Unsubscribe(symbols);
	}

	public void UnsubscribeAllTimesAndSales()
	{
		TimesAndSales.UnsubscribeAll();
	}

	public bool IsSubscribedTimesAndSales(string symbol)
	{
		return TimesAndSales.IsSubscribed(symbol);
	}

	public TimesAndSalesRecord[] GetTimesAndSalesSnapshot(string symbol, int maxRecords = 0)
	{
		return TimesAndSales.GetSnapshot(symbol, maxRecords);
	}

	public void RequestTimesAndSalesHistory(string symbol, int year, int month, int day, int maxRecords = 0)
	{
		TimesAndSales.RequestHistory(symbol, year, month, day, maxRecords);
	}

	public Task<TimesAndSalesRecord[]> GetTimesAndSalesHistoryAsync(string symbol, int year, int month, int day, int maxRecords = 0, CancellationToken cancellation = default(CancellationToken))
	{
		return TimesAndSales.GetHistoryAsync(symbol, year, month, day, maxRecords, cancellation);
	}

	public TimesAndSalesRecord[] GetTimesAndSalesHistory(string symbol, int year, int month, int day, int maxRecords = 0)
	{
		return GetTimesAndSalesHistoryAsync(symbol, year, month, day, maxRecords).GetAwaiter().GetResult();
	}

	public void StopTimesAndSalesHistory(string symbol)
	{
		TimesAndSales.StopHistory(symbol);
	}

	internal void HandleTimesAndSalesQuote(Quote quote)
	{
		if (TimesAndSalesManagers.TryGetValue(this, out var value))
		{
			value.HandleLiveQuote(quote);
		}
	}

	internal void HandleTimesAndSalesHistory(TickHistoryEventArgs args)
	{
		if (TimesAndSalesManagers.TryGetValue(this, out var value))
		{
			value.HandleHistory(args);
		}
	}

	internal void OnTimesAndSalesCall(TimesAndSalesRecord record)
	{
		ThreadPool.QueueUserWorkItem(onTimesAndSales, record, ProcessEventTimeoutMs);
	}

	private void onTimesAndSales(object args)
	{
		try
		{
			this.OnTimesAndSales?.Invoke(this, (TimesAndSalesRecord)args);
		}
		catch (Exception ex)
		{
			Log.exception(ex, this);
		}
	}

	internal void OnTimesAndSalesHistoryCall(TimesAndSalesHistoryEventArgs args)
	{
		ThreadPool.QueueUserWorkItem(onTimesAndSalesHistory, args, ProcessEventTimeoutMs);
	}

	private void onTimesAndSalesHistory(object args)
	{
		try
		{
			this.OnTimesAndSalesHistory?.Invoke(this, (TimesAndSalesHistoryEventArgs)args);
		}
		catch (Exception ex)
		{
			Log.exception(ex, this);
		}
	}

	public void TickHistoryRequest(string symbol, int startYear, int startMonth, int startDay)
	{
		if (!TickHistRequests.TryAdd(symbol, new TickHistReq(symbol, startYear, startMonth, startDay)))
		{
			throw new Exception("Previuos quote history request for " + symbol + " is still running");
		}
		new TickHistory(this).RequestTickHistory(symbol, startYear, startMonth, startDay, 0u);
	}

	public void TickHistoryStop(string symbol)
	{
		TickHistRequests.TryRemove(symbol, out var _);
	}
}
