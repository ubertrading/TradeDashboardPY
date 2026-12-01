using System;

namespace mtapi.mt5;

internal class SymTicks : FromBufReader
{
	private long s0;

	private long s8;

	private int s10;

	private int s14;

	private int s18;

	private int s1C;

	private long s20;

	private int s28;

	private int s2C;

	private int s30;

	private int s34;

	private int s38;

	private int s3C;

	private int s40;

	private int s44;

	private int s48;

	private int s4C;

	internal override object ReadFromBuf(InBuf buf)
	{
		int num = buf.CurrentIndex + 80;
		SymTicks symTicks = new SymTicks();
		symTicks.s0 = BitConverter.ToInt64(buf.Bytes(8), 0);
		symTicks.s8 = BitConverter.ToInt64(buf.Bytes(8), 0);
		symTicks.s10 = BitConverter.ToInt32(buf.Bytes(4), 0);
		symTicks.s14 = BitConverter.ToInt32(buf.Bytes(4), 0);
		symTicks.s18 = BitConverter.ToInt32(buf.Bytes(4), 0);
		symTicks.s1C = BitConverter.ToInt32(buf.Bytes(4), 0);
		symTicks.s20 = BitConverter.ToInt64(buf.Bytes(8), 0);
		symTicks.s28 = BitConverter.ToInt32(buf.Bytes(4), 0);
		symTicks.s2C = BitConverter.ToInt32(buf.Bytes(4), 0);
		symTicks.s30 = BitConverter.ToInt32(buf.Bytes(4), 0);
		symTicks.s34 = BitConverter.ToInt32(buf.Bytes(4), 0);
		symTicks.s38 = BitConverter.ToInt32(buf.Bytes(4), 0);
		symTicks.s3C = BitConverter.ToInt32(buf.Bytes(4), 0);
		symTicks.s40 = BitConverter.ToInt32(buf.Bytes(4), 0);
		symTicks.s44 = BitConverter.ToInt32(buf.Bytes(4), 0);
		symTicks.s48 = BitConverter.ToInt32(buf.Bytes(4), 0);
		symTicks.s4C = BitConverter.ToInt32(buf.Bytes(4), 0);
		if (buf.CurrentIndex != num)
		{
			throw new Exception("Wrong reading from buffer(buf.CurrentIndex != endInd): " + buf.CurrentIndex + " != " + num);
		}
		return symTicks;
	}
}
