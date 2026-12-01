using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using mtapi.mt5.Struct;

namespace mtapi.mt5;

internal class OpenedClosedOrders
{
	private struct ReqIdEntry
	{
		internal int Id;

		internal DateTime At;
	}

	private Logger Log;

	private readonly MT5API Api;

	internal ConcurrentDictionary<long, Order> Opened = new ConcurrentDictionary<long, Order>();

	internal ConcurrentDictionary<long, Order> Closed = new ConcurrentDictionary<long, Order>();

	internal ConcurrentDictionary<long, byte> TicketsStopLoss = new ConcurrentDictionary<long, byte>();

	internal ConcurrentDictionary<long, byte> TicketsTakeProfit = new ConcurrentDictionary<long, byte>();

	private string Proc;

	private int num = 0;

	private LinkedList<OrderUpdate> OrderUpdates = new LinkedList<OrderUpdate>();

	private readonly ConcurrentDictionary<long, ReqIdEntry> ReqId = new ConcurrentDictionary<long, ReqIdEntry>();

	internal OpenedClosedOrders(MT5API api, Logger log)
	{
		Api = api;
		Log = log;
	}

	internal void Api_OnOrderUpdate(MT5API sender, OrderUpdate update)
	{
		Proc = "0 ";
		try
		{
			Process(sender, update);
			Proc += "36 ";
		}
		catch (Exception ex)
		{
			Log.warn(ex, Api);
		}
	}

