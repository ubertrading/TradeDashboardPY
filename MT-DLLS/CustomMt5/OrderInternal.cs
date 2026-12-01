using System;

namespace mtapi.mt5;

public class OrderInternal : FromBufReader
{
	public long TicketNumber;

	public string Id;

	public ulong Login;

	private long s50;

	public string Symbol;

	public long HistoryTime;

	public long OpenTime;

	public long ExpirationTime;

	public long ExecutionTime;

	public OrderType Type;

	public FillPolicy FillPolicy;

	public ExpirationType ExpirationType;

	private byte[] sC4;

	public PlacedType PlacedType;

	private int sD0;

	public double OpenPrice;

	public double StopLimitPrice;

	public double Price;

	public double StopLoss;

	public double TakeProfit;

	public ulong Volume;

	public ulong RequestVolume;

	public OrderState State;

	public long ExpertId;

	public long DealTicket;

	public string Comment;

	public double ContractSize;

	public int Digits;

	public int BaseDigits;

	private double s170;

	private double s178;

	private long s180;

	public double ProfitRate;

	public long OpenTimeMs;

	private byte[] s198;

	internal int s1C8;

	private byte[] s1CC;

	public long Ticket => TicketNumber;

	public DateTime ExecutionTimeAsDateTime => ConvertTo.DateTime(ExecutionTime);

	public double Lots => (double)Volume / 100000000.0;

	public double RequestLots => (double)RequestVolume / 100000000.0;

	public DateTime OpenTimeMsAsDateTime => ConvertTo.DateTimeMs(OpenTimeMs);

	public DateTime OpenTimeAsDateTime => ConvertTo.DateTimeMs(OpenTimeMs);

	internal override object ReadFromBuf(InBuf buf)
	{
		int num = buf.CurrentIndex + 636;
		OrderInternal orderInternal = new OrderInternal();
		orderInternal.TicketNumber = BitConverter.ToInt64(buf.Bytes(8), 0);
		orderInternal.Id = FromBufReader.GetString(buf.Bytes(64));
		orderInternal.Login = BitConverter.ToUInt64(buf.Bytes(8), 0);
		orderInternal.s50 = BitConverter.ToInt64(buf.Bytes(8), 0);
		orderInternal.Symbol = FromBufReader.GetString(buf.Bytes(64));
		orderInternal.HistoryTime = BitConverter.ToInt64(buf.Bytes(8), 0);
		orderInternal.OpenTime = BitConverter.ToInt64(buf.Bytes(8), 0);
		orderInternal.ExpirationTime = BitConverter.ToInt64(buf.Bytes(8), 0);
		orderInternal.ExecutionTime = BitConverter.ToInt64(buf.Bytes(8), 0);
		orderInternal.Type = (OrderType)BitConverter.ToInt32(buf.Bytes(4), 0);
		orderInternal.FillPolicy = (FillPolicy)BitConverter.ToInt32(buf.Bytes(4), 0);
		orderInternal.ExpirationType = (ExpirationType)BitConverter.ToInt32(buf.Bytes(4), 0);
		buf.Bytes(8);
		orderInternal.PlacedType = (PlacedType)BitConverter.ToInt32(buf.Bytes(4), 0);
		orderInternal.sD0 = BitConverter.ToInt32(buf.Bytes(4), 0);
		orderInternal.OpenPrice = BitConverter.ToDouble(buf.Bytes(8), 0);
		orderInternal.StopLimitPrice = BitConverter.ToDouble(buf.Bytes(8), 0);
		orderInternal.Price = BitConverter.ToDouble(buf.Bytes(8), 0);
		orderInternal.StopLoss = BitConverter.ToDouble(buf.Bytes(8), 0);
		orderInternal.TakeProfit = BitConverter.ToDouble(buf.Bytes(8), 0);
		orderInternal.Volume = BitConverter.ToUInt64(buf.Bytes(8), 0);
		orderInternal.RequestVolume = BitConverter.ToUInt64(buf.Bytes(8), 0);
		orderInternal.State = (OrderState)BitConverter.ToInt32(buf.Bytes(4), 0);
		orderInternal.ExpertId = BitConverter.ToInt64(buf.Bytes(8), 0);
		orderInternal.DealTicket = BitConverter.ToInt64(buf.Bytes(8), 0);
		orderInternal.Comment = FromBufReader.GetString(buf.Bytes(64));
		orderInternal.ContractSize = BitConverter.ToDouble(buf.Bytes(8), 0);
		orderInternal.Digits = BitConverter.ToInt32(buf.Bytes(4), 0);
		orderInternal.BaseDigits = BitConverter.ToInt32(buf.Bytes(4), 0);
		orderInternal.s170 = BitConverter.ToDouble(buf.Bytes(8), 0);
		orderInternal.s178 = BitConverter.ToDouble(buf.Bytes(8), 0);
		orderInternal.s180 = BitConverter.ToInt64(buf.Bytes(8), 0);
		orderInternal.ProfitRate = BitConverter.ToDouble(buf.Bytes(8), 0);
		orderInternal.OpenTimeMs = BitConverter.ToInt64(buf.Bytes(8), 0);
		buf.Bytes(48);
		orderInternal.s1C8 = BitConverter.ToInt32(buf.Bytes(4), 0);
		buf.Bytes(176);
		if (buf.CurrentIndex != num)
		{
			throw new Exception("Wrong reading from buffer(buf.CurrentIndex != endInd): " + buf.CurrentIndex + " != " + num);
		}
		return orderInternal;
	}

	public bool IsAssociativeDealOrder()
	{
		return IsTradeOrder() && DealTicket != 0L && (TicketNumber == 0L || DealTicket != TicketNumber);
	}

	public bool IsTradeOrder()
	{
		return Type == OrderType.Buy || Type == OrderType.Sell;
	}

	public bool IsLimitOrder()
	{
		return Type == OrderType.BuyLimit || Type == OrderType.SellLimit;
	}

	public bool IsStopOrder()
	{
		return Type == OrderType.BuyStop || Type == OrderType.SellStop;
	}

	public bool IsBuyOrder()
	{
		return Type == OrderType.Buy || Type == OrderType.BuyStop || Type == OrderType.BuyLimit || Type == OrderType.BuyStopLimit;
	}

	public bool IsStopLimitOrder()
	{
		return Type == OrderType.BuyStopLimit || Type == OrderType.SellStopLimit;
	}

	public bool AreEquals(OrderInternal other)
	{
		if (other == null)
		{
			return false;
		}
		return TicketNumber == other.TicketNumber && Id == other.Id && Login == other.Login && Symbol == other.Symbol && HistoryTime == other.HistoryTime && OpenTime == other.OpenTime && ExpirationTime == other.ExpirationTime && ExecutionTime == other.ExecutionTime && Type == other.Type && FillPolicy == other.FillPolicy && ExpirationType == other.ExpirationType && PlacedType == other.PlacedType && OpenPrice == other.OpenPrice && StopLimitPrice == other.StopLimitPrice && Price == other.Price && StopLoss == other.StopLoss && TakeProfit == other.TakeProfit && Volume == other.Volume && RequestVolume == other.RequestVolume && State == other.State && ExpertId == other.ExpertId && DealTicket == other.DealTicket && Comment == other.Comment && ContractSize == other.ContractSize && Digits == other.Digits && BaseDigits == other.BaseDigits && ProfitRate == other.ProfitRate && OpenTimeMs == other.OpenTimeMs;
	}
}
