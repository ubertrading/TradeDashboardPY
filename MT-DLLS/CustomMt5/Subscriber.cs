using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace mtapi.mt5;

internal class Subscriber
{
	private readonly MT5API QuoteClient;

	internal readonly ConcurrentDictionary<string, Quote> Quotes = new ConcurrentDictionary<string, Quote>();

	private readonly Logger Log;

	internal readonly ConcurrentDictionary<string, Quote> LastQuotes = new ConcurrentDictionary<string, Quote>();

	internal readonly ConcurrentDictionary<string, MarketWatch> MarketWatches = new ConcurrentDictionary<string, MarketWatch>();

	private static readonly ConcurrentDictionary<string, ConcurrentDictionary<string, Quote>> LastQuotesByServerName = new ConcurrentDictionary<string, ConcurrentDictionary<string, Quote>>();

	private static readonly ConcurrentDictionary<string, Quote> LastQuoteAnyServer = new ConcurrentDictionary<string, Quote>(StringComparer.InvariantCultureIgnoreCase);

	private SemaphoreSlim RequestLock = new SemaphoreSlim(1, 1);

	private readonly ConcurrentDictionary<string, DateTime> SubscribeRequestTimes = new ConcurrentDictionary<string, DateTime>();

	internal int ResubscribeStaleSeconds = 15;

	internal static Quote GetQuoteFromAnyServer(string symbol)
	{
		if (LastQuoteAnyServer.TryGetValue(symbol, out var value))
		{
			return value;
		}
		if (symbol.Length > 6)
		{
			symbol = symbol.Substring(0, 6);
		}
		symbol = symbol.ToLower();
		foreach (Quote value2 in LastQuoteAnyServer.Values)
		{
			string text = value2.Symbol;
			if (text.Length > 6)
			{
				text = text.Substring(0, 6);
			}
			text = text.ToLower();
			if (symbol == text)
			{
				return value;
			}
		}
		return null;
	}

	internal async Task<bool> ResubscribeIfStale(string symbol)
	{
		if (!Quotes.ContainsKey(symbol))
		{
			return false;
		}
		if (LastQuotes.TryGetValue(symbol, out var quote) && quote != null)
		{
			return false;
		}
		DateTime now = DateTime.UtcNow;
		if (SubscribeRequestTimes.TryGetValue(symbol, out var last) && now.Subtract(last).TotalSeconds < (double)ResubscribeStaleSeconds)
		{
			return false;
		}
		SubscribeRequestTimes[symbol] = now;
		Log.warn("Subscriber: no quotes received for subscribed symbol " + symbol + ", re-sending subscription request");
		await Request(Quotes);
		return true;
	}

	public Subscriber(MT5API quoteClient, Logger log)
	{
		Log = log;
		QuoteClient = quoteClient;
	}

	public async Task<MarketWatch> GetMarketWatch(string symbol)
	{
		if (MarketWatches.TryGetValue(symbol, out var marketWatch))
		{
			Quote quote = await GetQuoteInternal(symbol);
			if (quote != null)
			{
				if (quote.Bid != 0.0)
				{
					marketWatch.Bid = quote.Bid;
				}
				if (quote.Ask != 0.0)
				{
					marketWatch.Ask = quote.Ask;
				}
			}
			return marketWatch;
		}
		return null;
	}

	public async Task<Quote> GetQuote(string symbol, int msNotOlder)
	{
		if (!QuoteClient.Symbols.Exist(symbol))
		{
			throw new InvalidSymbolException("Symbol " + symbol + " not exist");
		}
		if (Quotes.TryAdd(symbol, null))
		{
			SubscribeRequestTimes[symbol] = DateTime.UtcNow;
			await Request(Quotes);
		}
		if (LastQuotes.TryGetValue(symbol, out var quote) && quote != null)
		{
			if (msNotOlder == 0)
			{
				return RoundBidAsk(quote);
			}
			if (DateTime.UtcNow.Subtract(quote.CreationTime).TotalMilliseconds <= (double)msNotOlder)
			{
				return RoundBidAsk(quote);
			}
		}
		string serverName = QuoteClient.ClusterSummary?.ServerName;
		if (serverName != null && LastQuotesByServerName.TryGetValue(serverName, out var quotes) && quotes.TryGetValue(symbol, out quote) && quote != null)
		{
			if (msNotOlder == 0)
			{
				return RoundBidAsk(quote);
			}
			if (DateTime.UtcNow.Subtract(quote.CreationTime).TotalMilliseconds <= (double)msNotOlder)
			{
				return RoundBidAsk(quote);
			}
		}
		return null;
	}

