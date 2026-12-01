using System;

namespace mtapi.mt5;

public class ServerInfoEx : FromBufReader, ToBufWriter
{
	internal static readonly int Size = 1716;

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

	private byte[] s220 = new byte[116];

	private int s294;

	private int s298;

	private long s29C;

	private long s2A4;

	public string CompanyLink;

	private string s4AC;

	private long s6AC;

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
		CompanyLink = source.CompanyLink;
	}

	internal override object ReadFromBuf(InBuf buf)
	{
		int num = buf.CurrentIndex + 1716;
		ServerInfoEx serverInfoEx = new ServerInfoEx();
		serverInfoEx.ServerName = FromBufReader.GetString(buf.Bytes(128));
		serverInfoEx.CompanyName = FromBufReader.GetString(buf.Bytes(256));
		serverInfoEx.s180 = BitConverter.ToInt32(buf.Bytes(4), 0);
		serverInfoEx.s184 = BitConverter.ToInt32(buf.Bytes(4), 0);
		serverInfoEx.DST = BitConverter.ToInt32(buf.Bytes(4), 0);
		serverInfoEx.TimeZone = BitConverter.ToInt32(buf.Bytes(4), 0);
		serverInfoEx.s190 = BitConverter.ToInt32(buf.Bytes(4), 0);
		serverInfoEx.Address = FromBufReader.GetString(buf.Bytes(128));
		serverInfoEx.PingTime = BitConverter.ToInt32(buf.Bytes(4), 0);
		serverInfoEx.s218 = BitConverter.ToInt32(buf.Bytes(4), 0);
		serverInfoEx.s21C = BitConverter.ToInt32(buf.Bytes(4), 0);
		serverInfoEx.s220 = new byte[116];
		for (int i = 0; i < 116; i++)
		{
			serverInfoEx.s220[i] = buf.Byte();
		}
		serverInfoEx.s294 = BitConverter.ToInt32(buf.Bytes(4), 0);
		serverInfoEx.s298 = BitConverter.ToInt32(buf.Bytes(4), 0);
		serverInfoEx.s29C = BitConverter.ToInt64(buf.Bytes(8), 0);
		serverInfoEx.s2A4 = BitConverter.ToInt64(buf.Bytes(8), 0);
		serverInfoEx.CompanyLink = FromBufReader.GetString(buf.Bytes(512));
		serverInfoEx.s4AC = FromBufReader.GetString(buf.Bytes(512));
		serverInfoEx.s6AC = BitConverter.ToInt64(buf.Bytes(8), 0);
		if (buf.CurrentIndex != num)
		{
			throw new Exception("Wrong reading from buffer(buf.CurrentIndex != endInd): " + buf.CurrentIndex + " != " + num);
		}
		return serverInfoEx;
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
		buf.Add(s294);
		buf.Add(s298);
		buf.Add(s29C);
		buf.Add(s2A4);
		buf.Add(FromBufReader.GetBytes(CompanyLink, 512));
		buf.Add(FromBufReader.GetBytes(s4AC, 512));
		buf.Add(s6AC);
		int num = buf.List.Count - count;
		if (num != Size)
		{
			throw new Exception($"Wrong writing to buffer (Size mismatch): {num} != {Size}");
		}
	}
}
