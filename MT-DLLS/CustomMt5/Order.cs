using System;
using System.Collections.Generic;
using System.Linq;

namespace mtapi.mt5;

public class Order
{
	public long Ticket;

	public double Profit;

	internal double CloseProfit;

	public double Swap;

	public double Commission;

	public double Fee;

	public double ClosePrice;

	public DateTime CloseTime;

	public double CloseLots;

	public string CloseComment;

	public double OpenPrice;

	public DateTime OpenTime;

	public double Lots;

	public double ContractSize;

	public long ExpertId;

	public PlacedType PlacedType;

	public OrderType OrderType;

	public DealType DealType;

	public string Symbol;

	public string Comment;

	public OrderState State;

	public double StopLoss;

	public double TakeProfit;

	public int RequestId;

	public int Digits;

	public double ProfitRate;

	public double StopLimitPrice;

	public DealInternal DealInternalIn;

	public DealInternal DealInternalOut;

	public OrderInternal OrderInternal;

	internal MT5API Api;

	public DealInternal[] PartialCloseDeals = new DealInternal[0];

	public DealInternal[] PartialFillDeals = new DealInternal[0];

	public ulong CloseVolume => (ulong)Math.Round(CloseLots * 100000000.0, 0);

	public ulong Volume => (ulong)Math.Round(Lots * 100000000.0, 0);

	public ExpirationType ExpirationType => (OrderInternal != null) ? OrderInternal.ExpirationType : ExpirationType.GTC;

	public DateTime ExpirationTime => (OrderInternal == null) ? default(DateTime) : ConvertTo.DateTime(OrderInternal.ExpirationTime);

	public FillPolicy FillPolicy => (OrderInternal != null) ? OrderInternal.FillPolicy : FillPolicy.FillOrKill;

	public long OpenTimestampUTC => ConvertTo.LongMs(OpenTime) - Api.ServerTimeZoneInMinutes * 60000;

	public long CloseTimestampUTC => ConvertTo.LongMs(CloseTime) - Api.ServerTimeZoneInMinutes * 60000;

	public Order()
	{
	}

	public Order Clone()
	{
		Order order = new Order();
		order.Update(this);
		return order;
	}

	internal void UpdateNetting(Order update, long ticket)
	{
		Api = update.Api;
		if (OrderType == OrderType.Sell)
		{
			Lots = 0.0 - Lots;
		}
		if (update.OrderType == OrderType.Buy)
		{
			Lots += update.Lots;
		}
		else
		{
			Lots -= update.Lots;
		}
		if (Lots < 0.0)
		{
			Lots = 0.0 - Lots;
			OrderType = OrderType.Sell;
			DealType = DealType.DealSell;
		}
		else
		{
			OrderType = OrderType.Buy;
			DealType = DealType.DealBuy;
		}
		Lots = Math.Round(Lots, 8);
		Ticket = ticket;
		StopLimitPrice = update.StopLimitPrice;
		Profit = update.Profit;
		Swap = update.Swap;
		Commission = update.Commission;
		Fee = update.Fee;
		ClosePrice = update.ClosePrice;
		CloseTime = update.CloseTime;
		CloseLots = update.CloseLots;
		OpenPrice = update.OpenPrice;
		OpenTime = update.OpenTime;
		ContractSize = update.ContractSize;
		if (update.ExpertId != 0)
		{
			ExpertId = update.ExpertId;
		}
		PlacedType = update.PlacedType;
		OrderType = update.OrderType;
		Symbol = update.Symbol;
		Comment = update.Comment;
		State = update.State;
		StopLoss = update.StopLoss;
		TakeProfit = update.TakeProfit;
		if (update.RequestId != 0)
		{
			RequestId = update.RequestId;
		}
		Digits = update.Digits;
		ProfitRate = update.ProfitRate;
		DealInternalIn = update.DealInternalIn;
		DealInternalOut = update.DealInternalOut;
		OrderInternal = update.OrderInternal;
	}