	internal async Task<Quote> GetQuoteInternal(string symbol)
	{
		if (Quotes.TryAdd(symbol, null))
		{
			SubscribeRequestTimes[symbol] = DateTime.UtcNow;
			await Request(Quotes);
		}
		if (LastQuotes.TryGetValue(symbol, out var quote))
		{
			return RoundBidAsk(quote);
		}
		return null;
	}

	public bool Subscribed(string symbol)
	{
		return Quotes.ContainsKey(symbol);
	}

	public string[] Subscriptions()
	{
		return Quotes.Keys.ToArray();
	}

	public async Task<bool> Subscribe(string symbol)
	{
		if (Quotes.TryAdd(symbol, null))
		{
			SubscribeRequestTimes[symbol] = DateTime.UtcNow;
			await Request(Quotes);
			return true;
		}
		return false;
	}

	public async Task Subscribe(string[] symbols)
	{
		foreach (string item in symbols)
		{
			if (await Subscribe(item))
			{
				await Task.Delay(10);
			}
		}
	}

	internal async Task ResubscribeAll()
	{
		try
		{
			foreach (string symbol in Quotes.Keys)
			{
				if (!QuoteClient.Symbols.Exist(symbol))
				{
					Quotes.TryRemove(symbol, out var value);
					LastQuotes.TryRemove(symbol, out value);
					SubscribeRequestTimes.TryRemove(symbol, out var _);
				}
				else
				{
					SubscribeRequestTimes[symbol] = DateTime.UtcNow;
				}
			}
			if (!Quotes.IsEmpty)
			{
				await Request(Quotes);
			}
		}
		catch (Exception ex2)
		{
			Exception ex = ex2;
			Log.warn(ex, QuoteClient);
		}
	}

	internal async Task SubscribeForce(string[] symbols)
	{
		foreach (string symbol in symbols)
		{
			if (QuoteClient.Symbols.Exist(symbol))
			{
				Quotes.TryAdd(symbol, null);
				SubscribeRequestTimes[symbol] = DateTime.UtcNow;
			}
		}
		await Request(Quotes);
	}

	public async Task Unsubscribe(string symbol)
	{
		bool found = false;
		Order[] openedOrders = QuoteClient.GetOpenedOrders();
		foreach (Order order in openedOrders)
		{
			if ((order.OrderType == OrderType.Buy || order.OrderType == OrderType.Sell) && order.Symbol == symbol)
			{
				found = true;
			}
		}
		if (!found && Quotes.TryRemove(symbol, out var _))
		{
			await Request(Quotes);
		}
	}

	public async Task Unsubscribe(string[] symbols)
	{
		bool needToRequest = false;
		foreach (string symbol in symbols)
		{
			bool found = false;
			Order[] openedOrders = QuoteClient.GetOpenedOrders();
			foreach (Order order in openedOrders)
			{
				if ((order.OrderType == OrderType.Buy || order.OrderType == OrderType.Sell) && order.Symbol == symbol)
				{
					found = true;
				}
			}
			if (!found)
			{
				if (Quotes.TryRemove(symbol, out var tmp))
				{
					needToRequest = true;
				}
				tmp = null;
			}
		}
		if (needToRequest)
		{
			await Request(Quotes);
		}
	}

