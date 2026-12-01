using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace mtapi.mt5;

internal sealed class TimesAndSalesManager
{
	private sealed class TimesAndSalesSubscription
	{
		private readonly ConcurrentQueue<TimesAndSalesRecord> _records = new ConcurrentQueue<TimesAndSalesRecord>();

		private int _count;

		internal int CacheCapacity { get; set; }

		internal TimesAndSalesRecord LastRecord { get; private set; }

		internal TimesAndSalesSubscription(int cacheCapacity)
		{
			CacheCapacity = cacheCapacity;
		}

		internal void Add(TimesAndSalesRecord record)
		{
			_records.Enqueue(record);
			Interlocked.Increment(ref _count);
			LastRecord = record;
			TimesAndSalesRecord result;
			while (_count > CacheCapacity && _records.TryDequeue(out result))
			{
				Interlocked.Decrement(ref _count);
			}
		}

		internal TimesAndSalesRecord[] GetSnapshot(int maxRecords)
		{
			TimesAndSalesRecord[] array = _records.ToArray();
			if (maxRecords > 0 && array.Length > maxRecords)
			{
				return array.Skip(array.Length - maxRecords).ToArray();
			}
			return array;
		}
	}

	private sealed class TimesAndSalesHistoryRequest : IDisposable
	{
		private readonly ConcurrentQueue<TimesAndSalesRecord> _records = new ConcurrentQueue<TimesAndSalesRecord>();

		private int _count;

		internal string Symbol { get; }

		internal int MaxRecords { get; }

		internal int Count => _count;

		internal TimesAndSalesRecord LastRecord { get; private set; }

		internal TaskCompletionSource<TimesAndSalesRecord[]> Completion { get; }

		internal CancellationTokenRegistration CancellationRegistration { get; set; }

		internal TimesAndSalesHistoryRequest(string symbol, int maxRecords)
		{
			Symbol = symbol;
			MaxRecords = maxRecords;
			Completion = new TaskCompletionSource<TimesAndSalesRecord[]>(TaskCreationOptions.RunContinuationsAsynchronously);
		}

		internal void Add(TimesAndSalesRecord record)
		{
			_records.Enqueue(record);
			Interlocked.Increment(ref _count);
			LastRecord = record;
		}

		internal TimesAndSalesRecord[] GetSnapshot()
		{
			TimesAndSalesRecord[] array = _records.ToArray();
			if (MaxRecords > 0 && array.Length > MaxRecords)
			{
				return array.Skip(array.Length - MaxRecords).ToArray();
			}
			return array;
		}

		public void Dispose()
		{
			CancellationRegistration.Dispose();
		}
	}

	private const double VolumeScale = 100000000.0;

	private const ulong LiveBidMask = 1uL;

	private const ulong LiveAskMask = 2uL;

	private const ulong LiveLastMask = 4uL;

	private const ulong LiveVolumeMask = 8uL;

	private readonly MT5API _api;

	private readonly ConcurrentDictionary<string, TimesAndSalesSubscription> _subscriptions = new ConcurrentDictionary<string, TimesAndSalesSubscription>(StringComparer.InvariantCultureIgnoreCase);

	private readonly ConcurrentDictionary<string, TimesAndSalesHistoryRequest> _historyRequests = new ConcurrentDictionary<string, TimesAndSalesHistoryRequest>(StringComparer.InvariantCultureIgnoreCase);

	internal TimesAndSalesManager(MT5API api)
	{
		_api = api;
	}

	internal bool IsSubscribed(string symbol)
	{
		return _subscriptions.ContainsKey(symbol);
	}

	internal async Task SubscribeAsync(string symbol, int cacheCapacity)
	{
		if (cacheCapacity <= 0)
		{
			throw new ArgumentOutOfRangeException("cacheCapacity");
		}
		if (!_api.Connected)
		{
			_api.Connect();
		}
		if (!_api.Symbols.Exist(symbol))
		{
			throw new InvalidSymbolException(symbol + " not exist");
		}
		_subscriptions.AddOrUpdate(symbol, (string _) => new TimesAndSalesSubscription(cacheCapacity), delegate(string _, TimesAndSalesSubscription existing)
		{
			existing.CacheCapacity = cacheCapacity;
			return existing;
		});
		await _api.SubscribeAsync(symbol).ConfigureAwait(continueOnCapturedContext: false);
	}

	internal void Unsubscribe(string symbol)
	{
		_subscriptions.TryRemove(symbol, out var _);
	}

	internal void Unsubscribe(string[] symbols)
	{
		if (symbols == null)
		{
			throw new ArgumentNullException("symbols");
		}
		foreach (string text in symbols)
		{
			if (!string.IsNullOrWhiteSpace(text))
			{
				_subscriptions.TryRemove(text, out var _);
			}
		}
	}

	internal void UnsubscribeAll()
	{
		_subscriptions.Clear();
	}

	internal TimesAndSalesRecord[] GetSnapshot(string symbol, int maxRecords)
	{
		if (!_subscriptions.TryGetValue(symbol, out var value))
		{
			return Array.Empty<TimesAndSalesRecord>();
		}
		return value.GetSnapshot(maxRecords);
	}

