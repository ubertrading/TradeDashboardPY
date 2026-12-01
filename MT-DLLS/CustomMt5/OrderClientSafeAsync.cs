using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace mtapi.mt5;

public sealed class OrderClientSafeAsync
{
	private sealed class SendKey
	{
		private static readonly TimeSpan ClockTolerance = TimeSpan.FromMinutes(2.0);

		public readonly long ExpertId;

		public readonly bool CallerExpertId;

		public readonly string Symbol;

		public readonly OrderType Type;

		public readonly double Lots;

		public readonly string Comment;

		public readonly DateTime NotBefore;

		public SendKey(long expertId, bool callerExpertId, string symbol, OrderType type, double lots, string comment, DateTime serverTimeAtSend)
		{
			ExpertId = expertId;
			CallerExpertId = callerExpertId;
			Symbol = symbol;
			Type = type;
			Lots = lots;
			Comment = comment;
			NotBefore = serverTimeAtSend - ClockTolerance;
		}

		public bool Matches(Order o)
		{
			if (o == null || o.ExpertId != ExpertId)
			{
				return false;
			}
			if (!CallerExpertId)
			{
				return true;
			}
			return string.Equals(o.Symbol, Symbol, StringComparison.OrdinalIgnoreCase) && SameSide(o.OrderType, Type) && Math.Abs(o.Lots - Lots) < 1E-08 && CommentMatches(Comment, o.Comment) && o.OpenTime >= NotBefore;
		}

		private static bool SameSide(OrderType actual, OrderType requested)
		{
			if (actual == requested)
			{
				return true;
			}
			return (actual == OrderType.Buy || actual == OrderType.Sell) && IsBuy(actual) == IsBuy(requested);
		}

		private static bool IsBuy(OrderType t)
		{
			return t == OrderType.Buy || t == OrderType.BuyLimit || t == OrderType.BuyStop || t == OrderType.BuyStopLimit;
		}

		private static bool CommentMatches(string requested, string actual)
		{
			if (string.IsNullOrEmpty(requested) || string.IsNullOrEmpty(actual))
			{
				return true;
			}
			return actual.StartsWith(requested, StringComparison.Ordinal) || requested.StartsWith(actual, StringComparison.Ordinal);
		}
	}

	private enum CloseState
	{
		StillOpen,
		Reduced,
		Gone
	}

	private static long _lastExpertId;

	public int TradeTimeoutSafe { get; set; } = 60000;


	public int LateReplyGraceMs { get; set; } = 5000;


	public MT5API Api { get; }

	public OrderClientSafeAsync(MT5API api)
	{
		Api = api ?? throw new ArgumentNullException("api");
	}

	public async Task<Order> OrderSendAsync(string symbol, double lots, double price, OrderType type, double sl = 0.0, double tp = 0.0, ulong deviation = 0uL, string comment = null, FillPolicy fillPolicy = FillPolicy.Any, TradeType tradeType = TradeType.Transfer, double stoplimit = 0.0, Expiration expiration = null, long closeByTicket = 0L, PlacedType placedType = PlacedType.Manually, long expertId = 0L, CancellationToken ct = default(CancellationToken))
	{
		DateTime startUtc = DateTime.UtcNow;
		SendKey key = new SendKey((expertId != 0L) ? expertId : MakeExpertId(), expertId != 0, symbol, type, lots, comment, Api.ServerTime);
		int attempt = 1;
		Exception last;
		while (true)
		{
			ct.ThrowIfCancellationRequested();
			try
			{
				return await Api.OrderSendAsyncTask(symbol, lots, price, type, sl, tp, deviation, comment, key.ExpertId, fillPolicy, tradeType, stoplimit, expiration, closeByTicket, placedType).ConfigureAwait(continueOnCapturedContext: false);
			}
			catch (TradeTimeoutException ex3)
			{
				TradeTimeoutException ex2 = ex3;
				last = ex2;
			}
			catch (ConnectException ex4)
			{
				ConnectException ex = ex4;
				last = ex;
			}
			Order found = await FindSentOrderAsync(key, ct).ConfigureAwait(continueOnCapturedContext: false);
			if (found != null)
			{
				return found;
			}
			if (Expired(startUtc))
			{
				break;
			}
			await DelayBackoffAsync(attempt, ct).ConfigureAwait(continueOnCapturedContext: false);
			attempt++;
		}
		throw new TradeTimeoutException($"Cannot send order in {TradeTimeoutSafe / 1000} seconds", last);
	}

