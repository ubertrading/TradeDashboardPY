using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;

namespace mtapi.mt5;

public sealed class PendingOpenWaiterAsync : IDisposable
{
	private readonly MT5API _client;

	private readonly int _requestId;

	private readonly CancellationTokenSource _cts;

	private readonly TaskCompletionSource<Order> _tcs;

	private readonly ConcurrentBag<Order> _orders = new ConcurrentBag<Order>();

	private volatile OrderProgress _progress;

	private volatile Order _matchedOrder;

	private long _ticket = 0L;

	private bool _disposed;

	public PendingOpenWaiterAsync(MT5API client, int requestId, int timeoutMs = 30000)
	{
		_client = client ?? throw new ArgumentNullException("client");
		_requestId = requestId;
		_cts = new CancellationTokenSource(timeoutMs);
		_tcs = new TaskCompletionSource<Order>(TaskCreationOptions.RunContinuationsAsynchronously);
		_client.ProgressWaiters.TryAdd(OnOrderProgress, 0);
		_client.UpdateWaiters.TryAdd(OnOrderUpdate, 0);
		_client.OnConnectProgress += OnConnect;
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
			_progress = progress;
			Msg status = progress.TradeResult.Status;
			if (status != Msg.REQUEST_ACCEPTED && status != Msg.REQUEST_ON_WAY && status != Msg.REQUEST_EXECUTED && status != 0 && status != Msg.ORDER_PLACED)
			{
				_tcs.TrySetException(new ServerException(status));
			}
			else if (progress.TradeResult.TicketNumber != 0L && progress.TradeResult.Status == Msg.REQUEST_EXECUTED)
			{
				_ticket = progress.TradeResult.TicketNumber;
				TryMatchOrder();
			}
		}
	}

	private void OnOrderUpdate(MT5API sender, OrderUpdate update)
	{
		if (update.OrderInternal != null)
		{
			Order order;
			try
			{
				order = new Order(update.OrderInternal, _client);
			}
			catch (Exception exception)
			{
				_tcs.TrySetException(exception);
				return;
			}
			if (_ticket == 0)
			{
				_orders.Add(order);
			}
			else if (update.OrderInternal.TicketNumber == _ticket)
			{
				_matchedOrder = order;
				TryMatchOrder();
			}
		}
	}

	private void OnConnect(MT5API sender, ConnectEventArgs args)
	{
		if (args.Progress == ConnectProgress.Disconnect || args.Progress == ConnectProgress.Exception)
		{
			Exception exception = args.Exception;
			string arg = ((exception != null) ? (" " + exception.Message) : "");
			_tcs.TrySetException(new ConnectException($"Connection lost during trade request {_requestId}. Execution outcome is unknown; verify orders before retrying.{arg}"));
		}
	}

	private void TryMatchOrder()
	{
		if (_ticket == 0)
		{
			return;
		}
		if (_matchedOrder == null)
		{
			foreach (Order order in _orders)
			{
				if (order.Ticket == _ticket)
				{
					_matchedOrder = order;
					break;
				}
			}
		}
		if (_matchedOrder != null)
		{
			_matchedOrder.RequestId = _requestId;
			_tcs.TrySetResult(_matchedOrder);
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
			_client.OnConnectProgress -= OnConnect;
			_cts?.Dispose();
		}
	}
}