	internal bool Update(Order order)
	{
		bool flag = false;
		flag |= !object.Equals(Api, order.Api);
		Api = order.Api;
		flag |= Ticket != order.Ticket;
		Ticket = order.Ticket;
		flag |= StopLimitPrice != order.StopLimitPrice;
		StopLimitPrice = order.StopLimitPrice;
		flag |= Profit != order.Profit;
		Profit = order.Profit;
		flag |= Swap != order.Swap;
		Swap = order.Swap;
		flag |= Commission != order.Commission;
		Commission = order.Commission;
		flag |= Fee != order.Fee;
		Fee = order.Fee;
		if (order.ClosePrice != 0.0)
		{
			ClosePrice = order.ClosePrice;
		}
		flag |= CloseTime != order.CloseTime;
		CloseTime = order.CloseTime;
		flag |= CloseLots != order.CloseLots;
		CloseLots = order.CloseLots;
		flag |= OpenPrice != order.OpenPrice;
		OpenPrice = order.OpenPrice;
		flag |= OpenTime != order.OpenTime;
		OpenTime = order.OpenTime;
		flag |= ContractSize != order.ContractSize;
		ContractSize = order.ContractSize;
		if (order.ExpertId != 0)
		{
			flag |= ExpertId != order.ExpertId;
			ExpertId = order.ExpertId;
		}
		flag |= PlacedType != order.PlacedType;
		PlacedType = order.PlacedType;
		flag |= OrderType != order.OrderType;
		OrderType = order.OrderType;
		flag |= DealType != order.DealType;
		DealType = order.DealType;
		flag |= Symbol != order.Symbol;
		Symbol = order.Symbol;
		flag |= Comment != order.Comment;
		Comment = order.Comment;
		flag |= State != order.State;
		State = order.State;
		flag |= StopLoss != order.StopLoss;
		StopLoss = order.StopLoss;
		flag |= TakeProfit != order.TakeProfit;
		TakeProfit = order.TakeProfit;
		if (order.RequestId != 0)
		{
			flag |= RequestId != order.RequestId;
			RequestId = order.RequestId;
		}
		flag |= Digits != order.Digits;
		Digits = order.Digits;
		flag |= ProfitRate != order.ProfitRate;
		ProfitRate = order.ProfitRate;
		if (DealInternalIn == null)
		{
			if (order.DealInternalIn != null)
			{
				flag = true;
			}
			DealInternalIn = order.DealInternalIn;
			flag |= Lots != order.Lots;
			Lots = order.Lots;
		}
		else if (!DealInternalIn.AreEquals(order.DealInternalIn))
		{
			flag = true;
			List<DealInternal> list = PartialFillDeals.ToList();
			list.Add(order.DealInternalIn);
			PartialFillDeals = list.ToArray();
			Lots = order.Lots;
		}
		if (DealInternalOut == null)
		{
			if (order.DealInternalOut != null)
			{
				flag = true;
			}
		}
		else
		{
			flag |= !DealInternalOut.AreEquals(order.DealInternalOut);
		}
		DealInternalOut = order.DealInternalOut;
		if (OrderInternal == null)
		{
			if (order.OrderInternal != null)
			{
				flag = true;
			}
		}
		else
		{
			flag |= !OrderInternal.AreEquals(order.OrderInternal);
		}
		OrderInternal = order.OrderInternal;
		return flag;
	}

	internal void Update(DealInternal item)
	{
		if (item.Direction == Direction.In)
		{
			DealInternalIn = item;
			OpenTime = ConvertTo.DateTimeMs(item.OpenTimeMs);
			OpenPrice = item.OpenPrice;
			Lots = item.Lots;
			ContractSize = item.ContractSize;
			PlacedType = item.PlacedType;
			Ticket = item.PositionTicket;
			DealType = item.Type;
			if (DealType == DealType.DealSell)
			{
				OrderType = OrderType.Sell;
			}
			ExpertId = item.ExpertId;
			Symbol = item.Symbol;
			Commission += item.Commission;
			Swap += item.Swap;
			Fee += item.Fee;
			Comment = item.Comment;
			StopLoss = item.StopLoss;
			TakeProfit = item.TakeProfit;
			Digits = item.Digits;
			ProfitRate = item.ProfitRate;
		}
		else if (item.Direction == Direction.Out || item.Direction == Direction.OutBy)
		{
			DealInternalOut = item;
			CloseTime = ConvertTo.DateTimeMs(item.OpenTimeMs);
			ClosePrice = item.OpenPrice;
			CloseLots += item.Lots;
			CloseProfit += item.Profit;
			Commission += item.Commission;
			Swap += item.Swap;
			Fee += item.Fee;
			CloseComment = item.Comment;
			Digits = item.Digits;
			ProfitRate = item.ProfitRate;
		}
	}

