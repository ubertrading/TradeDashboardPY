using System;

namespace mtapi.mt5;

public class DealInternal : FromBufReader
{
	public long TicketNumber;

	public string Id;

	public ulong Login;

	public long HistoryTime;

	public long OrderTicket;

	private long s60;

	public long OpenTime;

	private byte[] s70;

	public string Symbol;

	public DealType Type;

	public Direction Direction;

	public double OpenPrice;

	public double Price;

	public double StopLoss;

	public double TakeProfit;

	public ulong Volume;

	public double Profit;

	public double ProfitRate;

	public double VolumeRate;

	public double Commission;

	public double Fee;

	public double Swap;

	public long ExpertId;

	public long PositionTicket;

	public string Comment;

	public double ContractSize;

	public int Digits;

	public int MoneyDigits;

	private byte[] s178;

	public double FreeProfit;

	private long s204;

	private byte[] s20C;

	public double TrailRounder;

	private byte[] s21C;

	public long OpenTimeMs;

	private byte[] s22C;

	private long s234;

	private long s23C;

	private long s244;

	private long s24C;

	private long s254;

	public PlacedType PlacedType;

	private byte[] s260;

	public DateTime OpenTimeAsDateTime => ConvertTo.DateTime(OpenTime);

	public double Lots => (double)Volume / 100000000.0;

	internal override object ReadFromBuf(InBuf buf)
	{
		int num = buf.CurrentIndex + 672;
		DealInternal dealInternal = new DealInternal();
		dealInternal.TicketNumber = BitConverter.ToInt64(buf.Bytes(8), 0);
		dealInternal.Id = FromBufReader.GetString(buf.Bytes(64));
		dealInternal.Login = BitConverter.ToUInt64(buf.Bytes(8), 0);
		dealInternal.HistoryTime = BitConverter.ToInt64(buf.Bytes(8), 0);
		dealInternal.OrderTicket = BitConverter.ToInt64(buf.Bytes(8), 0);
		dealInternal.s60 = BitConverter.ToInt64(buf.Bytes(8), 0);
		dealInternal.OpenTime = BitConverter.ToInt64(buf.Bytes(8), 0);
		buf.Bytes(8);
		dealInternal.Symbol = FromBufReader.GetString(buf.Bytes(64));
		dealInternal.Type = (DealType)BitConverter.ToInt32(buf.Bytes(4), 0);
		dealInternal.Direction = (Direction)BitConverter.ToInt32(buf.Bytes(4), 0);
		dealInternal.OpenPrice = BitConverter.ToDouble(buf.Bytes(8), 0);
		dealInternal.Price = BitConverter.ToDouble(buf.Bytes(8), 0);
		dealInternal.StopLoss = BitConverter.ToDouble(buf.Bytes(8), 0);
		dealInternal.TakeProfit = BitConverter.ToDouble(buf.Bytes(8), 0);
		dealInternal.Volume = BitConverter.ToUInt64(buf.Bytes(8), 0);
		dealInternal.Profit = BitConverter.ToDouble(buf.Bytes(8), 0);
		dealInternal.ProfitRate = BitConverter.ToDouble(buf.Bytes(8), 0);
		dealInternal.VolumeRate = BitConverter.ToDouble(buf.Bytes(8), 0);
		dealInternal.Commission = BitConverter.ToDouble(buf.Bytes(8), 0);
		dealInternal.Fee = BitConverter.ToDouble(buf.Bytes(8), 0);
		dealInternal.Swap = BitConverter.ToDouble(buf.Bytes(8), 0);
		dealInternal.ExpertId = BitConverter.ToInt64(buf.Bytes(8), 0);
		dealInternal.PositionTicket = BitConverter.ToInt64(buf.Bytes(8), 0);
		dealInternal.Comment = FromBufReader.GetString(buf.Bytes(64));
		dealInternal.ContractSize = BitConverter.ToDouble(buf.Bytes(8), 0);
		dealInternal.Digits = BitConverter.ToInt32(buf.Bytes(4), 0);
		dealInternal.MoneyDigits = BitConverter.ToInt32(buf.Bytes(4), 0);
		buf.Bytes(132);
		dealInternal.FreeProfit = BitConverter.ToDouble(buf.Bytes(8), 0);
		dealInternal.s204 = BitConverter.ToInt64(buf.Bytes(8), 0);
		buf.Bytes(8);
		dealInternal.TrailRounder = BitConverter.ToDouble(buf.Bytes(8), 0);
		buf.Bytes(8);
		dealInternal.OpenTimeMs = BitConverter.ToInt64(buf.Bytes(8), 0);
		buf.Bytes(8);
		dealInternal.s234 = BitConverter.ToInt64(buf.Bytes(8), 0);
		dealInternal.s23C = BitConverter.ToInt64(buf.Bytes(8), 0);
		dealInternal.s244 = BitConverter.ToInt64(buf.Bytes(8), 0);
		dealInternal.s24C = BitConverter.ToInt64(buf.Bytes(8), 0);
		dealInternal.s254 = BitConverter.ToInt64(buf.Bytes(8), 0);
		dealInternal.PlacedType = (PlacedType)BitConverter.ToInt32(buf.Bytes(4), 0);
		buf.Bytes(64);
		if (buf.CurrentIndex != num)
		{
			throw new Exception("Wrong reading from buffer(buf.CurrentIndex != endInd): " + buf.CurrentIndex + " != " + num);
		}
		return dealInternal;
	}

	public bool AreEquals(DealInternal other)
	{
		if (other == null)
		{
			return false;
		}
		return TicketNumber == other.TicketNumber && Id == other.Id && Login == other.Login && HistoryTime == other.HistoryTime && OrderTicket == other.OrderTicket && OpenTime == other.OpenTime && Symbol == other.Symbol && Type == other.Type && Direction == other.Direction && OpenPrice == other.OpenPrice && Price == other.Price && StopLoss == other.StopLoss && TakeProfit == other.TakeProfit && Volume == other.Volume && Profit == other.Profit && ProfitRate == other.ProfitRate && VolumeRate == other.VolumeRate && Commission == other.Commission && Fee == other.Fee && Swap == other.Swap && ExpertId == other.ExpertId && PositionTicket == other.PositionTicket && Comment == other.Comment && ContractSize == other.ContractSize && Digits == other.Digits && MoneyDigits == other.MoneyDigits && FreeProfit == other.FreeProfit && TrailRounder == other.TrailRounder && OpenTimeMs == other.OpenTimeMs;
	}
}