	internal void RequestHistory(string symbol, int year, int month, int day, int maxRecords)
	{
		StartHistoryRequest(symbol, year, month, day, maxRecords, CancellationToken.None);
	}

	internal Task<TimesAndSalesRecord[]> GetHistoryAsync(string symbol, int year, int month, int day, int maxRecords, CancellationToken cancellation)
	{
		TimesAndSalesHistoryRequest timesAndSalesHistoryRequest = StartHistoryRequest(symbol, year, month, day, maxRecords, cancellation);
		return timesAndSalesHistoryRequest.Completion.Task;
	}

	internal void StopHistory(string symbol)
	{
		if (_historyRequests.TryRemove(symbol, out var value))
		{
			value.Dispose();
			_api.TickHistoryStop(symbol);
			value.Completion.TrySetCanceled();
			_api.OnTimesAndSalesHistoryCall(new TimesAndSalesHistoryEventArgs
			{
				Symbol = symbol,
				Records = Array.Empty<TimesAndSalesRecord>(),
				Completed = true
			});
		}
	}

	private TimesAndSalesHistoryRequest StartHistoryRequest(string symbol, int year, int month, int day, int maxRecords, CancellationToken cancellation)
	{
		if (!_api.Connected)
		{
			_api.Connect();
		}
		if (!_api.Symbols.Exist(symbol))
		{
			throw new InvalidSymbolException(symbol + " not exist");
		}
		TimesAndSalesHistoryRequest timesAndSalesHistoryRequest = new TimesAndSalesHistoryRequest(symbol, maxRecords);
		if (!_historyRequests.TryAdd(symbol, timesAndSalesHistoryRequest))
		{
			throw new Exception("Previous Times and Sales history request for " + symbol + " is still running");
		}
		if (cancellation.CanBeCanceled)
		{
			timesAndSalesHistoryRequest.CancellationRegistration = cancellation.Register(delegate
			{
				StopHistory(symbol);
			});
		}
		try
		{
			_api.TickHistoryRequest(symbol, year, month, day);
			return timesAndSalesHistoryRequest;
		}
		catch
		{
			_historyRequests.TryRemove(symbol, out var _);
			timesAndSalesHistoryRequest.Dispose();
			throw;
		}
	}

	internal void HandleLiveQuote(Quote quote)
	{
		try
		{
			if (quote != null && _subscriptions.TryGetValue(quote.Symbol, out var value) && IsLiveTradeTick(quote))
			{
				TimesAndSalesRecord record = CreateLiveRecord(quote, value.LastRecord);
				value.Add(record);
				_api.OnTimesAndSalesCall(record);
			}
		}
		catch (Exception ex)
		{
			_api.Log.exception(ex, _api);
		}
	}

	internal void HandleHistory(TickHistoryEventArgs args)
	{
		try
		{
			if (!_historyRequests.TryGetValue(args.Symbol, out var value))
			{
				return;
			}
			if (args.Bars == null || args.Bars.Length == 0)
			{
				CompleteHistoryRequest(args.Symbol, value);
				return;
			}
			List<TimesAndSalesRecord> list = new List<TimesAndSalesRecord>();
			TickBar[] bars = args.Bars;
			foreach (TickBar bar in bars)
			{
				if (IsHistoryTradeTick(bar))
				{
					TimesAndSalesRecord timesAndSalesRecord = CreateHistoryRecord(args.Symbol, bar, value.LastRecord);
					value.Add(timesAndSalesRecord);
					list.Add(timesAndSalesRecord);
					if (value.MaxRecords > 0 && value.Count >= value.MaxRecords)
					{
						_api.TickHistoryStop(args.Symbol);
						break;
					}
				}
			}
			if (list.Count > 0)
			{
				_api.OnTimesAndSalesHistoryCall(new TimesAndSalesHistoryEventArgs
				{
					Symbol = args.Symbol,
					Records = list.ToArray(),
					Completed = false
				});
			}
			if (value.MaxRecords > 0 && value.Count >= value.MaxRecords)
			{
				CompleteHistoryRequest(args.Symbol, value);
			}
		}
		catch (Exception ex)
		{
			_api.Log.exception(ex, _api);
		}
	}

	private void CompleteHistoryRequest(string symbol, TimesAndSalesHistoryRequest request)
	{
		if (_historyRequests.TryRemove(symbol, out var _))
		{
			request.Dispose();
			request.Completion.TrySetResult(request.GetSnapshot());
			_api.OnTimesAndSalesHistoryCall(new TimesAndSalesHistoryEventArgs
			{
				Symbol = symbol,
				Records = Array.Empty<TimesAndSalesRecord>(),
				Completed = true
			});
		}
	}

	private static bool IsLiveTradeTick(Quote quote)
	{
		return quote.Last > 0.0 && (quote.UpdateMask & 0xC) != 0;
	}