	private async Task<Order> FindSentOrderAsync(SendKey key, CancellationToken ct)
	{
		Order found = null;
		await WatchOpenedAsync(() => (found = FindInOpened(key)) != null, ct).ConfigureAwait(continueOnCapturedContext: false);
		if (found != null)
		{
			return found;
		}
		await ReconnectAsync(ct).ConfigureAwait(continueOnCapturedContext: false);
		found = FindInOpened(key);
		if (found != null)
		{
			return found;
		}
		return await FindInHistoryAsync(key, ct).ConfigureAwait(continueOnCapturedContext: false);
	}

	private Order FindInOpened(SendKey key)
	{
		return Api.Orders.Opened.Values.ToArray().FirstOrDefault(key.Matches);
	}

	private async Task<Order> FindInHistoryAsync(SendKey key, CancellationToken ct)
	{
		try
		{
			using CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(new CancellationToken[1] { ct });
			cts.CancelAfter(Math.Max(1000, Api.DownloadOrderHistoryTimeout));
			MT5API api = Api;
			DateTime notBefore = key.NotBefore;
			return (await api.DownloadOrderHistoryAsync(notBefore.AddMinutes(-5.0), Api.ServerTime.AddMinutes(5.0), OrderSort.OpenTime, ascending: true, null, cts.Token).ConfigureAwait(continueOnCapturedContext: false))?.Orders?.FirstOrDefault(key.Matches);
		}
		catch (OperationCanceledException) when (ct.IsCancellationRequested)
		{
			throw;
		}
		catch (Exception)
		{
			return null;
		}
	}

	private static long MakeExpertId()
	{
		long val = ConvertTo.LongMs(DateTime.UtcNow);
		long num;
		long num2;
		do
		{
			num = Volatile.Read(ref _lastExpertId);
			num2 = Math.Max(val, num + 1);
		}
		while (Interlocked.CompareExchange(ref _lastExpertId, num2, num) != num);
		return num2;
	}

	public async Task<Order> OrderCloseAsync(long ticket, string symbol, double price, double lots, OrderType type, ulong deviation = 0uL, FillPolicy fillPolicy = FillPolicy.Any, long closeByTicket = 0L, PlacedType placedType = PlacedType.Manually, CancellationToken ct = default(CancellationToken), string comment = null)
	{
		DateTime startUtc = DateTime.UtcNow;
		DateTime notBefore = Api.ServerTime.AddMinutes(-2.0);
		Api.Orders.Opened.TryGetValue(ticket, out var before);
		double? lotsBefore = before?.Lots;
		int attempt = 1;
		Exception last;
		while (true)
		{
			ct.ThrowIfCancellationRequested();
			try
			{
				return await Api.OrderCloseAsyncTask(ticket, symbol, price, lots, type, deviation, fillPolicy, 0L, comment, closeByTicket, placedType).ConfigureAwait(continueOnCapturedContext: false);
			}
			catch (TradeTimeoutException ex3)
			{
				TradeTimeoutException ex2 = ex3;
				last = ex2;
			}
			catch (ConnectException ex4)
			{
				ConnectException ex = ex4;
				last = ex;
			}
			Order done = await FindClosedAsync(ticket, lots, lotsBefore, before, notBefore, ct).ConfigureAwait(continueOnCapturedContext: false);
			if (done != null)
			{
				return done;
			}
			if (Expired(startUtc))
			{
				break;
			}
			await DelayBackoffAsync(attempt, ct).ConfigureAwait(continueOnCapturedContext: false);
			attempt++;
		}
		throw new TradeTimeoutException($"Cannot close order in {TradeTimeoutSafe / 1000} seconds", last);
	}