	[MethodImpl(MethodImplOptions.Synchronized)]
	private void Process(MT5API sender, OrderUpdate update)
	{
		if (sender == null || update == null)
		{
			return;
		}
		foreach (OrderUpdate orderUpdate in OrderUpdates)
		{
			if (OrderUpdate.AreEqual(orderUpdate, update))
			{
				return;
			}
		}
		OrderUpdates.AddLast(update);
		if (OrderUpdates.Count > 100)
		{
			OrderUpdates.RemoveFirst();
		}
		Proc += "1 ";
		OrderInternal orderInternal = update.OrderInternal;
		if (orderInternal != null)
		{
			if (orderInternal.State == OrderState.Placed)
			{
				Proc += "2 ";
				if (orderInternal.DealTicket == 0)
				{
					if (Opened.TryGetValue(orderInternal.TicketNumber, out var value))
					{
						Proc += "3 ";
						value.Update(new Order(orderInternal, sender));
						update.Type = UpdateType.PendingModify;
					}
					else
					{
						Proc += "4 ";
						value = new Order(orderInternal, sender);
						if (value.OrderType != OrderType.Sell && value.OrderType != 0)
						{
							Opened.TryAdd(orderInternal.TicketNumber, value);
						}
						update.Type = UpdateType.PendingOpen;
					}
					update.Order = value;
				}
			}
			else if (orderInternal.State == OrderState.Cancelled || orderInternal.State == OrderState.Expired || orderInternal.State == OrderState.Rejected)
			{
				Proc += "5 ";
				if (!orderInternal.IsTradeOrder() && Opened.TryGetValue(orderInternal.TicketNumber, out var value2) && value2.OrderType != 0 && value2.OrderType != OrderType.Sell)
				{
					Proc += "6 ";
					value2.Update(new Order(orderInternal, sender));
					Closed.TryAdd(orderInternal.TicketNumber, value2);
					while (Closed.Count > 100)
					{
						Closed.TryRemove(Closed.Keys.Min(), out var _);
					}
					Opened.TryRemove(orderInternal.TicketNumber, out var _);
					update.Order = value2;
				}
				else
				{
					update.Order = new Order(orderInternal, sender);
				}
				Proc += "7 ";
				if (orderInternal.State == OrderState.Expired)
				{
					update.Type = UpdateType.Expired;
				}
				else if (orderInternal.State == OrderState.Rejected)
				{
					update.Type = UpdateType.Rejected;
				}
				else
				{
					update.Type = UpdateType.PendingClose;
				}
			}
			else if (orderInternal.State == OrderState.Started)
			{
				Proc += "8 ";
				update.Order = new Order(orderInternal, sender);
				update.Type = UpdateType.Started;
			}
			else if (orderInternal.State == OrderState.Filled)
			{
				Proc += "9 ";
				if (Opened.TryGetValue(orderInternal.DealTicket, out var _))
				{
					if (orderInternal.PlacedType == PlacedType.OnSL)
					{
						TicketsStopLoss.TryAdd(orderInternal.DealTicket, 0);
					}
					else if (orderInternal.PlacedType == PlacedType.OnTP)
					{
						TicketsTakeProfit.TryAdd(orderInternal.DealTicket, 0);
					}
				}
				if (Opened.TryGetValue(orderInternal.TicketNumber, out var value6))
				{
					update.Order = value6;
				}
				else
				{
					update.Order = new Order(orderInternal, sender);
				}
				update.Type = UpdateType.Filled;
			}
			else if (orderInternal.State == OrderState.RequestCancelling)
			{
				Proc += "10 ";
				if (Opened.TryGetValue(orderInternal.TicketNumber, out var value7))
				{
					update.Order = value7;
				}
				else
				{
					update.Order = new Order(orderInternal, sender);
				}
				update.Type = UpdateType.Cancelling;
			}
		}
		DealInternal deal = update.Deal;
		if (deal != null)
		{
			Proc += "11 ";
			byte value9;
			Order value10;
			Order value11;
			if (deal.PlacedType == PlacedType.OnSL)
			{
				if (Opened.TryGetValue(deal.PositionTicket, out var value8))
				{
					TicketsStopLoss.TryRemove(deal.PositionTicket, out value9);
					value8.UpdateOnStop(deal);
					update.Order = value8;
					update.Type = UpdateType.OnStopLoss;
					Closed.TryAdd(deal.PositionTicket, update.Order);
					while (Closed.Count > 100)
					{
						Closed.TryRemove(Closed.Keys.Min(), out value10);
					}
					Opened.TryRemove(deal.PositionTicket, out value10);
				}
			}
			else if (deal.PlacedType == PlacedType.OnTP && Opened.TryGetValue(deal.PositionTicket, out value11))
			{
				TicketsTakeProfit.TryRemove(deal.PositionTicket, out value9);
				value11.UpdateOnStop(deal);
				update.Order = value11;
				update.Type = UpdateType.OnTakeProfit;
				Closed.TryAdd(deal.PositionTicket, update.Order);
				while (Closed.Count > 100)
				{
					Closed.TryRemove(Closed.Keys.Min(), out value10);
				}
				Opened.TryRemove(deal.PositionTicket, out value10);
			}
			if (deal.Type == DealType.Balance || deal.Type == DealType.Credit)
			{
				Proc += "12 ";
				long ticketNumber = deal.TicketNumber;
				if (Closed.ContainsKey(ticketNumber))
				{
					return;
				}
				foreach (Order value25 in Closed.Values)
				{
					if (value25.DealType == deal.Type && value25.Profit == deal.Profit && Math.Abs(deal.OpenTimeAsDateTime.Subtract(value25.OpenTime).TotalSeconds) < 3.0)
					{
						return;
					}
				}
				update.Order = new Order(deal, sender);
				update.Type = ((deal.Type == DealType.Credit) ? UpdateType.Credit : UpdateType.Balance);
				Closed.TryAdd(ticketNumber, update.Order);
				while (Closed.Count > 100)
				{
					Closed.TryRemove(Closed.Keys.Min(), out value10);
				}
			}
			else
			{
				Proc += "14 ";
				long positionTicket = deal.PositionTicket;
				long num = 0L;
				if (deal.Direction == Direction.OutBy && deal.Comment != null && deal.Comment.Contains("by #"))
				{
					num = long.Parse(deal.Comment.Substring(deal.Comment.IndexOf("by #") + "by #".Length));
				}
				DealInternal oppositeDeal = update.OppositeDeal;
				if (positionTicket == 0)
				{
					Proc += "15 ";
					if (oppositeDeal != null)
					{
						positionTicket = oppositeDeal.PositionTicket;
						int num2 = 5;
						if (Api.Symbols != null)
						{
							SymbolInfo info = Api.Symbols.GetInfo(oppositeDeal.Symbol);
							if (info != null)
							{
								num2 = info.Digits;
							}
						}
						if (deal.OpenTimeMs != oppositeDeal.OpenTimeMs)
						{
							Proc += "16 ";
							if (Opened.TryGetValue(positionTicket, out var value12))
							{
								Proc += "17 ";
								if (oppositeDeal.StopLoss > 0.0 && TicketsStopLoss.ContainsKey(oppositeDeal.PositionTicket))
								{
									Proc += "18 ";
									TicketsStopLoss.TryRemove(oppositeDeal.PositionTicket, out value9);
									value12.UpdateOnStop(oppositeDeal, unusual: true);
									update.Order = value12;
									update.Type = UpdateType.OnStopLoss;
									Closed.TryAdd(positionTicket, update.Order);
									while (Closed.Count > 100)
									{
										Closed.TryRemove(Closed.Keys.Min(), out value10);
									}
									Opened.TryRemove(positionTicket, out value10);
								}
								else if (oppositeDeal.TakeProfit > 0.0 && TicketsTakeProfit.ContainsKey(oppositeDeal.PositionTicket))
								{
									Proc += "19 ";
									TicketsTakeProfit.TryRemove(oppositeDeal.PositionTicket, out value9);
									value12.UpdateOnStop(oppositeDeal, unusual: true);
									update.Order = value12;
									update.Type = UpdateType.OnTakeProfit;
									Closed.TryAdd(positionTicket, update.Order);
									while (Closed.Count > 100)
									{
										Closed.TryRemove(Closed.Keys.Min(), out value10);
									}
									Opened.TryRemove(positionTicket, out value10);
								}
								else
								{
									Proc += "20 ";
									if (!value12.Update(new Order(oppositeDeal, sender)))
									{
										return;
									}
									update.Order = value12;
									update.Type = UpdateType.MarketModify;
								}
							}
						}
					}
				}
				else if (deal.OpenTimeMs == oppositeDeal?.OpenTimeMs && Api.AccountMethod == AccMethod.Hedging)
				{
					Proc += "21 ";
					update.Type = UpdateType.MarketOpen;
					if (Opened.TryGetValue(positionTicket, out var value13))
					{
						value13.Update(new Order(deal, sender));
					}
					else
					{
						value13 = new Order(deal, sender);
						Opened.TryAdd(positionTicket, value13);
					}
					update.Order = value13;
				}
				else
				{
					Proc += "23 ";
					Order value17;
					Order value23;
					if (Api.AccountMethod == AccMethod.Netting || Api.AccountMethod == AccMethod.Default)
					{
						if (oppositeDeal != null)
						{
							int num3 = 5;
							if (Api.Symbols != null)
							{
								SymbolInfo info2 = Api.Symbols.GetInfo(oppositeDeal.Symbol);
								if (info2 != null)
								{
									num3 = info2.Digits;
								}
							}
							long num4 = 0L;
							foreach (Order value26 in Opened.Values)
							{
								if (value26.Symbol == deal.Symbol && (value26.OrderType == OrderType.Buy || value26.OrderType == OrderType.Sell))
								{
									num4 = value26.Ticket;
									break;
								}
							}
							if (num4 > 0 && Opened.ContainsKey(num4))
							{
								Proc += "27 ";
								Order order = Opened[num4];
								if (order != null)
								{
									Order order2 = order.Clone();
									order.Update(new Order(oppositeDeal, sender));
									order.Ticket = oppositeDeal.TicketNumber;
									Opened.TryRemove(num4, out value10);
									Opened.TryRemove(deal.OrderTicket, out value10);
									if (oppositeDeal.Volume != 0)
									{
										Opened.TryAdd(order.Ticket, order);
										update.Type = UpdateType.MarketOpen;
										update.Order = new Order(deal, sender);
									}
									else
									{
										Proc += "28 ";
										update.Type = UpdateType.MarketClose;
										if (Closed.TryGetValue(positionTicket, out var value14))
										{
											value14.Update(order2);
										}
										else
										{
											Closed.TryAdd(positionTicket, order2);
											while (Closed.Count > 100)
											{
												Closed.TryRemove(Closed.Keys.Min(), out var _);
											}
										}
										update.Order = new Order(new DealInternal[2] { deal, oppositeDeal }, sender);
									}
								}
							}
							else if (!Closed.ContainsKey(oppositeDeal.TicketNumber))
							{
								Order order3 = new Order(deal, sender);
								if (Opened.TryGetValue(positionTicket, out var value16))
								{
									value16.Update(order3);
								}
								else
								{
									Opened.TryAdd(positionTicket, order3);
								}
								update.Type = UpdateType.MarketOpen;
								update.Order = order3;
							}
						}
					}
					else if (Opened.TryGetValue(positionTicket, out value17))
					{
						Proc += "24 ";
						if (deal.PlacedType == PlacedType.OnStopOut || (deal.Direction == Direction.Out && (deal.PlacedType == PlacedType.OnSL || deal.PlacedType == PlacedType.OnTP)))
						{
							Proc += "25 ";
							if (deal.PlacedType == PlacedType.OnSL)
							{
								update.Type = UpdateType.OnStopLoss;
							}
							else if (deal.PlacedType == PlacedType.OnTP)
							{
								update.Type = UpdateType.OnTakeProfit;
							}
							else
							{
								update.Type = UpdateType.OnStopOut;
							}
							value17.UpdateOnStop(deal);
							Closed.TryAdd(positionTicket, value17);
							while (Closed.Count > 100)
							{
								Closed.TryRemove(Closed.Keys.Min(), out var _);
							}
							Opened.TryRemove(positionTicket, out var _);
							update.Order = value17;
							update.Order.State = OrderState.Filled;
						}
						else if (deal.Direction != 0)
						{
							Proc += "26 ";
							double lots = new Order(deal, sender).Lots;
							if (Math.Round(value17.Lots, 8) == lots)
							{
								value17.Lots = 0.0;
								Opened.TryRemove(positionTicket, out value10);
								update.Type = UpdateType.MarketClose;
								value17.Update(deal);
								value17.Swap = deal.Swap;
							}
							else
							{
								value17.Lots -= lots;
								update.Type = UpdateType.PartialClose;
								value17.Update(deal);
								if (oppositeDeal != null)
								{
									value17.Profit = oppositeDeal.Profit;
									value17.Swap = oppositeDeal.Swap;
									value17.Commission = oppositeDeal.Commission;
								}
								List<DealInternal> list = new List<DealInternal>(value17.PartialCloseDeals);
								list.Add(deal);
								value17.PartialCloseDeals = list.ToArray();
							}
							update.Order = value17;
							if (update.Type == UpdateType.MarketClose)
							{
								update.Order.Profit = update.Order.CloseProfit;
							}
							if (num > 0)
							{
								update.Type = UpdateType.MarketCloseBy;
								if (Opened.TryGetValue(num, out var value20))
								{
									if (value20.Lots == lots)
									{
										Opened.TryRemove(num, out value10);
									}
									else if (value20.Lots > lots)
									{
										value20.Lots -= lots;
									}
								}
								update.CloseByTicket = num;
							}
							Proc += "30 ";
							if (Closed.TryGetValue(positionTicket, out var value21))
							{
								value21.Update(value17);
							}
							else
							{
								Closed.TryAdd(positionTicket, value17);
								while (Closed.Count > 100)
								{
									Closed.TryRemove(Closed.Keys.Min(), out var _);
								}
							}
						}
					}
					else if (oppositeDeal != null && Opened.TryGetValue(oppositeDeal.PositionTicket, out value23))
					{
						Proc += "32 ";
						value23.Update(new Order(oppositeDeal, sender));
						update.Order = value23;
						update.Type = UpdateType.MarketModify;
					}
					else if (oppositeDeal != null && (Api.AccountMethod == AccMethod.Netting || Api.AccountMethod == AccMethod.Default))
					{
						Opened.TryAdd(positionTicket, new Order(oppositeDeal, sender));
					}
					else if (Api.AccountMethod == AccMethod.Hedging && deal.Direction == Direction.In && deal.OpenTimeMs > 0)
					{
						Proc += "21 ";
						update.Type = UpdateType.MarketOpen;
						if (Opened.TryGetValue(positionTicket, out var value24))
						{
							value24.Update(new Order(deal, sender));
							update.Order = value24;
						}
						else
						{
							value23 = new Order(deal, sender);
							Opened.TryAdd(positionTicket, value23);
							update.Order = value23;
						}
					}
				}
			}
			if (deal.Type == DealType.Credit)
			{
				Api.Account.Credit += deal.Profit + deal.Swap + deal.Commission;
			}
			else
			{
				Api.Account.Balance += deal.Profit + deal.Swap + deal.Commission;
			}
		}
		Proc += "33 ";
		Order order4 = update.Order;
		if (order4 != null)
		{
			if (Math.Round(order4.Commission, 8) == Math.Round(order4.OpenPrice, 8))
			{
				order4.Commission = 0.0;
			}
			update.Order = order4.Clone();
		}
		Proc += "34 ";
	}

