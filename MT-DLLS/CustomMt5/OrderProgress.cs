using System;

namespace mtapi.mt5;

public class OrderProgress : FromBufReader
{
	public TransactionInfo OrderUpdate;

	public TradeRequest TradeRequest;

	public TradeResult TradeResult;

	internal override object ReadFromBuf(InBuf buf)
	{
		int currentIndex = buf.CurrentIndex;
		OrderProgress result = new OrderProgress();
		if (buf.CurrentIndex != currentIndex)
		{
			throw new Exception("Wrong reading from buffer(buf.CurrentIndex != endInd): " + buf.CurrentIndex + " != " + currentIndex);
		}
		return result;
	}
}
