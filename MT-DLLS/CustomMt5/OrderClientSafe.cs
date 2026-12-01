using System;
using System.Linq;

namespace mtapi.mt5;

public class OrderClientSafe
{
	public int TradeTimeoutSafe = 60000;

	public MT5API Api { get; }

	public OrderClientSafe(MT5API api)
	{
		Api = api ?? throw new ArgumentNullException("api");
		api.ExecutionTimeout = 15000;
	}

	private int GetId()
	{
		return Api.GetRequestId();
	}

	public Order OrderSend(string symbol, double lots, double price, OrderType type, double sl = 0.0, double tp = 0.0, ulong deviation = 0uL, string comment = null, FillPolicy fillPolicy = FillPolicy.Any, TradeType tradeType = TradeType.Transfer, double stoplimit = 0.0, Expiration expiration = null, long closeByTicket = 0L, PlacedType placedType = PlacedType.Manually)
	{
		int id = GetId();
		DateTime now = DateTime.Now;
		long expertId = ConvertTo.LongMs(DateTime.Now);
		while ((DateTime.Now - now).TotalMilliseconds < (double)TradeTimeoutSafe)
		{
			try
			{
				return Api.OrderSend(symbol, lots, price, type, sl, tp, deviation, comment, expertId, fillPolicy, tradeType, stoplimit, expiration, closeByTicket, placedType);
			}
			catch (ConnectException)
			{
				Api.Disconnect();
				Api.Connect();
				Order order = Api.Orders.Opened.Values.FirstOrDefault((Order o) => o.ExpertId == expertId);
				if (order != null)
				{
					return order;
				}
			}
			catch (TradeTimeoutException)
			{
				Api.Disconnect();
				Api.Connect();
				Order order2 = Api.Orders.Opened.Values.FirstOrDefault((Order o) => o.ExpertId == expertId);
				if (order2 != null)
				{
					return order2;
				}
			}
		}
		throw new TradeTimeoutException($"Cannot send order in {TradeTimeoutSafe / 1000} seconds");
	}

	public Order OrderClose(long ticket, string symbol, double price, double lots, OrderType type, ulong deviation = 0uL, FillPolicy fillPolicy = FillPolicy.Any, long closeByTicket = 0L, PlacedType placedType = PlacedType.Manually)
	{
		DateTime now = DateTime.Now;
		while ((DateTime.Now - now).TotalMilliseconds < (double)TradeTimeoutSafe)
		{
			try
			{
				return Api.OrderClose(ticket, symbol, price, lots, type, deviation, fillPolicy, 0L, null, closeByTicket, placedType);
			}
			catch (ConnectException)
			{
				Api.Disconnect();
				Api.Connect();
				try
				{
					OrderHistoryEventArgs orderHistoryEventArgs = Api.DownloadOrderHistory(Api.ServerTime.AddMinutes(-5.0), Api.ServerTime);
					Order order = orderHistoryEventArgs.Orders.FirstOrDefault(delegate(Order o)
					{
						int result;
						if (o.Ticket == ticket)
						{
							DealInternal dealInternalOut = o.DealInternalOut;
							result = ((dealInternalOut != null && dealInternalOut.Lots == lots) ? 1 : 0);
						}
						else
						{
							result = 0;
						}
						return (byte)result != 0;
					});
					if (order != null)
					{
						return order;
					}
				}
				catch
				{
				}
			}
			catch (TradeTimeoutException)
			{
				Api.Disconnect();
				Api.Connect();
				try
				{
					OrderHistoryEventArgs orderHistoryEventArgs2 = Api.DownloadOrderHistory(Api.ServerTime.AddMinutes(-5.0), Api.ServerTime);
					Order order2 = orderHistoryEventArgs2.Orders.FirstOrDefault((Order o) => o.Ticket == ticket);
					if (order2 != null)
					{
						return order2;
					}
				}
				catch
				{
				}
			}
		}
		throw new TradeTimeoutException($"Cannot close order in {TradeTimeoutSafe / 1000} seconds");
	}

	public void OrderDelete(long ticket, OrderType type, string symbol, double lots, double price)
	{
		DateTime now = DateTime.Now;
		while ((DateTime.Now - now).TotalMilliseconds < (double)TradeTimeoutSafe)
		{
			try
			{
				Api.OrderClose(ticket, symbol, price, lots, type, 0uL, FillPolicy.Any, 0L, null, 0L);
				return;
			}
			catch (ConnectException)
			{
				Api.Disconnect();
				Api.Connect();
				if (!Api.Orders.Opened.ContainsKey(ticket))
				{
					return;
				}
			}
			catch (TradeTimeoutException)
			{
				Api.Disconnect();
				Api.Connect();
				if (!Api.Orders.Opened.ContainsKey(ticket))
				{
					return;
				}
			}
		}
		throw new TradeTimeoutException($"Cannot delete order in {TradeTimeoutSafe / 1000} seconds");
	}

	public void OrderModify(long ticket, string symbol, double lots, double price, OrderType type, double sl, double tp, long expertId = 0L, double stoplimit = 0.0, Expiration expiration = null, string comment = null)
	{
		DateTime now = DateTime.Now;
		while ((DateTime.Now - now).TotalMilliseconds < (double)TradeTimeoutSafe)
		{
			try
			{
				Api.OrderModify(ticket, symbol, lots, price, type, sl, tp, expertId, stoplimit, expiration, comment);
				return;
			}
			catch (ConnectException)
			{
				Api.Connect();
			}
			catch (TradeTimeoutException)
			{
				Api.Connect();
			}
		}
		throw new TradeTimeoutException($"Cannot modify order in {TradeTimeoutSafe / 1000} seconds");
	}
}