	private bool AreAlmostEqual(double a, double b, int digits)
	{
		if (digits <= 0)
		{
			long num = (long)a;
			long num2 = (long)b;
			return num / 10 == num2 / 10;
		}
		double num3 = Math.Pow(10.0, digits - 1);
		long num4 = (long)(a * num3);
		long num5 = (long)(b * num3);
		return num4 == num5;
	}

	internal void Add(List<DealInternal> deals, MT5API api)
	{
		Add(deals, api, Opened);
	}

	internal static void Add(List<DealInternal> deals, MT5API api, ConcurrentDictionary<long, Order> dic)
	{
		foreach (DealInternal deal in deals)
		{
			Order order = new Order(deal, api);
			dic.TryAdd(deal.TicketNumber, order);
			if (api.Connection != null)
			{
				UpdateClosePriceAsync(order, api);
			}
		}
	}

	private static void UpdateClosePriceAsync(Order order, MT5API api)
	{
		Task.Run(async delegate
		{
			try
			{
				if (order.OrderType == OrderType.Buy)
				{
					Order order2 = order;
					order2.ClosePrice = (await api.GetQuoteAsync(order.Symbol)).Bid;
				}
				else if (order.OrderType == OrderType.Sell)
				{
					Order order3 = order;
					order3.ClosePrice = (await api.GetQuoteAsync(order.Symbol)).Ask;
				}
			}
			catch (Exception)
			{
			}
		});
	}

