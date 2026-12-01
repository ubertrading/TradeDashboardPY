using System;

namespace mtapi.mt5;

internal class PumpDeals5D8 : FromBufReader
{
	private byte[] s0;

	public double Balance;

	public double Credit;

	private byte[] s18;

	private double s20;

	private double s28;

	private byte[] s30;

	public double Blocked;

	private byte[] s6C;

	internal override object ReadFromBuf(InBuf buf)
	{
		int num = buf.CurrentIndex + 192;
		PumpDeals5D8 pumpDeals5D = new PumpDeals5D8();
		pumpDeals5D.s0 = new byte[8];
		for (int i = 0; i < 8; i++)
		{
			pumpDeals5D.s0[i] = buf.Byte();
		}
		pumpDeals5D.Balance = BitConverter.ToDouble(buf.Bytes(8), 0);
		pumpDeals5D.Credit = BitConverter.ToDouble(buf.Bytes(8), 0);
		pumpDeals5D.s18 = new byte[8];
		for (int j = 0; j < 8; j++)
		{
			pumpDeals5D.s18[j] = buf.Byte();
		}
		pumpDeals5D.s20 = BitConverter.ToDouble(buf.Bytes(8), 0);
		pumpDeals5D.s28 = BitConverter.ToDouble(buf.Bytes(8), 0);
		pumpDeals5D.s30 = new byte[52];
		for (int k = 0; k < 52; k++)
		{
			pumpDeals5D.s30[k] = buf.Byte();
		}
		pumpDeals5D.Blocked = BitConverter.ToDouble(buf.Bytes(8), 0);
		pumpDeals5D.s6C = new byte[84];
		for (int l = 0; l < 84; l++)
		{
			pumpDeals5D.s6C[l] = buf.Byte();
		}
		if (buf.CurrentIndex != num)
		{
			throw new Exception("Wrong reading from buffer(buf.CurrentIndex != endInd): " + buf.CurrentIndex + " != " + num);
		}
		return pumpDeals5D;
	}
}
