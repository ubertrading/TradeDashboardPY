using System;

namespace mtapi.mt5;

public class Session : FromBufReader
{
	public int StartTime;

	public int EndTime;

	private int s8;

	private int sC;

	private int s10;

	private int s14;

	private int s18;

	private int s1C;

	private int s20;

	private int s24;

	internal override object ReadFromBuf(InBuf buf)
	{
		int num = buf.CurrentIndex + 40;
		Session session = new Session();
		session.StartTime = BitConverter.ToInt32(buf.Bytes(4), 0);
		session.EndTime = BitConverter.ToInt32(buf.Bytes(4), 0);
		session.s8 = BitConverter.ToInt32(buf.Bytes(4), 0);
		session.sC = BitConverter.ToInt32(buf.Bytes(4), 0);
		session.s10 = BitConverter.ToInt32(buf.Bytes(4), 0);
		session.s14 = BitConverter.ToInt32(buf.Bytes(4), 0);
		session.s18 = BitConverter.ToInt32(buf.Bytes(4), 0);
		session.s1C = BitConverter.ToInt32(buf.Bytes(4), 0);
		session.s20 = BitConverter.ToInt32(buf.Bytes(4), 0);
		session.s24 = BitConverter.ToInt32(buf.Bytes(4), 0);
		if (buf.CurrentIndex != num)
		{
			throw new Exception("Wrong reading from buffer(buf.CurrentIndex != endInd): " + buf.CurrentIndex + " != " + num);
		}
		return session;
	}
}