	public async Task OrderDeleteAsync(long ticket, OrderType type, string symbol, double lots, double price, CancellationToken ct = default(CancellationToken))
	{
		DateTime startUtc = DateTime.UtcNow;
		int attempt = 1;
		Exception last;
		while (true)
		{
			ct.ThrowIfCancellationRequested();
			try
			{
				await Api.OrderCloseAsyncTask(ticket, symbol, price, lots, type, 0uL, FillPolicy.Any, 0L, null, 0L).ConfigureAwait(continueOnCapturedContext: false);
				return;
			}
			catch (TradeTimeoutException ex3)
			{
				TradeTimeoutException ex = ex3;
				last = ex;
			}
			catch (ConnectException ex4)
			{
				ConnectException ex2 = ex4;
				last = ex2;
			}
			if (await IsGoneAsync(ticket, ct).ConfigureAwait(continueOnCapturedContext: false))
			{
				return;
			}
			if (Expired(startUtc))
			{
				break;
			}
			await DelayBackoffAsync(attempt, ct).ConfigureAwait(continueOnCapturedContext: false);
			attempt++;
		}
		throw new TradeTimeoutException($"Cannot delete order in {TradeTimeoutSafe / 1000} seconds", last);
	}

	private CloseState CloseStateOf(long ticket, double lots, double? lotsBefore, out Order current)
	{
		if (!Api.Orders.Opened.TryGetValue(ticket, out current))
		{
			return CloseState.Gone;
		}
		if (lotsBefore.HasValue && lots < lotsBefore.Value - 1E-08 && current.Lots <= lotsBefore.Value - lots + 1E-08)
		{
			return CloseState.Reduced;
		}
		return CloseState.StillOpen;
	}

	private async Task<Order> FindClosedAsync(long ticket, double lots, double? lotsBefore, Order before, DateTime notBefore, CancellationToken ct)
	{
		Order current = null;
		CloseState state = CloseState.StillOpen;
		await WatchOpenedAsync(() => (state = CloseStateOf(ticket, lots, lotsBefore, out current)) != CloseState.StillOpen, ct).ConfigureAwait(continueOnCapturedContext: false);
		if (state == CloseState.StillOpen)
		{
			await ReconnectAsync(ct).ConfigureAwait(continueOnCapturedContext: false);
			state = CloseStateOf(ticket, lots, lotsBefore, out current);
		}
		return state switch
		{
			CloseState.Reduced => current, 
			CloseState.Gone => (await FindClosedInHistoryAsync(ticket, notBefore, ct).ConfigureAwait(continueOnCapturedContext: false)) ?? before, 
			_ => null, 
		};
	}

	private async Task<bool> IsGoneAsync(long ticket, CancellationToken ct)
	{
		if (await WatchOpenedAsync(() => !Api.Orders.Opened.ContainsKey(ticket), ct).ConfigureAwait(continueOnCapturedContext: false))
		{
			return true;
		}
		await ReconnectAsync(ct).ConfigureAwait(continueOnCapturedContext: false);
		return !Api.Orders.Opened.ContainsKey(ticket);
	}

	private async Task<Order> FindClosedInHistoryAsync(long ticket, DateTime notBefore, CancellationToken ct)
	{
		try
		{
			using CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(new CancellationToken[1] { ct });
			cts.CancelAfter(Math.Max(1000, Api.DownloadOrderHistoryTimeout));
			return (await Api.DownloadOrderHistoryAsync(notBefore.AddMinutes(-5.0), Api.ServerTime.AddMinutes(5.0), OrderSort.OpenTime, ascending: true, null, cts.Token).ConfigureAwait(continueOnCapturedContext: false))?.Orders?.FirstOrDefault((Order o) => o.Ticket == ticket && o.CloseTime >= notBefore);
		}
		catch (OperationCanceledException) when (ct.IsCancellationRequested)
		{
			throw;
		}
		catch (Exception)
		{
			return null;
		}
	}