	private async Task Request(ConcurrentDictionary<string, Quote> quotes)
	{
		try
		{
			if (!(await RequestLock.WaitAsync(5000)))
			{
				throw new Exception("Subscriber.Request timeout");
			}
			OutBuf buf = new OutBuf();
			buf.ByteToBuffer(9);
			buf.IntToBuffer(quotes.Keys.Count);
			foreach (string item in quotes.Keys)
			{
				SymbolInfo si = QuoteClient.Symbols.GetInfo(item);
				buf.IntToBuffer(si.Id);
			}
			await QuoteClient.Connection.SendPacket(105, buf);
		}
		finally
		{
			RequestLock.Release();
		}
	}

	public async Task ParseSymbolData(InBuf buf)
	{
		byte[] bytes = buf.ToBytes();
		BitReaderQuotes br = new BitReaderQuotes(bytes, bytes.Length * 8);
		br.Initialize(2, 3);
		while (true)
		{
			SymbolSummaryInternal rec = new SymbolSummaryInternal();
			if (!br.GetInt(out rec.Id) || !br.GetULong(out rec.UpdateMask) || !br.GetLong(out rec.Time) || ((rec.UpdateMask & 1) != 0 && !br.GetLong(out rec.Bid)) || ((rec.UpdateMask & 2) != 0 && !br.GetLong(out rec.BidHigh)) || ((rec.UpdateMask & 4) != 0 && !br.GetLong(out rec.BidLow)) || ((rec.UpdateMask & 8) != 0 && !br.GetLong(out rec.Ask)) || ((rec.UpdateMask & 0x10) != 0 && !br.GetLong(out rec.AskHigh)) || ((rec.UpdateMask & 0x20) != 0 && !br.GetLong(out rec.AskLow)) || ((rec.UpdateMask & 0x40) != 0 && !br.GetLong(out rec.Last)) || ((rec.UpdateMask & 0x80) != 0 && !br.GetLong(out rec.LastHigh)) || ((rec.UpdateMask & 0x100) != 0 && !br.GetLong(out rec.LastLow)) || ((rec.UpdateMask & 0x200) != 0 && !br.GetULong(out rec.Volume)) || ((rec.UpdateMask & 0x400) != 0 && !br.GetULong(out rec.VolumeHigh)) || ((rec.UpdateMask & 0x800) != 0 && !br.GetULong(out rec.VolumeLow)) || ((rec.UpdateMask & 0x1000) != 0 && !br.GetULong(out rec.BuyVolume)) || ((rec.UpdateMask & 0x2000) != 0 && !br.GetULong(out rec.SellVolume)) || ((rec.UpdateMask & 0x4000) != 0 && !br.GetULong(out rec.BuyOrders)) || ((rec.UpdateMask & 0x8000) != 0 && !br.GetULong(out rec.SellOrders)) || ((rec.UpdateMask & 0x10000) != 0 && !br.GetLong(out rec.Deals)) || ((rec.UpdateMask & 0x20000) != 0 && !br.GetULong(out rec.DealsVolume)) || ((rec.UpdateMask & 0x40000) != 0 && !br.GetLong(out rec.Turnover)) || ((rec.UpdateMask & 0x80000) != 0 && !br.GetLong(out rec.OpenInterest)) || ((rec.UpdateMask & 0x100000) != 0 && !br.GetLong(out rec.OpenPrice)) || ((rec.UpdateMask & 0x200000) != 0 && !br.GetLong(out rec.ClosePrice)) || ((rec.UpdateMask & 0x400000) != 0 && !br.GetLong(out rec.AverageWeightPrice)) || ((rec.UpdateMask & 0x800000) != 0 && !br.GetLong(out rec.PriceChange)) || ((rec.UpdateMask & 0x1000000) != 0 && !br.GetLong(out rec.PriceVolatility)) || ((rec.UpdateMask & 0x2000000) != 0 && !br.GetLong(out rec.PriceTheoretical)) || ((rec.UpdateMask & 0x8000000) != 0 && !br.GetLong(out rec.PriceChange)))
			{
				break;
			}
			if ((rec.UpdateMask & 0x4000000) != 0)
			{
				if (!br.GetLong(out rec.TimeMs))
				{
					rec.TimeMs += rec.Time * 1000;
					break;
				}
				rec.TimeMs = rec.Time * 1000;
			}
			if (((rec.UpdateMask & 0x10000000) != 0 && !br.GetLong(out var _)) || ((rec.UpdateMask & 0x20000000) != 0 && !br.GetLong(out var _)) || ((rec.UpdateMask & 0x40000000) != 0 && !br.GetLong(out var _)) || ((rec.UpdateMask & 0x80000000u) != 0 && !br.GetLong(out var _)) || ((rec.UpdateMask & 0x100000000L) != 0 && !br.GetLong(out var _)) || ((rec.UpdateMask & 0x200000000L) != 0 && !br.GetLong(out var _)) || ((rec.UpdateMask & 0x400000000L) != 0 && !br.GetLong(out rec.PriceDelta)) || ((rec.UpdateMask & 0x800000000L) != 0 && !br.GetLong(out rec.PriceTheta)) || ((rec.UpdateMask & 0x1000000000L) != 0 && !br.GetLong(out rec.PriceGamma)) || ((rec.UpdateMask & 0x2000000000L) != 0 && !br.GetLong(out rec.PriceVega)) || ((rec.UpdateMask & 0x4000000000L) != 0 && !br.GetLong(out rec.PriceRho)) || ((rec.UpdateMask & 0x8000000000L) != 0 && !br.GetLong(out rec.PriceOmega)) || ((rec.UpdateMask & 0x10000000000L) != 0 && !br.GetLong(out rec.PriceSensitivity)))
			{
				break;
			}
			br.SkipRecords(rec.UpdateMask, 1099511627776uL);
			if ((rec.UpdateMask & 0x4000000000000000L) != 0)
			{
				if (!br.GetULong(out var mask2))
				{
					break;
				}
				br.SkipRecords(mask2, 0uL);
			}
			if ((rec.UpdateMask & 0x8000000000000000uL) != 0)
			{
				if (!br.GetULong(out var mask))
				{
					break;
				}
				br.SkipRecords(mask, 0uL);
			}
			br.AlignBitPosition(1);
			SymbolInfo info;
			try
			{
				info = QuoteClient.Symbols.GetInfo(rec.Id);
			}
			catch (Exception)
			{
				continue;
			}
			if (info == null)
			{
				continue;
			}
			rec.Symbol = info.Currency;
			MarketWatch sum = new MarketWatch
			{
				Symbol = rec.Symbol,
				Bid = ConvertTo.LongLongToDouble(info.Digits, rec.Bid),
				Ask = ConvertTo.LongLongToDouble(info.Digits, rec.Ask),
				High = ConvertTo.LongLongToDouble(info.Digits, rec.BidHigh),
				Low = ConvertTo.LongLongToDouble(info.Digits, rec.BidLow),
				OpenPrice = ConvertTo.LongLongToDouble(info.Digits, rec.OpenPrice),
				ClosePrice = ConvertTo.LongLongToDouble(info.Digits, rec.ClosePrice)
			};
			if (sum.Bid != 0.0 && sum.OpenPrice != 0.0)
			{
				sum.DailyChange = (sum.Bid - sum.OpenPrice) / sum.OpenPrice * 100.0;
			}
			if (sum.Ask != 0.0 && sum.Bid != 0.0)
			{
				sum.Spread = (int)Math.Round((sum.Ask - sum.Bid) / info.Points);
			}
			sum.Volume = rec.Volume;
			do
			{
				if (MarketWatches.TryGetValue(sum.Symbol, out var watch))
				{
					if (sum.Bid != 0.0)
					{
						watch.Bid = sum.Bid;
					}
					if (sum.Ask != 0.0)
					{
						watch.Ask = sum.Ask;
					}
					if (sum.High != 0.0)
					{
						watch.High = sum.High;
					}
					if (sum.Low != 0.0)
					{
						watch.Low = sum.Low;
					}
					if (sum.OpenPrice != 0.0)
					{
						watch.OpenPrice = sum.OpenPrice;
					}
					if (sum.ClosePrice != 0.0)
					{
						watch.ClosePrice = sum.ClosePrice;
					}
					if (sum.DailyChange != 0.0)
					{
						watch.DailyChange = sum.DailyChange;
					}
					if (sum.Spread != 0)
					{
						watch.Spread = sum.Spread;
					}
					if (sum.Volume != 0)
					{
						watch.Volume = sum.Volume;
					}
					break;
				}
			}
			while (!MarketWatches.TryAdd(sum.Symbol, sum));
			TickRec r = new TickRec
			{
				Id = rec.Id,
				Ask = rec.Ask,
				Bid = rec.Bid,
				Last = rec.Last,
				Time = rec.Time,
				TimeMs = rec.TimeMs,
				UpdateMask = rec.UpdateMask
			};
			if (!LastQuotes.TryGetValue(info.Currency, out var lastQuote))
			{
				lastQuote = new Quote
				{
					Symbol = info.Currency
				};
				if (!LastQuotes.TryAdd(info.Currency, lastQuote))
				{
					LastQuotes.TryGetValue(info.Currency, out lastQuote);
				}
			}
			RecToQuote(r, lastQuote);
			string serverName = QuoteClient.ClusterSummary?.ServerName;
			if (serverName != null)
			{
				LastQuotesByServerName.TryAdd(serverName, new ConcurrentDictionary<string, Quote>());
				if (LastQuotesByServerName.TryGetValue(serverName, out var quotes))
				{
					quotes[lastQuote.Symbol] = lastQuote;
				}
				quotes = null;
			}
			if (Quotes.TryGetValue(info.Currency, out var quote))
			{
				if (quote == null)
				{
					quote = new Quote
					{
						Symbol = info.Currency
					};
					Quotes.TryUpdate(info.Currency, quote, null);
				}
				RecToQuote(r, quote);
				Quote res = RoundBidAsk(quote);
				if (res != null && Math.Round(res.Bid, 8) != 0.0 && Math.Round(res.Ask, 8) != 0.0)
				{
					await QuoteClient.OnQuoteCall(res);
				}
				lastQuote = null;
				quote = null;
			}
		}
	}