	private static bool IsHistoryTradeTick(TickBar bar)
	{
		if (bar == null)
		{
			return false;
		}
		TimesAndSalesFlags updateMask = (TimesAndSalesFlags)bar.UpdateMask;
		return bar.Last > 0.0 && (updateMask & (TimesAndSalesFlags.Last | TimesAndSalesFlags.Volume | TimesAndSalesFlags.Buy | TimesAndSalesFlags.Sell)) != 0;
	}

	private static TimesAndSalesRecord CreateLiveRecord(Quote quote, TimesAndSalesRecord previous)
	{
		bool estimated;
		TimesAndSalesDirection direction = InferDirection(quote.Last, quote.Bid, quote.Ask, previous, TimesAndSalesDirection.Unknown, out estimated);
		return new TimesAndSalesRecord
		{
			Symbol = quote.Symbol,
			Time = quote.Time,
			Price = quote.Last,
			Volume = NormalizeVolume(quote.Volume),
			VolumeRaw = quote.Volume,
			Bid = quote.Bid,
			Ask = quote.Ask,
			Flags = NormalizeLiveFlags(quote.UpdateMask, direction),
			UpdateMask = quote.UpdateMask,
			Direction = direction,
			DirectionIsEstimated = estimated,
			BankId = quote.BankId,
			IsHistory = false
		};
	}

	private static TimesAndSalesRecord CreateHistoryRecord(string symbol, TickBar bar, TimesAndSalesRecord previous)
	{
		TimesAndSalesFlags updateMask = (TimesAndSalesFlags)bar.UpdateMask;
		TimesAndSalesDirection explicitDirection = GetExplicitDirection(updateMask);
		bool estimated;
		TimesAndSalesDirection direction = InferDirection(bar.Last, bar.Bid, bar.Ask, previous, explicitDirection, out estimated);
		return new TimesAndSalesRecord
		{
			Symbol = symbol,
			Time = bar.Time,
			Price = bar.Last,
			Volume = NormalizeVolume(bar.Volume),
			VolumeRaw = bar.Volume,
			Bid = bar.Bid,
			Ask = bar.Ask,
			Flags = NormalizeHistoryFlags(updateMask, direction),
			UpdateMask = bar.UpdateMask,
			Direction = direction,
			DirectionIsEstimated = estimated,
			BankId = -1,
			IsHistory = true
		};
	}

	private static TimesAndSalesDirection GetExplicitDirection(TimesAndSalesFlags flags)
	{
		if ((flags & TimesAndSalesFlags.Buy) != 0)
		{
			return TimesAndSalesDirection.Buy;
		}
		if ((flags & TimesAndSalesFlags.Sell) != 0)
		{
			return TimesAndSalesDirection.Sell;
		}
		return TimesAndSalesDirection.Unknown;
	}

	private static TimesAndSalesDirection InferDirection(double price, double bid, double ask, TimesAndSalesRecord previous, TimesAndSalesDirection explicitDirection, out bool estimated)
	{
		if (explicitDirection != 0)
		{
			estimated = false;
			return explicitDirection;
		}
		estimated = true;
		if (ask > 0.0 && price >= ask)
		{
			return TimesAndSalesDirection.Buy;
		}
		if (bid > 0.0 && price <= bid)
		{
			return TimesAndSalesDirection.Sell;
		}
		if (previous != null)
		{
			if (price > previous.Price)
			{
				return TimesAndSalesDirection.Buy;
			}
			if (price < previous.Price)
			{
				return TimesAndSalesDirection.Sell;
			}
		}
		return TimesAndSalesDirection.Unknown;
	}

	private static TimesAndSalesFlags NormalizeLiveFlags(ulong updateMask, TimesAndSalesDirection direction)
	{
		TimesAndSalesFlags timesAndSalesFlags = TimesAndSalesFlags.None;
		if ((updateMask & 1) != 0)
		{
			timesAndSalesFlags |= TimesAndSalesFlags.Bid;
		}
		if ((updateMask & 2) != 0)
		{
			timesAndSalesFlags |= TimesAndSalesFlags.Ask;
		}
		if ((updateMask & 4) != 0)
		{
			timesAndSalesFlags |= TimesAndSalesFlags.Last;
		}
		if ((updateMask & 8) != 0)
		{
			timesAndSalesFlags |= TimesAndSalesFlags.Volume;
		}
		switch (direction)
		{
		case TimesAndSalesDirection.Buy:
			timesAndSalesFlags |= TimesAndSalesFlags.Buy;
			break;
		case TimesAndSalesDirection.Sell:
			timesAndSalesFlags |= TimesAndSalesFlags.Sell;
			break;
		}
		return timesAndSalesFlags;
	}

	private static TimesAndSalesFlags NormalizeHistoryFlags(TimesAndSalesFlags flags, TimesAndSalesDirection direction)
	{
		switch (direction)
		{
		case TimesAndSalesDirection.Buy:
			flags |= TimesAndSalesFlags.Buy;
			break;
		case TimesAndSalesDirection.Sell:
			flags |= TimesAndSalesFlags.Sell;
			break;
		}
		return flags;
	}

	private static double NormalizeVolume(ulong rawVolume)
	{
		if (rawVolume == 0)
		{
			return 0.0;
		}
		return (double)rawVolume / 100000000.0;
	}
}
