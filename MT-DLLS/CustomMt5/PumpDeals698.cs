using System;

namespace mtapi.mt5;

internal class PumpDeals698 : FromBufReader
{
	private byte[] s0;

	internal override object ReadFromBuf(InBuf buf)
	{
		int num = buf.CurrentIndex + 64;
		PumpDeals698 pumpDeals = new PumpDeals698();
		pumpDeals.s0 = new byte[64];
		for (int i = 0; i < 64; i++)
		{
			pumpDeals.s0[i] = buf.Byte();
		}
		if (buf.CurrentIndex != num)
		{
			throw new Exception("Wrong reading from buffer(buf.CurrentIndex != endInd): " + buf.CurrentIndex + " != " + num);
		}
		return pumpDeals;
	}
}