	public async Task Parse(InBuf buf)
	{
		byte[] bytes = buf.ToBytes();
		BitReaderQuotes br = new BitReaderQuotes(bytes, bytes.Length * 8);
		br.Initialize(2, 3);
		while (true)
		{
			TickRec rec = new TickRec();
			if (!br.GetInt(out rec.Id) || !br.GetLong(out rec.Time) || !br.GetULong(out rec.UpdateMask) || ((rec.UpdateMask & 1) != 0 && !br.GetLong(out rec.Bid)) || ((rec.UpdateMask & 2) != 0 && !br.GetLong(out rec.Ask)) || ((rec.UpdateMask & 4) != 0 && !br.GetLong(out rec.Last)))
			{
				break;
			}
			ulong volume = 0uL;
			if (((rec.UpdateMask & 8) != 0 && !br.GetULong(out volume)) || ((rec.UpdateMask & 0x10) != 0 && !br.GetLong(out rec.s3C)))
			{
				break;
			}
			if ((rec.UpdateMask & 0x20) != 0)
			{
				if (!br.GetShort(out rec.BankId))
				{
					break;
				}
				rec.BankId = -1;
			}
			if ((rec.UpdateMask & 0x40) != 0)
			{
				if (!br.GetLong(out rec.TimeMs))
				{
					break;
				}
				rec.TimeMs += rec.Time * 1000;
			}
			else
			{
				rec.TimeMs = rec.Time * 1000;
			}
			if ((rec.UpdateMask & 0x80) != 0 && !br.GetLong(out rec.s44))
			{
				break;
			}
			ulong volumeEx = 0uL;
			if ((rec.UpdateMask & 0x100) != 0 && !br.GetULong(out volumeEx))
			{
				break;
			}
			if ((rec.UpdateMask & 0x108) != 0)
			{
				rec.Volume = volume * 100000000 + volumeEx;
			}
			br.SkipRecords(rec.UpdateMask, 256uL);
			br.AlignBitPosition(1);
			SymbolInfo info;
			try
			{
				info = QuoteClient.Symbols.GetInfo(rec.Id);
			}
			catch
			{
				continue;
			}
			if (info == null)
			{
				continue;
			}
			if (!LastQuotes.TryGetValue(info.Currency, out var lastQuote))
			{
				lastQuote = new Quote
				{
					Symbol = info.Currency
				};
				if (!LastQuotes.TryAdd(info.Currency, lastQuote))
				{
					LastQuotes.TryGetValue(info.Currency, out lastQuote);
				}
			}
			RecToQuote(rec, lastQuote);
			string serverName = QuoteClient.ClusterSummary?.ServerName;
			if (serverName != null)
			{
				LastQuotesByServerName.TryAdd(serverName, new ConcurrentDictionary<string, Quote>());
				if (LastQuotesByServerName.TryGetValue(serverName, out var quotes))
				{
					quotes[lastQuote.Symbol] = lastQuote;
				}
				quotes = null;
			}
			if (Quotes.TryGetValue(info.Currency, out var quote))
			{
				if (quote == null)
				{
					quote = new Quote
					{
						Symbol = info.Currency
					};
					Quotes.TryUpdate(info.Currency, quote, null);
				}
				RecToQuote(rec, quote);
				Quote res = RoundBidAsk(quote);
				if (res != null && Math.Round(res.Bid, 8) != 0.0 && Math.Round(res.Ask, 8) != 0.0)
				{
					await QuoteClient.OnQuoteCall(res);
				}
				lastQuote = null;
				quote = null;
			}
		}
	}

