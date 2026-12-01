using System;
using System.Threading;

namespace mtapi.mt5;

internal class PendingCloseWaiter
{
	private MT5API Client;

	private readonly int Id;

	private readonly int Timeout;

	private OrderProgress Progr;

	private Order Order;

	private long Ticket;

	public PendingCloseWaiter(MT5API client, int id, int timeout, long ticket)
	{
		Client = client;
		Id = id;
		Timeout = timeout;
		Ticket = ticket;
		Client.ProgressWaiters.TryAdd(Client_OnOrderProgress, 0);
		Client.UpdateWaiters.TryAdd(Client_OnOrderUpdate, 0);
	}

	private void Client_OnOrderUpdate(MT5API sender, OrderUpdate update)
	{
		if (update.OrderInternal != null && update.OrderInternal.TicketNumber == Ticket && update.OrderInternal.State == OrderState.Cancelled)
		{
			Order = new Order(update.OrderInternal, Client);
		}
	}

	private void Client_OnOrderProgress(MT5API sender, OrderProgress progress)
	{
		if (progress.TradeRequest.RequestId == Id)
		{
			Progr = progress;
		}
	}

	public Order Wait()
	{
		try
		{
			DateTime now = DateTime.Now;
			while (true)
			{
				if (DateTime.Now.Subtract(now).TotalMilliseconds > (double)Timeout)
				{
					throw new TradeTimeoutException("Trade timeout");
				}
				if (Progr != null)
				{
					Msg status = Progr.TradeResult.Status;
					if (status != Msg.REQUEST_ACCEPTED && status != Msg.REQUEST_ON_WAY && status != Msg.REQUEST_EXECUTED && status != 0 && status != Msg.ORDER_PLACED)
					{
						throw new ServerException(status);
					}
					if (Order != null)
					{
						break;
					}
					Thread.Sleep(1);
				}
			}
			Order.RequestId = Id;
			return Order;
		}
		finally
		{
			Client.ProgressWaiters.TryRemove(Client_OnOrderProgress, out var value);
			Client.UpdateWaiters.TryRemove(Client_OnOrderUpdate, out value);
		}
	}
}