	internal void Add(List<OrderInternal> orders, MT5API api)
	{
		Add(orders, api, Opened);
	}

	internal static void Add(List<OrderInternal> orders, MT5API api, ConcurrentDictionary<long, Order> dic)
	{
		foreach (OrderInternal order in orders)
		{
			dic.TryAdd(order.TicketNumber, new Order(order, api));
		}
	}

	internal void ParseTrades(InBuf buf)
	{
		byte b = buf.Byte();
		switch (b)
		{
		case 7:
			try
			{
				UpdateSymbols(buf);
				break;
			}
			catch (Exception ex)
			{
				Log.warn(ex, Api);
				break;
			}
		case 8:
		case 9:
			break;
		case 17:
			UpdateTickers(buf);
			break;
		case 19:
			UpdateAccount(buf);
			break;
		case 31:
			UpdateOrders(buf);
			break;
		case 32:
			UpdateHistoryOrders(buf);
			break;
		case 33:
			UpdateDeals(buf);
			break;
		case 35:
			UpdateTradeRequest(buf);
			break;
		case 40:
			UpdateSpreads(buf);
			break;
		default:
			b.ToString();
			break;
		}
	}

	private void UpdateSpreads(InBuf buf)
	{
		Log.trace("UpdateSpreads");
	}