	private Quote RoundBidAsk(Quote quote)
	{
		if (quote == null)
		{
			return null;
		}
		SymbolInfo info = QuoteClient.Symbols.GetInfo(quote.Symbol);
		SymGroup group = QuoteClient.Symbols.GetGroup(quote.Symbol);
		int deviationRate = group.DeviationRate;
		int roundRate = group.RoundRate;
		double points = info.Points;
		int digits = info.Digits;
		if (deviationRate == 0)
		{
			return new Quote
			{
				Symbol = quote.Symbol,
				Bid = quote.Bid,
				Ask = quote.Ask,
				Time = quote.Time,
				Last = quote.Last,
				Volume = quote.Volume,
				UpdateMask = quote.UpdateMask,
				BankId = quote.BankId,
				CreationTime = quote.CreationTime
			};
		}
		if (quote.Bid == 0.0 || quote.Ask == 0.0)
		{
			return null;
		}
		double num = Math.Round((double)deviationRate + (quote.Ask - quote.Bid) / points, 0);
		int num2 = deviationRate - deviationRate / 2;
		num2 = ((deviationRate <= 0) ? (num2 + roundRate) : (num2 - roundRate));
		double num3 = Math.Round(quote.Bid - (double)num2 * points, digits);
		double ask = Math.Round(num3 + num * points, digits);
		return new Quote
		{
			Symbol = quote.Symbol,
			Bid = num3,
			Ask = ask,
			Time = quote.Time,
			Last = quote.Last,
			Volume = quote.Volume,
			UpdateMask = quote.UpdateMask,
			BankId = quote.BankId,
			CreationTime = quote.CreationTime
		};
	}

	private void RecToQuote(TickRec rec, Quote quote)
	{
		SymbolInfo info;
		try
		{
			info = QuoteClient.Symbols.GetInfo(rec.Id);
		}
		catch
		{
			return;
		}
		if (info == null)
		{
			return;
		}
		quote.Time = ConvertTo.DateTimeMs(rec.TimeMs);
		quote.CreationTime = DateTime.UtcNow;
		quote.BankId = rec.BankId;
		quote.UpdateMask = rec.UpdateMask;
		if (rec.Bid != 0)
		{
			quote.Bid = ConvertTo.LongLongToDouble(info.Digits, rec.Bid);
		}
		if (rec.Ask != 0)
		{
			quote.Ask = ConvertTo.LongLongToDouble(info.Digits, rec.Ask);
		}
		if (rec.Last != 0)
		{
			quote.Last = ConvertTo.LongLongToDouble(info.Digits, rec.Last);
		}
		if (rec.Volume != 0)
		{
			quote.Volume = rec.Volume;
		}
	}
}
