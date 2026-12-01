using System;
using System.Collections.Generic;
using System.Linq;

namespace mtapi.mt5;

internal class EquityHistory
{
	public List<EquityPoint> CalculateEquityHistory(DateTime from, MT5API api, EquityTimeframe timeframe, bool excludeSameBars, Dictionary<string, Dictionary<DateTime, Bar>> quoteHistory, List<Order> orders)
	{
		if (orders.Count == 0)
		{
			return new List<EquityPoint>();
		}
		List<BalancePoint> list = new List<BalancePoint>();
		double num = api.Account.Balance;
		foreach (Order order in orders)
		{
			list.Add(new BalancePoint
			{
				Balance = num,
				Time = order.CloseTime
			});
			num -= order.Profit + order.Commission + order.Swap;
		}
		list.Add(new BalancePoint
		{
			Balance = num
		});
		List<EquityPoint> list2 = new List<EquityPoint>();
		DateTime serverTime = api.ServerTime;
		serverTime = new DateTime(serverTime.Year, serverTime.Month, serverTime.Day, serverTime.Hour, serverTime.Minute, 0);
		list2.Add(new EquityPoint
		{
			Balance = Math.Round(api.Account.Balance, 8),
			Equity = Math.Round(api.AccountEquity, 8),
			Time = serverTime
		});
		DateTime value = new DateTime(serverTime.Year, serverTime.Month, serverTime.Day);
		if (timeframe < EquityTimeframe.D1)
		{
			while (serverTime.Subtract(value).TotalMinutes % (double)timeframe > 0.0)
			{
				serverTime = serverTime.AddMinutes(-1.0);
			}
		}
		else
		{
			serverTime = new DateTime(serverTime.Year, serverTime.Month, serverTime.Day);
		}
		List<BalancePoint>.Enumerator enumerator2 = list.GetEnumerator();
		if (!enumerator2.MoveNext())
		{
			throw new Exception("Balance history is empty");
		}
		double balance = enumerator2.Current.Balance;
		if (orders.Count > 0)
		{
			while (serverTime >= from)
			{
				if (enumerator2.Current != null)
				{
					while (serverTime < enumerator2.Current.Time && enumerator2.MoveNext())
					{
					}
				}
				if (enumerator2.Current != null)
				{
					balance = enumerator2.Current.Balance;
				}
				double profit = GetProfit(orders, quoteHistory, serverTime, api);
				double profit2 = GetProfit(api.GetOpenedOrders().ToList(), quoteHistory, serverTime, api);
				double value2 = balance + profit + profit2;
				bool flag = false;
				if (timeframe == EquityTimeframe.D1 && list2[0].Time.Year == serverTime.Year && list2[0].Time.Month == serverTime.Month && list2[0].Time.Day == serverTime.Day)
				{
					flag = true;
				}
				EquityPoint equityPoint = new EquityPoint
				{
					Balance = Math.Round(balance, 8),
					Equity = Math.Round(value2, 8),
					Time = serverTime
				};
				if (!flag)
				{
					if (excludeSameBars)
					{
						EquityPoint equityPoint2 = list2.Last();
						if (Math.Round(equityPoint.Balance, 8) != Math.Round(equityPoint2.Balance, 8) || Math.Round(equityPoint.Equity, 8) != Math.Round(equityPoint2.Equity, 8))
						{
							if (equityPoint2.Time.Subtract(equityPoint.Time).TotalMinutes > (double)timeframe)
							{
								list2.Add(new EquityPoint
								{
									Balance = equityPoint2.Balance,
									Equity = equityPoint2.Equity,
									Time = equityPoint.Time.AddMinutes((double)timeframe)
								});
							}
							list2.Add(equityPoint);
						}
					}
					else
					{
						list2.Add(equityPoint);
					}
				}
				serverTime = serverTime.AddMinutes(0 - timeframe);
			}
		}
		else
		{
			list2.Add(new EquityPoint
			{
				Balance = Math.Round(api.Account.Balance, 8),
				Equity = Math.Round(api.AccountEquity, 8),
				Time = from
			});
		}
		list2.Reverse();
		if (list2.Count > 0)
		{
			double balance2 = list2[0].Balance;
			foreach (EquityPoint item in list2)
			{
				item.RealizedPL = item.Balance - balance2;
				item.UnrealizedPL = item.Equity - item.Balance;
			}
		}
		if (list2.Count > 0)
		{
			List<EquityPoint> list3 = new List<EquityPoint>();
			int i;
			for (i = 0; list2[i].Balance == 0.0 && list2[i].Equity == 0.0 && i < list2.Count; i++)
			{
			}
			for (; i < list2.Count; i++)
			{
				list3.Add(list2[i]);
			}
			if (list3.Count == 0)
			{
				list3.Add(list2.First());
				if (list2.Count > 1)
				{
					list3.Add(list2.Last());
				}
			}
			return list3;
		}
		return list2;
	}

