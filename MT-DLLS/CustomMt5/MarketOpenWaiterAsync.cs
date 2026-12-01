using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;

namespace mtapi.mt5;

internal class MarketOpenWaiterAsync : IDisposable
{
	private readonly MT5API Client;

	private readonly int Id;

	private readonly CancellationTokenSource Cts;

	private readonly ConcurrentBag<OrderProgress> Progresses = new ConcurrentBag<OrderProgress>();

	private readonly ConcurrentBag<OrderUpdate> Updates = new ConcurrentBag<OrderUpdate>();

	private readonly TaskCompletionSource<Order> Tcs = new TaskCompletionSource<Order>(TaskCreationOptions.RunContinuationsAsynchronously);

	private long Ticket = 0L;

	private bool _disposed;

	public MarketOpenWaiterAsync(MT5API client, int id, int timeoutMs)
	{
		Client = client;
		Id = id;
		Cts = new CancellationTokenSource(timeoutMs);
		Client.ProgressWaiters.TryAdd(OnProgress, 0);
		Client.UpdateWaiters.TryAdd(OnUpdate, 0);
		Cts.Token.Register(delegate
		{
			if (!Tcs.Task.IsCompleted)
			{
				Tcs.TrySetException(new TradeTimeoutException("Trade timeout"));
			}
		});
	}

	private void OnUpdate(MT5API sender, OrderUpdate update)
	{
		if (update.Deal == null)
		{
			return;
		}
		if (Ticket == 0)
		{
			Updates.Add(update);
		}
		else if (update.Deal.OrderTicket == Ticket || update.Deal.PositionTicket == Ticket)
		{
			Order order = new Order(new DealInternal[1] { update.Deal }, Id, Client);
			order.RequestId = Id;
			if (Client.AccountMethod == AccMethod.Hedging)
			{
				Client.Orders.Opened.TryAdd(order.Ticket, order);
			}
			Tcs.TrySetResult(order);
		}
	}

	private void OnProgress(MT5API sender, OrderProgress progress)
	{
		if (progress.TradeRequest.RequestId != Id)
		{
			return;
		}
		Progresses.Add(progress);
		Msg status = progress.TradeResult.Status;
		if (status != Msg.REQUEST_ACCEPTED && status != Msg.REQUEST_ON_WAY && status != Msg.REQUEST_EXECUTED && status != Msg.REQUEST_EXECUTED_PARTIALLY && status != 0 && status != Msg.ORDER_PLACED)
		{
			string comment = progress.TradeResult.Comment;
			Tcs.TrySetException(string.IsNullOrEmpty(comment) ? new ServerException(status) : new ServerException(status, comment));
		}
		else
		{
			if (progress.TradeResult.TicketNumber == 0L || Ticket != 0)
			{
				return;
			}
			Ticket = progress.TradeResult.TicketNumber;
			foreach (OrderUpdate update in Updates)
			{
				if (update.Deal.OrderTicket == Ticket || update.Deal.PositionTicket == Ticket)
				{
					Order order = new Order(new DealInternal[1] { update.Deal }, Id, Client);
					order.RequestId = Id;
					if (Client.AccountMethod == AccMethod.Hedging)
					{
						Client.Orders.Opened.TryAdd(order.Ticket, order);
					}
					Tcs.TrySetResult(order);
					break;
				}
			}
		}
	}

	public async Task<Order> WaitAsync()
	{
		try
		{
			return await Tcs.Task.ConfigureAwait(continueOnCapturedContext: false);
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
			Client.ProgressWaiters.TryRemove(OnProgress, out var value);
			Client.UpdateWaiters.TryRemove(OnUpdate, out value);
			Cts?.Dispose();
		}
	}
}
