using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;

namespace mtapi.mt5;

public sealed class MarketCloseWaiterAsync : IDisposable
{
	private readonly MT5API _client;

	private readonly int _requestId;

	private readonly long _ticket;

	private readonly ConcurrentBag<OrderProgress> _progress = new ConcurrentBag<OrderProgress>();

	private readonly CancellationTokenSource _cts;

	private readonly TaskCompletionSource<Order> _tcs;

	private volatile Order _resultOrder;

	private bool _disposed;

	public MarketCloseWaiterAsync(MT5API client, int requestId, int timeoutMs, long ticket, bool notPartialClose)
	{
		_client = client ?? throw new ArgumentNullException("client");
		_requestId = requestId;
		_ticket = ticket;
		_cts = new CancellationTokenSource(timeoutMs);
		_tcs = new TaskCompletionSource<Order>(TaskCreationOptions.RunContinuationsAsynchronously);
		_client.ProgressWaiters.TryAdd(OnOrderProgress, 0);
		_client.UpdateWaiters.TryAdd(OnOrderUpdate, 0);
		_cts.Token.Register(delegate
		{
			if (!_tcs.Task.IsCompleted)
			{
				_tcs.TrySetException(new TradeTimeoutException("Trade timeout"));
			}
		});
	}

	private void OnOrderProgress(MT5API sender, OrderProgress progress)
	{
		if (progress.TradeRequest.RequestId == _requestId)
		{
			_progress.Add(progress);
			Msg status = progress.TradeResult.Status;
			if (status != Msg.REQUEST_ACCEPTED && status != Msg.REQUEST_ON_WAY && status != Msg.REQUEST_EXECUTED && status != Msg.REQUEST_EXECUTED_PARTIALLY && status != 0 && status != Msg.ORDER_PLACED)
			{
				string comment = progress.TradeResult.Comment;
				_tcs.TrySetException(string.IsNullOrEmpty(comment) ? new ServerException(status) : new ServerException(status, comment));
			}
		}
	}

	private void OnOrderUpdate(MT5API sender, OrderUpdate update)
	{
		if (update.Deal != null && update.Deal.PositionTicket == _ticket)
		{
			_resultOrder = new Order(new DealInternal[2] { update.Deal, update.OppositeDeal }, _requestId, _client);
			_tcs.TrySetResult(_resultOrder);
		}
	}

	public async Task<Order> WaitAsync()
	{
		try
		{
			return await _tcs.Task.ConfigureAwait(continueOnCapturedContext: false);
		}
		finally
		{
			Dispose();
		}
	}

	public void Dispose()
	{
		if (!_disposed)
		{
			_disposed = true;
			_client.ProgressWaiters.TryRemove(OnOrderProgress, out var value);
			_client.UpdateWaiters.TryRemove(OnOrderUpdate, out value);
			_cts?.Dispose();
		}
	}
}
