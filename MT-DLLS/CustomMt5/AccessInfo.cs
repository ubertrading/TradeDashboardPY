using System;

namespace mtapi.mt5;

public class AccessInfo : FromBufReader
{
	public string ServerName;

	private byte[] s40;

	private int s64;

	private int s68;

	private byte[] s6C;

	internal override object ReadFromBuf(InBuf buf)
	{
		int num = buf.CurrentIndex + 268;
		AccessInfo accessInfo = new AccessInfo();
		accessInfo.ServerName = FromBufReader.GetString(buf.Bytes(64));
		accessInfo.s40 = new byte[36];
		for (int i = 0; i < 36; i++)
		{
			accessInfo.s40[i] = buf.Byte();
		}
		accessInfo.s64 = BitConverter.ToInt32(buf.Bytes(4), 0);
		accessInfo.s68 = BitConverter.ToInt32(buf.Bytes(4), 0);
		accessInfo.s6C = new byte[160];
		for (int j = 0; j < 160; j++)
		{
			accessInfo.s6C[j] = buf.Byte();
		}
		if (buf.CurrentIndex != num)
		{
			throw new Exception("Wrong reading from buffer(buf.CurrentIndex != endInd): " + buf.CurrentIndex + " != " + num);
		}
		return accessInfo;
	}
}
