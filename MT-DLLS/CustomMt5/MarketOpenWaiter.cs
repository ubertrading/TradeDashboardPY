using System;
using System.Collections.Concurrent;
using System.Threading;

namespace mtapi.mt5;

internal class MarketOpenWaiter
{
	private MT5API Client;

	private readonly int Id;

	private readonly int Timeout;

	private ConcurrentBag<OrderProgress> Progr = new ConcurrentBag<OrderProgress>();

	private ConcurrentBag<OrderUpdate> Updates = new ConcurrentBag<OrderUpdate>();

	private Order Order;

	private long Ticket;

	public MarketOpenWaiter(MT5API client, int id, int timeout)
	{
		Client = client;
		Id = id;
		Timeout = timeout;
		Client.ProgressWaiters.TryAdd(Client_OnOrderProgress, 0);
		Client.UpdateWaiters.TryAdd(Client_OnOrderUpdate, 0);
	}

	private void Client_OnOrderUpdate(MT5API sender, OrderUpdate update)
	{
		if (update.Deal != null)
		{
			if (Ticket == 0)
			{
				Updates.Add(update);
			}
			else if (update.Deal.OrderTicket == Ticket)
			{
				Order = new Order(new DealInternal[1] { update.Deal }, Id, Client);
			}
		}
	}

	private void Client_OnOrderProgress(MT5API sender, OrderProgress progress)
	{
		if (progress.TradeRequest.RequestId == Id)
		{
			Progr.Add(progress);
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
				foreach (OrderProgress item in Progr)
				{
					Msg status = item.TradeResult.Status;
					if (status != Msg.REQUEST_ACCEPTED && status != Msg.REQUEST_ON_WAY && status != Msg.REQUEST_EXECUTED && status != Msg.REQUEST_EXECUTED_PARTIALLY && status != 0 && status != Msg.ORDER_PLACED)
					{
						throw string.IsNullOrEmpty(item.TradeResult.Comment) ? new ServerException(status) : new ServerException(status, item.TradeResult.Comment);
					}
				}
				foreach (OrderProgress item2 in Progr)
				{
					if (item2.TradeResult.TicketNumber == 0)
					{
						continue;
					}
					Ticket = item2.TradeResult.TicketNumber;
					foreach (OrderUpdate update in Updates)
					{
						if (update.Deal.PositionTicket == Ticket || update.Deal.OrderTicket == Ticket)
						{
							Order = new Order(new DealInternal[1] { update.Deal }, Id, Client);
						}
					}
				}
				if (Order != null)
				{
					break;
				}
				Thread.Sleep(1);
			}
			Order.RequestId = Id;
			if (Client.AccountMethod == AccMethod.Hedging)
			{
				Client.Orders.Opened.TryAdd(Order.Ticket, Order);
			}
			return Order;
		}
		finally
		{
			Client.ProgressWaiters.TryRemove(Client_OnOrderProgress, out var value);
			Client.UpdateWaiters.TryRemove(Client_OnOrderUpdate, out value);
		}
	}
}
