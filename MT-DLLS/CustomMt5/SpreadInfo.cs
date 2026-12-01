using System;

namespace mtapi.mt5;

internal class SpreadInfo : FromBufReader
{
	public long Time;

	public int Id;

	private int sC;

	private double s10;

	private double s18;

	private int s20;

	private byte[] s24;

	internal override object ReadFromBuf(InBuf buf)
	{
		int num = buf.CurrentIndex + 100;
		SpreadInfo spreadInfo = new SpreadInfo();
		spreadInfo.Time = BitConverter.ToInt64(buf.Bytes(8), 0);
		spreadInfo.Id = BitConverter.ToInt32(buf.Bytes(4), 0);
		spreadInfo.sC = BitConverter.ToInt32(buf.Bytes(4), 0);
		spreadInfo.s10 = BitConverter.ToDouble(buf.Bytes(8), 0);
		spreadInfo.s18 = BitConverter.ToDouble(buf.Bytes(8), 0);
		spreadInfo.s20 = BitConverter.ToInt32(buf.Bytes(4), 0);
		spreadInfo.s24 = new byte[64];
		for (int i = 0; i < 64; i++)
		{
			spreadInfo.s24[i] = buf.Byte();
		}
		if (buf.CurrentIndex != num)
		{
			throw new Exception("Wrong reading from buffer(buf.CurrentIndex != endInd): " + buf.CurrentIndex + " != " + num);
		}
		return spreadInfo;
	}
}
