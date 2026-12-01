using System;

namespace mtapi.mt5;

internal class SpreadData : FromBufReader
{
	private int s0;

	private int s4;

	public string Currency;

	private long s48;

	private long s50;

	private double s58;

	private byte[] s60;

	internal override object ReadFromBuf(InBuf buf)
	{
		int num = buf.CurrentIndex + 128;
		SpreadData spreadData = new SpreadData();
		spreadData.s0 = BitConverter.ToInt32(buf.Bytes(4), 0);
		spreadData.s4 = BitConverter.ToInt32(buf.Bytes(4), 0);
		spreadData.Currency = FromBufReader.GetString(buf.Bytes(64));
		spreadData.s48 = BitConverter.ToInt64(buf.Bytes(8), 0);
		spreadData.s50 = BitConverter.ToInt64(buf.Bytes(8), 0);
		spreadData.s58 = BitConverter.ToDouble(buf.Bytes(8), 0);
		spreadData.s60 = new byte[32];
		for (int i = 0; i < 32; i++)
		{
			spreadData.s60[i] = buf.Byte();
		}
		if (buf.CurrentIndex != num)
		{
			throw new Exception("Wrong reading from buffer(buf.CurrentIndex != endInd): " + buf.CurrentIndex + " != " + num);
		}
		return spreadData;
	}
}