	internal Order(DealInternal[] deals, int requestId, MT5API api)
	{
		Api = api;
		RequestId = requestId;
		foreach (DealInternal dealInternal in deals)
		{
			if (dealInternal.Direction == Direction.In || dealInternal.Direction == Direction.InOut)
			{
				DealInternalIn = dealInternal;
				OpenTime = ConvertTo.DateTimeMs(dealInternal.OpenTimeMs);
				OpenPrice = dealInternal.OpenPrice;
				Lots = dealInternal.Lots;
				ContractSize = dealInternal.ContractSize;
				PlacedType = dealInternal.PlacedType;
				if (dealInternal.Direction == Direction.InOut)
				{
					Ticket = dealInternal.OrderTicket;
				}
				else
				{
					Ticket = dealInternal.PositionTicket;
				}
				if (Ticket == 0)
				{
					Ticket = dealInternal.TicketNumber;
				}
				DealType = dealInternal.Type;
				if (DealType == DealType.DealSell)
				{
					OrderType = OrderType.Sell;
				}
				ExpertId = dealInternal.ExpertId;
				Symbol = dealInternal.Symbol;
				Commission += dealInternal.Commission;
				Swap += dealInternal.Swap;
				Fee += dealInternal.Fee;
				Comment = dealInternal.Comment;
				StopLoss = dealInternal.StopLoss;
				TakeProfit = dealInternal.TakeProfit;
				Digits = dealInternal.Digits;
				ProfitRate = dealInternal.ProfitRate;
			}
			else if (dealInternal.Direction == Direction.Out || dealInternal.Direction == Direction.OutBy)
			{
				DealInternalOut = dealInternal;
				CloseTime = ConvertTo.DateTimeMs(dealInternal.OpenTimeMs);
				ClosePrice = dealInternal.OpenPrice;
				CloseLots = dealInternal.Lots;
				CloseProfit += dealInternal.Profit;
				Commission += dealInternal.Commission;
				Fee += dealInternal.Fee;
				CloseComment = dealInternal.Comment;
				Digits = dealInternal.Digits;
				ProfitRate = dealInternal.ProfitRate;
				Profit += dealInternal.Profit;
				if (Ticket == 0)
				{
					Ticket = dealInternal.OrderTicket;
				}
			}
		}
	}

	internal void UpdateOnStop(DealInternal item, bool unusual = false)
	{
		DealInternalOut = item;
		CloseTime = ConvertTo.DateTimeMs(item.OpenTimeMs);
		if (unusual)
		{
			ClosePrice = item.Price;
		}
		else
		{
			ClosePrice = item.OpenPrice;
		}
		CloseLots = item.Lots;
		Commission = item.Commission;
		Swap = item.Swap;
		Fee = item.Fee;
		Profit = item.Profit;
		Digits = item.Digits;
		ProfitRate = item.ProfitRate;
	}

