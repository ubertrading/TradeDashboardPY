using System;

namespace mtapi.mt5;

public class AccessRecEx : FromBufReader, ToBufWriter
{
	public string ServerName => s0;

	internal static readonly int Size = 3160;

	private string s0;

	private string s80;

	private string s100;

	private string s200;

	private byte[] s240 = new byte[24];

	private string s258;

	private string s358;

	private byte[] sB58 = new byte[256];

	internal override object ReadFromBuf(InBuf buf)
	{
		int num = buf.CurrentIndex + 3160;
		AccessRecEx accessRecEx = new AccessRecEx();
		accessRecEx.s0 = FromBufReader.GetString(buf.Bytes(128));
		accessRecEx.s80 = FromBufReader.GetString(buf.Bytes(128));
		accessRecEx.s100 = FromBufReader.GetString(buf.Bytes(256));
		accessRecEx.s200 = FromBufReader.GetString(buf.Bytes(64));
		accessRecEx.s240 = new byte[24];
		for (int i = 0; i < 24; i++)
		{
			accessRecEx.s240[i] = buf.Byte();
		}
		accessRecEx.s258 = FromBufReader.GetString(buf.Bytes(256));
		accessRecEx.s358 = FromBufReader.GetString(buf.Bytes(2048));
		accessRecEx.sB58 = new byte[256];
		for (int j = 0; j < 256; j++)
		{
			accessRecEx.sB58[j] = buf.Byte();
		}
		if (buf.CurrentIndex != num)
		{
			throw new Exception("Wrong reading from buffer(buf.CurrentIndex != endInd): " + buf.CurrentIndex + " != " + num);
		}
		return accessRecEx;
	}

	public void WriteToBuf(OutBuf buf)
	{
		int count = buf.List.Count;
		buf.Add(FromBufReader.GetBytes(s0, 128));
		buf.Add(FromBufReader.GetBytes(s80, 128));
		buf.Add(FromBufReader.GetBytes(s100, 256));
		buf.Add(FromBufReader.GetBytes(s200, 64));
		buf.Add(s240);
		buf.Add(FromBufReader.GetBytes(s258, 256));
		buf.Add(FromBufReader.GetBytes(s358, 2048));
		buf.Add(sB58);
		int num = buf.List.Count - count;
		if (num != Size)
		{
			throw new Exception($"Wrong writing to buffer (Size mismatch): {num} != {Size}");
		}
	}
}
