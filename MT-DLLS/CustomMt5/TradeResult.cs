using System;

namespace mtapi.mt5;

public class TradeResult : FromBufReader
{
	public Msg Status;

	public long PositionId;

	public long TicketNumber;

	public ulong Volume;

	public double OpenPrice;

	private int s0;

	private int s4;

	public double Bid;

	public double Ask;

	public double Last;

	public string Comment;

	private byte[] s84;

	internal override object ReadFromBuf(InBuf buf)
	{
		int num = buf.CurrentIndex + 260;
		TradeResult tradeResult = new TradeResult();
		tradeResult.Status = (Msg)BitConverter.ToInt32(buf.Bytes(4), 0);
		tradeResult.PositionId = BitConverter.ToInt64(buf.Bytes(8), 0);
		tradeResult.TicketNumber = BitConverter.ToInt64(buf.Bytes(8), 0);
		tradeResult.Volume = BitConverter.ToUInt64(buf.Bytes(8), 0);
		tradeResult.OpenPrice = BitConverter.ToDouble(buf.Bytes(8), 0);
		tradeResult.s0 = BitConverter.ToInt32(buf.Bytes(4), 0);
		tradeResult.s4 = BitConverter.ToInt32(buf.Bytes(4), 0);
		tradeResult.Bid = BitConverter.ToDouble(buf.Bytes(8), 0);
		tradeResult.Ask = BitConverter.ToDouble(buf.Bytes(8), 0);
		tradeResult.Last = BitConverter.ToDouble(buf.Bytes(8), 0);
		tradeResult.Comment = FromBufReader.GetString(buf.Bytes(64));
		tradeResult.s84 = new byte[128];
		for (int i = 0; i < 128; i++)
		{
			tradeResult.s84[i] = buf.Byte();
		}
		if (buf.CurrentIndex != num)
		{
			throw new Exception("Wrong reading from buffer(buf.CurrentIndex != endInd): " + buf.CurrentIndex + " != " + num);
		}
		return tradeResult;
	}
}