	public async Task OrderModifyAsync(long ticket, string symbol, double lots, double price, OrderType type, double sl, double tp, long expertId = 0L, double stoplimit = 0.0, Expiration expiration = null, string comment = null, CancellationToken ct = default(CancellationToken))
	{
		DateTime startUtc = DateTime.UtcNow;
		int attempt = 1;
		Exception last;
		while (true)
		{
			ct.ThrowIfCancellationRequested();
			try
			{
				await Api.OrderModifyAsyncTask(ticket, symbol, lots, price, type, sl, tp, expertId, stoplimit, expiration, comment).ConfigureAwait(continueOnCapturedContext: false);
				return;
			}
			catch (TradeTimeoutException ex3)
			{
				TradeTimeoutException ex = ex3;
				last = ex;
			}
			catch (ConnectException ex4)
			{
				ConnectException ex2 = ex4;
				last = ex2;
			}
			bool applied = await WatchOpenedAsync(() => ModifyApplied(ticket, type, price, sl, tp, stoplimit, expiration), ct).ConfigureAwait(continueOnCapturedContext: false);
			if (!applied)
			{
				await ReconnectAsync(ct).ConfigureAwait(continueOnCapturedContext: false);
				applied = ModifyApplied(ticket, type, price, sl, tp, stoplimit, expiration);
			}
			if (applied)
			{
				return;
			}
			if (!Api.Orders.Opened.ContainsKey(ticket))
			{
				throw new InvalidOperationException($"Ticket {ticket} is no longer open; the modification cannot be confirmed.", last);
			}
			if (Expired(startUtc))
			{
				break;
			}
			await DelayBackoffAsync(attempt, ct).ConfigureAwait(continueOnCapturedContext: false);
			attempt++;
		}
		throw new TradeTimeoutException($"Cannot modify order in {TradeTimeoutSafe / 1000} seconds", last);
	}

	private bool ModifyApplied(long ticket, OrderType type, double price, double sl, double tp, double stoplimit, Expiration expiration)
	{
		if (!Api.Orders.Opened.TryGetValue(ticket, out var value))
		{
			return false;
		}
		if (!Near(value.StopLoss, sl) || !Near(value.TakeProfit, tp))
		{
			return false;
		}
		if (type == OrderType.Buy || type == OrderType.Sell)
		{
			return true;
		}
		if (!Near(value.OpenPrice, price))
		{
			return false;
		}
		if (stoplimit != 0.0 && !Near(value.StopLimitPrice, stoplimit))
		{
			return false;
		}
		if (expiration != null && value.ExpirationTime != expiration.DateTime)
		{
			return false;
		}
		return true;
	}

	private static bool Near(double a, double b)
	{
		return Math.Abs(a - b) < 1E-08;
	}

	private bool Expired(DateTime startUtc)
	{
		return (DateTime.UtcNow - startUtc).TotalMilliseconds >= (double)TradeTimeoutSafe;
	}

	private async Task<bool> WatchOpenedAsync(Func<bool> resolved, CancellationToken ct)
	{
		DateTime deadline = DateTime.UtcNow.AddMilliseconds(LateReplyGraceMs);
		while (true)
		{
			if (resolved())
			{
				return true;
			}
			if (DateTime.UtcNow >= deadline || !Api.Connected)
			{
				break;
			}
			await Task.Delay(250, ct).ConfigureAwait(continueOnCapturedContext: false);
		}
		return false;
	}

	private async Task ReconnectAsync(CancellationToken ct)
	{
		ct.ThrowIfCancellationRequested();
		try
		{
			Api.Disconnect();
		}
		catch
		{
		}
		await Api.ConnectAsync().ConfigureAwait(continueOnCapturedContext: false);
	}

	private static async Task DelayBackoffAsync(int attempt, CancellationToken ct)
	{
		int ms = Math.Min(500, 30 + attempt * 30);
		await Task.Delay(ms, ct).ConfigureAwait(continueOnCapturedContext: false);
	}
}
