using System;
using System.Collections.Concurrent;
using System.Threading;

namespace mtapi.mt5;

internal class ModifyWaiter
{
	private MT5API Client;

	private readonly int Id;

	private readonly int Timeout;

	private ConcurrentBag<OrderProgress> Progr = new ConcurrentBag<OrderProgress>();

	public ModifyWaiter(MT5API client, int id, int timeout)
	{
		Client = client;
		Id = id;
		Timeout = timeout;
		Client.ProgressWaiters.TryAdd(Client_OnOrderProgress, 0);
	}

	private void Client_OnOrderProgress(MT5API sender, OrderProgress progress)
	{
		if (progress.TradeRequest.RequestId == Id)
		{
			Progr.Add(progress);
		}
	}

	public void Wait()
	{
		try
		{
			DateTime now = DateTime.Now;
			while (!(DateTime.Now.Subtract(now).TotalMilliseconds > (double)Timeout))
			{
				if (Progr == null)
				{
					continue;
				}
				foreach (OrderProgress item in Progr)
				{
					Msg status = item.TradeResult.Status;
					if (status != Msg.REQUEST_ACCEPTED && status != Msg.REQUEST_ON_WAY && status != Msg.REQUEST_EXECUTED && status != 0 && status != Msg.ORDER_PLACED)
					{
						throw new ServerException(status);
					}
					if (status == Msg.REQUEST_EXECUTED)
					{
						return;
					}
				}
				Thread.Sleep(1);
			}
			throw new TradeTimeoutException("Trade timeout");
		}
		finally
		{
			Client.ProgressWaiters.TryRemove(Client_OnOrderProgress, out var _);
		}
	}
}