	internal Order(DealInternal[] deals, MT5API api)
	{
		Api = api;
		DealInternal[] array = deals.OrderBy((DealInternal d) => d.OpenTime).ToArray();
		DealInternal[] array2 = array;
		foreach (DealInternal dealInternal in array2)
		{
			if (dealInternal.Direction == Direction.In)
			{
				if (DealInternalIn == null)
				{
					DealInternalIn = dealInternal;
					OpenTime = ConvertTo.DateTimeMs(dealInternal.OpenTimeMs);
					OpenPrice = dealInternal.OpenPrice;
					Lots = dealInternal.Lots;
					ContractSize = dealInternal.ContractSize;
					PlacedType = dealInternal.PlacedType;
					if (dealInternal.PositionTicket != 0)
					{
						Ticket = dealInternal.PositionTicket;
					}
					DealType = dealInternal.Type;
					if (DealType == DealType.DealSell)
					{
						OrderType = OrderType.Sell;
					}
					ExpertId = dealInternal.ExpertId;
					Symbol = dealInternal.Symbol;
					Commission += dealInternal.Commission;
					Swap += dealInternal.Swap;
					Fee += dealInternal.Fee;
					StopLoss = dealInternal.StopLoss;
					TakeProfit = dealInternal.TakeProfit;
					Digits = dealInternal.Digits;
					ProfitRate = dealInternal.ProfitRate;
					Comment = dealInternal.Comment;
				}
				else
				{
					List<DealInternal> list = PartialFillDeals.ToList();
					list.Add(dealInternal);
					PartialFillDeals = list.ToArray();
					Lots += dealInternal.Lots;
					if (Ticket == 0L && dealInternal.PositionTicket != 0)
					{
						Ticket = dealInternal.PositionTicket;
					}
					Commission += dealInternal.Commission;
					Swap += dealInternal.Swap;
					Fee += dealInternal.Fee;
				}
			}
			if (dealInternal.Direction == Direction.Out || dealInternal.Direction == Direction.OutBy)
			{
				DealInternalOut = dealInternal;
				CloseTime = ConvertTo.DateTimeMs(dealInternal.OpenTimeMs);
				ClosePrice = (ClosePrice * CloseLots + dealInternal.OpenPrice * dealInternal.Lots) / (CloseLots + dealInternal.Lots);
				CloseLots += dealInternal.Lots;
				CloseComment = dealInternal.Comment;
				Commission += dealInternal.Commission;
				Swap += dealInternal.Swap;
				Fee += dealInternal.Fee;
				Profit += dealInternal.Profit;
				Digits = dealInternal.Digits;
				ProfitRate = dealInternal.ProfitRate;
				StopLoss = dealInternal.StopLoss;
				TakeProfit = dealInternal.TakeProfit;
				if (dealInternal.PositionTicket != 0)
				{
					Ticket = dealInternal.PositionTicket;
				}
			}
		}
		double num = 0.0;
		double num2 = 0.0;
		foreach (DealInternal dealInternal2 in deals)
		{
			if (dealInternal2.Direction == Direction.In)
			{
				num += dealInternal2.Lots;
				num2 += dealInternal2.OpenPrice * dealInternal2.Lots;
			}
		}
		OpenPrice = ((num > 0.0) ? (num2 / num) : 0.0);
		PartialCloseDeals = GetPartialCloseDeals(deals);
	}

	public DealInternal[] GetPartialCloseDeals(DealInternal[] deals)
	{
		List<DealInternal> list = new List<DealInternal>();
		foreach (DealInternal dealInternal in deals)
		{
			if (dealInternal.Direction != 0 && dealInternal.Type != DealType.Balance)
			{
				list.Add(dealInternal);
			}
		}
		if (list.Count > 0 && Lots == CloseLots)
		{
			list.Sort((DealInternal x, DealInternal y) => x.OpenTime.CompareTo(y.OpenTime));
			list.RemoveAt(list.Count - 1);
		}
		return list.ToArray();
	}

	public static DealInternal[] SortAndTrimDealsNotClosed(DealInternal[] deals)
	{
		if (deals == null || deals.Length <= 1)
		{
			return Array.Empty<DealInternal>();
		}
		Array.Sort(deals, (DealInternal x, DealInternal y) => x.OpenTime.CompareTo(y.OpenTime));
		return deals.Skip(1).Take(deals.Length - 1).ToArray();
	}

