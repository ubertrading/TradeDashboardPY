using System;

namespace mtapi.mt5;

public class AddressRecEx : FromBufReader, ToBufWriter
{
	public string Address => s4;

	internal static readonly int Size = 1284;

	private int s0;

	private string s4;

	private string s204;

	private byte[] s404 = new byte[256];

	internal override object ReadFromBuf(InBuf buf)
	{
		int num = buf.CurrentIndex + 1284;
		AddressRecEx addressRecEx = new AddressRecEx();
		addressRecEx.s0 = BitConverter.ToInt32(buf.Bytes(4), 0);
		addressRecEx.s4 = FromBufReader.GetString(buf.Bytes(512));
		addressRecEx.s204 = FromBufReader.GetString(buf.Bytes(512));
		addressRecEx.s404 = new byte[256];
		for (int i = 0; i < 256; i++)
		{
			addressRecEx.s404[i] = buf.Byte();
		}
		if (buf.CurrentIndex != num)
		{
			throw new Exception("Wrong reading from buffer(buf.CurrentIndex != endInd): " + buf.CurrentIndex + " != " + num);
		}
		return addressRecEx;
	}

	public void WriteToBuf(OutBuf buf)
	{
		int count = buf.List.Count;
		buf.Add(s0);
		buf.Add(FromBufReader.GetBytes(s4, 512));
		buf.Add(FromBufReader.GetBytes(s204, 512));
		buf.Add(s404);
		int num = buf.List.Count - count;
		if (num != Size)
		{
			throw new Exception($"Wrong writing to buffer (Size mismatch): {num} != {Size}");
		}
	}
}
