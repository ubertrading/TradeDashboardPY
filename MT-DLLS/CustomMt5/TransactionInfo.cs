using System;

namespace mtapi.mt5;

public class TransactionInfo : FromBufReader
{
	public int UpdateId;

	public int Action;

	public long TicketNumber;

	public string Currency;

	public int Id;

	private int s54;

	public OrderType s58;

	private int s5C;

	public OrderState OrderState;

	public ExpirationType ExpirationType;

	public long ExpirationTime;

	public double OpenPrice;

	public double OrderPrice;

	public double StopLoss;

	public double TakeProfit;

	public ulong Volume;

	internal override object ReadFromBuf(InBuf buf)
	{
		int num = buf.CurrentIndex + 152;
		TransactionInfo transactionInfo = new TransactionInfo();
		transactionInfo.UpdateId = BitConverter.ToInt32(buf.Bytes(4), 0);
		transactionInfo.Action = BitConverter.ToInt32(buf.Bytes(4), 0);
		transactionInfo.TicketNumber = BitConverter.ToInt64(buf.Bytes(8), 0);
		transactionInfo.Currency = FromBufReader.GetString(buf.Bytes(64));
		transactionInfo.Id = BitConverter.ToInt32(buf.Bytes(4), 0);
		transactionInfo.s54 = BitConverter.ToInt32(buf.Bytes(4), 0);
		transactionInfo.s58 = (OrderType)BitConverter.ToInt32(buf.Bytes(4), 0);
		transactionInfo.s5C = BitConverter.ToInt32(buf.Bytes(4), 0);
		transactionInfo.OrderState = (OrderState)BitConverter.ToInt32(buf.Bytes(4), 0);
		transactionInfo.ExpirationType = (ExpirationType)BitConverter.ToInt32(buf.Bytes(4), 0);
		transactionInfo.ExpirationTime = BitConverter.ToInt64(buf.Bytes(8), 0);
		transactionInfo.OpenPrice = BitConverter.ToDouble(buf.Bytes(8), 0);
		transactionInfo.OrderPrice = BitConverter.ToDouble(buf.Bytes(8), 0);
		transactionInfo.StopLoss = BitConverter.ToDouble(buf.Bytes(8), 0);
		transactionInfo.TakeProfit = BitConverter.ToDouble(buf.Bytes(8), 0);
		transactionInfo.Volume = BitConverter.ToUInt64(buf.Bytes(8), 0);
		if (buf.CurrentIndex != num)
		{
			throw new Exception("Wrong reading from buffer(buf.CurrentIndex != endInd): " + buf.CurrentIndex + " != " + num);
		}
		return transactionInfo;
	}
}