	public List<EquityPoint> CalculateEquityHistory(DateTime from, MT5API api, EquityTimeframe timeframe, bool excludeSameBars)
	{
		OrderHistoryEventArgs result = api.DownloadOrderHistoryAsync(from, api.ServerTime, OrderSort.CloseTime, ascending: false).Result;
		HashSet<string> hashSet = new HashSet<string>();
		foreach (Order order2 in result.Orders)
		{
			if (api.Symbols.Exist(order2.Symbol) && !hashSet.Contains(order2.Symbol))
			{
				hashSet.Add(order2.Symbol);
			}
		}
		Order[] openedOrders = api.GetOpenedOrders();
		foreach (Order order in openedOrders)
		{
			if (api.Symbols.Exist(order.Symbol) && !hashSet.Contains(order.Symbol))
			{
				hashSet.Add(order.Symbol);
			}
		}
		DateTime from2 = result.Orders.Min((Order item) => item.OpenTime);
		Dictionary<string, Dictionary<DateTime, Bar>> dictionary = new Dictionary<string, Dictionary<DateTime, Bar>>();
		foreach (string item in hashSet)
		{
			Bar[] result2 = api.DownloadQuoteHistoryAsync(item, from2, api.ServerTime, (int)timeframe).Result;
			Dictionary<DateTime, Bar> dictionary2 = new Dictionary<DateTime, Bar>();
			Bar[] array = result2;
			foreach (Bar bar in array)
			{
				dictionary2.Add(bar.Time, bar);
			}
			dictionary.Add(item, dictionary2);
		}
		return CalculateEquityHistory(from, api, timeframe, excludeSameBars, dictionary, result.Orders);
	}

	public double GetProfit(List<Order> orders, Dictionary<string, Dictionary<DateTime, Bar>> quoteHistory, DateTime time, MT5API api)
	{
		double num = 0.0;
		foreach (Order order in orders)
		{
			if ((order.CloseTime == default(DateTime) || time < order.CloseTime) && time > order.OpenTime && (order.OrderType == OrderType.Buy || order.OrderType == OrderType.Sell))
			{
				Dictionary<DateTime, Bar> dictionary = quoteHistory[order.Symbol];
				if (dictionary.Count > 0)
				{
					double price = GetPrice(dictionary, time);
					bool buy = order.OrderType == OrderType.Buy;
					num += api.CalculateOrderProfit(order.Symbol, order.OpenPrice, price, order.Lots, buy);
				}
			}
		}
		return num;
	}

	public double GetPrice(Dictionary<DateTime, Bar> bars, DateTime time)
	{
		if (bars.ContainsKey(time))
		{
			return bars[time].ClosePrice;
		}
		foreach (Bar value in bars.Values)
		{
			if (value.Time >= time)
			{
				return value.ClosePrice;
			}
		}
		return bars.Values.Last().ClosePrice;
	}
}