	internal Order(DealInternal item, MT5API api)
	{
		Api = api;
		DealInternalIn = item;
		OpenTime = ConvertTo.DateTimeMs(item.OpenTimeMs);
		OpenPrice = item.OpenPrice;
		Lots = item.Lots;
		ContractSize = item.ContractSize;
		PlacedType = item.PlacedType;
		Ticket = item.PositionTicket;
		if (Ticket == 0)
		{
			Ticket = item.TicketNumber;
		}
		DealType = item.Type;
		if (DealType == DealType.DealBuy)
		{
			OrderType = OrderType.Buy;
		}
		if (DealType == DealType.DealSell)
		{
			OrderType = OrderType.Sell;
		}
		if (DealType == DealType.Balance)
		{
			OrderType = OrderType.Balance;
			CloseTime = OpenTime;
		}
		if (DealType == DealType.Credit)
		{
			OrderType = OrderType.Credit;
			CloseTime = OpenTime;
		}
		ExpertId = item.ExpertId;
		Symbol = item.Symbol;
		Commission = item.Commission;
		Swap = item.Swap;
		Fee = item.Fee;
		Comment = item.Comment;
		Profit = item.Profit;
		StopLoss = item.StopLoss;
		TakeProfit = item.TakeProfit;
		State = OrderState.Filled;
		Digits = item.Digits;
		ProfitRate = item.ProfitRate;
	}

	internal Order(OrderInternal item, MT5API api)
	{
		Api = api;
		OrderInternal = item;
		StopLimitPrice = item.StopLimitPrice;
		OpenTime = ConvertTo.DateTimeMs(item.OpenTimeMs);
		if (item.ExecutionTime != 0)
		{
			CloseTime = item.ExecutionTimeAsDateTime;
		}
		OpenPrice = item.OpenPrice;
		Lots = item.Lots;
		ContractSize = item.ContractSize;
		PlacedType = item.PlacedType;
		Ticket = item.TicketNumber;
		OrderType = item.Type;
		ExpertId = item.ExpertId;
		Symbol = item.Symbol;
		Comment = item.Comment;
		State = item.State;
		StopLoss = item.StopLoss;
		TakeProfit = item.TakeProfit;
		Digits = item.Digits;
		ProfitRate = item.ProfitRate;
	}

	public Order(OrderProgress progr, DateTime serverTime, MT5API api)
	{
		Api = api;
		OpenTime = serverTime;
		OpenPrice = progr.TradeResult.OpenPrice;
		Lots = (double)progr.TradeResult.Volume / 100000000.0;
		PlacedType = progr.TradeRequest.PlacedType;
		Ticket = progr.TradeResult.TicketNumber;
		OrderType = progr.TradeRequest.OrderType;
		if (progr.TradeRequest.OrderType.ToString().StartsWith("Buy"))
		{
			DealType = DealType.DealBuy;
		}
		if (progr.TradeRequest.OrderType.ToString().StartsWith("Sell"))
		{
			DealType = DealType.DealSell;
		}
		ExpertId = progr.TradeRequest.ExpertId;
		Symbol = progr.TradeRequest.Currency;
		Comment = progr.TradeResult.Comment;
		StopLoss = progr.TradeRequest.StopLoss;
		TakeProfit = progr.TradeRequest.TakeProfit;
		State = OrderState.Filled;
		RequestId = progr.TradeRequest.RequestId;
		Digits = progr.TradeRequest.Digits;
	}

	public Order(OrderProgress progr, DateTime serverTime, Order order, MT5API api)
	{
		Api = api;
		CloseTime = serverTime;
		ClosePrice = progr.TradeResult.OpenPrice;
		CloseLots = (double)progr.TradeResult.Volume / 100000000.0;
		Ticket = progr.TradeResult.TicketNumber;
		Symbol = progr.TradeRequest.Currency;
		Comment = progr.TradeResult.Comment;
		State = OrderState.Filled;
		RequestId = progr.TradeRequest.RequestId;
		Digits = progr.TradeRequest.Digits;
		if (order != null)
		{
			OrderInternal = order.OrderInternal;
			DealInternalIn = order.DealInternalIn;
			DealInternalOut = order.DealInternalOut;
			OrderType = order.OrderType;
			DealType = order.DealType;
			ExpertId = order.ExpertId;
			Commission = order.Commission;
			Swap = order.Swap;
			Fee = order.Fee;
			OpenTime = order.OpenTime;
			Lots = order.Lots;
			TakeProfit = order.TakeProfit;
			StopLoss = order.StopLoss;
			PlacedType = order.PlacedType;
			ProfitRate = order.ProfitRate;
		}
	}
}
