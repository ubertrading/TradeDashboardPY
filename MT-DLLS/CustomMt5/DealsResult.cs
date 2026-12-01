using System;

namespace mtapi.mt5;

internal class DealsResult : FromBufReader
{
	private byte[] s0;

	private int Size = 396;

	internal override object ReadFromBuf(InBuf buf)
	{
		int num = buf.CurrentIndex + Size;
		DealsResult dealsResult = new DealsResult();
		dealsResult.s0 = new byte[Size];
		for (int i = 0; i < Size; i++)
		{
			dealsResult.s0[i] = buf.Byte();
		}
		if (buf.CurrentIndex != num)
		{
			throw new Exception("Wrong reading from buffer(buf.CurrentIndex != endInd): " + buf.CurrentIndex + " != " + num);
		}
		return dealsResult;
	}
}