	private static bool IsIntermediate(Msg status)
	{
		return status == Msg.REQUEST_ON_WAY || status == Msg.REQUEST_ACCEPTED || status == Msg.REQUEST_PROCESSED || status == Msg.ORDER_PLACED || status == Msg.REQUEST_EXECUTED_PARTIALLY || status == Msg.REQUEST_RETURNED_IN_QUEUE;
	}

	private void PruneReqId()
	{
		if (ReqId.Count < 256)
		{
			return;
		}
		DateTime dateTime = DateTime.UtcNow.AddMinutes(-10.0);
		foreach (KeyValuePair<long, ReqIdEntry> item in ReqId)
		{
			if (item.Value.At < dateTime)
			{
				ReqId.TryRemove(item.Key, out var _);
			}
		}
	}

	private void UpdateTradeRequest(InBuf buf)
	{
		Log.trace("UpdateTradeRequest");
		if (buf == null)
		{
			throw new ArgumentNullException("UpdateTradeRequest: buf is null");
		}
		int num = buf.Int();
		OrderProgress[] array = new OrderProgress[num];
		int count = buf.Left / num - 1212;
		for (int i = 0; i < num; i++)
		{
			OrderProgress orderProgress = new OrderProgress();
			orderProgress.OrderUpdate = buf.Struct<TransactionInfo>();
			if (Api.Connection != null && Api.Connection.TradeBuild <= 1891)
			{
				throw new NotImplementedException("TradeBuild <= 1891");
			}
			orderProgress.TradeRequest = buf.Struct<TradeRequest>();
			orderProgress.TradeResult = buf.Struct<TradeResult>();
			buf.Bytes(count);
			array[i] = orderProgress;
		}
		LinkedList<OrderProgress> linkedList = new LinkedList<OrderProgress>();
		OrderProgress[] array2 = array;
		foreach (OrderProgress orderProgress2 in array2)
		{
			bool flag = !IsIntermediate(orderProgress2.TradeResult.Status);
			long ticketNumber = orderProgress2.TradeResult.TicketNumber;
			if (ticketNumber != 0)
			{
				ReqIdEntry value2;
				if (orderProgress2.TradeRequest.RequestId != 0)
				{
					ReqIdEntry value;
					if (flag)
					{
						ReqId.TryRemove(ticketNumber, out value);
					}
					else
					{
						ConcurrentDictionary<long, ReqIdEntry> reqId = ReqId;
						value = new ReqIdEntry
						{
							Id = orderProgress2.TradeRequest.RequestId,
							At = DateTime.UtcNow
						};
						reqId[ticketNumber] = value;
						PruneReqId();
					}
				}
				else if (flag ? ReqId.TryRemove(ticketNumber, out value2) : ReqId.TryGetValue(ticketNumber, out value2))
				{
					orderProgress2.TradeRequest.RequestId = value2.Id;
				}
			}
			linkedList.AddLast(orderProgress2);
		}
		Api.OnOrderProgressCall(linkedList.ToArray());
	}

