using System;
using System.Collections.Concurrent;
using System.Threading;

namespace mtapi.mt5;

internal class PendingOpenWaiter
{
	private MT5API Client;

	private readonly int Id;

	private readonly int Timeout;

	private OrderProgress Progr;

	private Order Order;

	private long Ticket;

	private ConcurrentBag<Order> Orders = new ConcurrentBag<Order>();

	public PendingOpenWaiter(MT5API client, int id, int timeout)
	{
		Client = client;
		Id = id;
		Timeout = timeout;
		Client.ProgressWaiters.TryAdd(Client_OnOrderProgress, 0);
		Client.UpdateWaiters.TryAdd(Client_OnOrderUpdate, 0);
	}

	private void Client_OnOrderUpdate(MT5API sender, OrderUpdate update)
	{
		if (update.OrderInternal != null)
		{
			if (Ticket == 0)
			{
				Orders.Add(new Order(update.OrderInternal, Client));
			}
			else if (update.OrderInternal.TicketNumber == Ticket)
			{
				Order = new Order(update.OrderInternal, Client);
			}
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
				if (Progr == null)
				{
					continue;
				}
				Msg status = Progr.TradeResult.Status;
				if (status != Msg.REQUEST_ACCEPTED && status != Msg.REQUEST_ON_WAY && status != Msg.REQUEST_EXECUTED && status != 0 && status != Msg.ORDER_PLACED)
				{
					throw new ServerException(status);
				}
				if (Progr != null && Progr.TradeResult.TicketNumber != 0 && Progr.TradeResult.Status == Msg.REQUEST_EXECUTED)
				{
					Ticket = Progr.TradeResult.TicketNumber;
					foreach (Order order in Orders)
					{
						if (order.Ticket == Ticket)
						{
							Order = order;
						}
					}
				}
				if (Order != null)
				{
					break;
				}
				Thread.Sleep(1);
			}
			Orders = null;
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
