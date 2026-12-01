using System;

namespace mtapi.mt5;

public class ServerRec : FromBufReader
{
	public string ServerName;

	public string CompanyName;

	private int s180;

	private int SymBuild;

	public int DST;

	public int TimeZone;

	private int Demo;

	private byte[] s194;

	internal override object ReadFromBuf(InBuf buf)
	{
		int num = buf.CurrentIndex + 532;
		ServerRec serverRec = new ServerRec();
		serverRec.ServerName = FromBufReader.GetString(buf.Bytes(128));
		serverRec.CompanyName = FromBufReader.GetString(buf.Bytes(256));
		serverRec.s180 = BitConverter.ToInt32(buf.Bytes(4), 0);
		serverRec.SymBuild = BitConverter.ToInt32(buf.Bytes(4), 0);
		serverRec.DST = BitConverter.ToInt32(buf.Bytes(4), 0);
		serverRec.TimeZone = BitConverter.ToInt32(buf.Bytes(4), 0);
		serverRec.Demo = BitConverter.ToInt32(buf.Bytes(4), 0);
		serverRec.s194 = new byte[128];
		for (int i = 0; i < 128; i++)
		{
			serverRec.s194[i] = buf.Byte();
		}
		if (buf.CurrentIndex != num)
		{
			throw new Exception("Wrong reading from buffer(buf.CurrentIndex != endInd): " + buf.CurrentIndex + " != " + num);
		}
		return serverRec;
	}
}
