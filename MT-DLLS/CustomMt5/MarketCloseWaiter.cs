using System;
using System.Collections.Concurrent;
using System.Threading;

namespace mtapi.mt5;

internal class MarketCloseWaiter
{
	private MT5API Client;

	private readonly int Id;

	private readonly int Timeout;

	private ConcurrentBag<OrderProgress> Progr = new ConcurrentBag<OrderProgress>();

	private Order Order;

	private long Ticket;

	private double ClosePrice;

	public MarketCloseWaiter(MT5API client, int id, int timeout, long ticket, bool notPartialClose, double closePrice)
	{
		Client = client;
		Id = id;
		Timeout = timeout;
		ClosePrice = closePrice;
		Client.ProgressWaiters.TryAdd(Client_OnOrderProgress, 0);
		Client.UpdateWaiters.TryAdd(Client_OnOrderUpdate, 0);
		Ticket = ticket;
	}

	private void Client_OnOrderUpdate(MT5API sender, OrderUpdate update)
	{
		if (update.Deal != null && update.Deal.PositionTicket == Ticket)
		{
			Order = new Order(new DealInternal[2] { update.Deal, update.OppositeDeal }, Id, Client);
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
				foreach (OrderProgress item in Progr)
				{
					Msg status = item.TradeResult.Status;
					if (status != Msg.REQUEST_ACCEPTED && status != Msg.REQUEST_ON_WAY && status != Msg.REQUEST_EXECUTED && status != Msg.REQUEST_EXECUTED_PARTIALLY && status != 0 && status != Msg.ORDER_PLACED)
					{
						throw string.IsNullOrEmpty(item.TradeResult.Comment) ? new ServerException(status) : new ServerException(status, item.TradeResult.Comment);
					}
				}
				if (Order != null)
				{
					break;
				}
				Thread.Sleep(1);
			}
			Order.RequestId = Id;
			long ticket = Order.Ticket;
			return Order;
		}
		finally
		{
			Client.ProgressWaiters.TryRemove(Client_OnOrderProgress, out var value);
			Client.UpdateWaiters.TryRemove(Client_OnOrderUpdate, out value);
		}
	}
}
