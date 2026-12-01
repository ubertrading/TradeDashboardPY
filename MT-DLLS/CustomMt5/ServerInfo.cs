using System;

namespace mtapi.mt5;

public class ServerInfo : FromBufReader, ToBufWriter
{
	internal static readonly int Size = 660;

	public string ServerName;

	public string CompanyName;

	private int s180;

	private int s184;

	public int DST;

	public int TimeZone;

	private int s190;

	public string Address;

	public int PingTime;

	private int s218;

	private int s21C;

	private byte[] s220;

	public void Set(ServerInfoEx source)
	{
		if (source == null)
		{
			throw new ArgumentNullException("source");
		}
		ServerName = source.ServerName;
		CompanyName = source.CompanyName;
		DST = source.DST;
		TimeZone = source.TimeZone;
		Address = source.Address;
		PingTime = source.PingTime;
	}

	internal override object ReadFromBuf(InBuf buf)
	{
		int num = buf.CurrentIndex + Size;
		ServerInfo serverInfo = new ServerInfo();
		serverInfo.ServerName = FromBufReader.GetString(buf.Bytes(128));
		serverInfo.CompanyName = FromBufReader.GetString(buf.Bytes(256));
		serverInfo.s180 = BitConverter.ToInt32(buf.Bytes(4), 0);
		serverInfo.s184 = BitConverter.ToInt32(buf.Bytes(4), 0);
		serverInfo.DST = BitConverter.ToInt32(buf.Bytes(4), 0);
		serverInfo.TimeZone = BitConverter.ToInt32(buf.Bytes(4), 0);
		serverInfo.s190 = BitConverter.ToInt32(buf.Bytes(4), 0);
		serverInfo.Address = FromBufReader.GetString(buf.Bytes(128));
		serverInfo.PingTime = BitConverter.ToInt32(buf.Bytes(4), 0);
		serverInfo.s218 = BitConverter.ToInt32(buf.Bytes(4), 0);
		serverInfo.s21C = BitConverter.ToInt32(buf.Bytes(4), 0);
		serverInfo.s220 = new byte[116];
		for (int i = 0; i < 116; i++)
		{
			serverInfo.s220[i] = buf.Byte();
		}
		if (buf.CurrentIndex != num)
		{
			throw new Exception("Wrong reading from buffer(buf.CurrentIndex != endInd): " + buf.CurrentIndex + " != " + num);
		}
		return serverInfo;
	}

	public void WriteToBuf(OutBuf buf)
	{
		int count = buf.List.Count;
		buf.Add(FromBufReader.GetBytes(ServerName, 128));
		buf.Add(FromBufReader.GetBytes(CompanyName, 256));
		buf.Add(s180);
		buf.Add(s184);
		buf.Add(DST);
		buf.Add(TimeZone);
		buf.Add(s190);
		buf.Add(FromBufReader.GetBytes(Address, 128));
		buf.Add(PingTime);
		buf.Add(s218);
		buf.Add(s21C);
		buf.Add(s220);
		int num = buf.List.Count - count;
		if (num != Size)
		{
			throw new Exception($"Wrong writing to buffer (Size mismatch): {num} != {Size}");
		}
	}
}