	private void UpdateDeals(InBuf buf)
	{
		Log.trace("UpdateDeals");
		int num = buf.Int();
		OrderUpdate[] array = new OrderUpdate[num];
		if (Api.Connection != null && Api.Connection.TradeBuild <= 1892)
		{
			throw new NotImplementedException("TradeBuild <= 1892");
		}
		for (int i = 0; i < num; i++)
		{
			OrderUpdate orderUpdate = new OrderUpdate();
			orderUpdate.Trans = buf.Struct<TransactionInfo>();
			orderUpdate.Deal = buf.Struct<DealInternal>();
			orderUpdate.OppositeDeal = buf.Struct<DealInternal>();
			PumpDeals5D8 pumpDeals5D = buf.Struct<PumpDeals5D8>();
			PumpDeals698 pumpDeals = buf.Struct<PumpDeals698>();
			if (Api.Connection.TradeBuild > 1241)
			{
				DealInternal[] array2 = buf.Array<DealInternal>();
				DealInternal[] array3 = buf.Array<DealInternal>();
				array[i] = orderUpdate;
			}
		}
		Api.OnOrderUpdateCall(array);
	}

	private void UpdateHistoryOrders(InBuf buf)
	{
		Log.trace("UpdateHistoryOrders");
	}

	private void UpdateOrders(InBuf buf)
	{
		Log.trace("UpdateOrders");
		while (Api.Connection == null)
		{
			Thread.Sleep(10);
		}
		int num = buf.Int();
		OrderUpdate[] array = new OrderUpdate[num];
		for (int i = 0; i < num; i++)
		{
			if (Api.Connection.TradeBuild <= 1891)
			{
				throw new NotImplementedException("TradeBuild <= 1891");
			}
			OrderUpdate orderUpdate = new OrderUpdate();
			orderUpdate.Trans = buf.Struct<TransactionInfo>();
			orderUpdate.OrderInternal = buf.Struct<OrderInternal>();
			array[i] = orderUpdate;
		}
		Api.OnOrderUpdateCall(array);
	}

	private void UpdateAccount(InBuf buf)
	{
		Log.trace("UpdateSymbolSet");
		int num = buf.Int();
		for (int i = 0; i < num; i++)
		{
			buf.Bytes(216);
			Api.Account = UDT.ReadStruct<AccountRec>(buf);
		}
	}

	private void UpdateTickers(InBuf buf)
	{
		Log.trace("UpdateTickers");
		int num = buf.Int();
		for (int i = 0; i < num; i++)
		{
			buf.Bytes(24);
			if (Api.Connection?.SymBuild <= 1036)
			{
				throw new NotImplementedException();
			}
			Ticker ticker = buf.Struct<Ticker>();
		}
	}

	private void UpdateSymbolsBase(InBuf buf)
	{
		Log.trace("UpdateSymbolSet");
		int num = buf.Int();
		for (int i = 0; i < num; i++)
		{
			SymbolConfig symbolConfig = buf.Struct<SymbolConfig>();
			SymBaseInfo symBaseInfo = UDT.ReadStruct<SymBaseInfo>(buf);
			UpdateAction action = symbolConfig.Action;
			UpdateAction updateAction = action;
			if ((uint)updateAction > 2u)
			{
			}
		}
		if (Api.Connection?.SymBuild >= 4072)
		{
			AccountLoader.LoadLeveargeBase(buf, Api.Symbols, Log);
		}
	}

