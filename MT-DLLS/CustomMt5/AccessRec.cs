using System;

namespace mtapi.mt5;

public class AccessRec : FromBufReader, ToBufWriter
{
	internal static readonly int Size = 356;

	public string ServerName;

	internal byte[] s40 = new byte[128];

	internal int sC0;

	internal int sC4 = 2177;

	internal byte[] sC8 = new byte[156];

	internal override object ReadFromBuf(InBuf buf)
	{
		int num = buf.CurrentIndex + 356;
		AccessRec accessRec = new AccessRec();
		accessRec.ServerName = FromBufReader.GetString(buf.Bytes(64));
		accessRec.s40 = new byte[128];
		for (int i = 0; i < 128; i++)
		{
			accessRec.s40[i] = buf.Byte();
		}
		accessRec.sC0 = BitConverter.ToInt32(buf.Bytes(4), 0);
		accessRec.sC4 = BitConverter.ToInt32(buf.Bytes(4), 0);
		accessRec.sC8 = new byte[156];
		for (int j = 0; j < 156; j++)
		{
			accessRec.sC8[j] = buf.Byte();
		}
		if (buf.CurrentIndex != num)
		{
			throw new Exception("Wrong reading from buffer(buf.CurrentIndex != endInd): " + buf.CurrentIndex + " != " + num);
		}
		return accessRec;
	}

	public void WriteToBuf(OutBuf buf)
	{
		int count = buf.List.Count;
		buf.Add(FromBufReader.GetBytes(ServerName, 64));
		buf.Add(s40);
		buf.Add(sC0);
		buf.Add(sC4);
		buf.Add(sC8);
		int num = buf.List.Count - count;
		if (num != Size)
		{
			throw new Exception($"Wrong writing to buffer (Size mismatch): {num} != {Size}");
		}
	}
}