	private void UpdateSymbolSet(InBuf buf)
	{
		Log.trace("UpdateSymbolSet");
		int num = buf.Int();
		for (int i = 0; i < num; i++)
		{
			SymbolConfig symbolConfig = buf.Struct<SymbolConfig>();
			SymbolSet symbolSet = UDT.ReadStruct<SymbolSet>(buf);
			UpdateAction action = symbolConfig.Action;
			UpdateAction updateAction = action;
			if ((uint)updateAction > 2u)
			{
			}
		}
	}

	private void UpdateSymbols(InBuf buf)
	{
		Log.trace("UpdateSymbols");
		while (Api.Connection == null)
		{
			Thread.Sleep(10);
		}
		Symbols symbols = Api.Symbols;
		if (symbols?.Infos == null || symbols.InfosById == null || symbols.Groups == null || symbols.Sessions == null)
		{
			throw new Exception("Symbol update received before symbols loaded, skipped (full list arrives with account load)");
		}
		buf.SymBuild = Api.Connection.SymBuild;
		int num = buf.Int();
		bool flag = false;
		if (num > 0)
		{
			symbols.BeginWrite();
		}
		try
		{
			for (int i = 0; i < num; i++)
			{
				SymbolConfig symbolConfig = buf.Struct<SymbolConfig>();
				SymbolInfo symbolInfo = UDT.ReadStruct<SymbolInfo>(buf);
				SymGroup symGroup = UDT.ReadStruct<SymGroup>(buf);
				SymbolSessions symbolSessions = AccountLoader.LoadSessions(buf);
				SymTicks ticks = UDT.ReadStruct<SymTicks>(buf);
				switch (symbolConfig.Action)
				{
				case UpdateAction.Add:
				case UpdateAction.Update:
				{
					if (symbolConfig.Action == UpdateAction.Add)
					{
						flag = true;
					}
					if (symbols.Infos.TryGetValue(symbolInfo.Currency, out var value4))
					{
						if (value4.Id != symbolInfo.Id)
						{
							RemoveById(symbols, value4.Id, symbolInfo.Currency);
						}
					}
					else
					{
						flag = true;
					}
					symbols.Infos[symbolInfo.Currency] = symbolInfo;
					if (!symbols.InfosById.TryGetValue(symbolInfo.Id, out var value5) || value5.Currency == symbolInfo.Currency)
					{
						symbols.InfosById[symbolInfo.Id] = symbolInfo;
					}
					symbols.Groups[symbolInfo.Currency] = symGroup;
					symbols.Sessions[symbolInfo.Currency] = symbolSessions;
					break;
				}
				case UpdateAction.Delete:
				{
					if (symbols.Infos.TryRemove(symbolInfo.Currency, out var value))
					{
						flag = true;
						RemoveById(symbols, value.Id, symbolInfo.Currency);
					}
					RemoveById(symbols, symbolInfo.Id, symbolInfo.Currency);
					symbols.Groups.TryRemove(symbolInfo.Currency, out var _);
					symbols.Sessions.TryRemove(symbolInfo.Currency, out var _);
					break;
				}
				}
				symbols.InvalidateGroupCache(symbolInfo.Currency);
				Api.ForgetTickValues(symbolInfo.Currency);
				Api.OnSymbolUpdateCall(new SymbolUpdate(symbolInfo.Currency, symGroup, symbolSessions, symbolConfig.Action)
				{
					Ticks = ticks
				});
			}
		}
		finally
		{
			if (num > 0)
			{
				symbols.EndWrite();
			}
		}
		if (num > 0)
		{
			Symbols.AddInstance(Api.ClusterSummary?.ServerName, symbols);
		}
		if (flag)
		{
			Api.Subscriber.ResubscribeAll();
		}
		if (num > 0)
		{
			Api.OnSymbolsUpdateCall();
		}
	}

	private static void RemoveById(Symbols symbols, int id, string currency)
	{
		if (symbols.InfosById.TryGetValue(id, out var value) && value.Currency == currency)
		{
			symbols.InfosById.TryRemove(id, out var _);
		}
	}
}
