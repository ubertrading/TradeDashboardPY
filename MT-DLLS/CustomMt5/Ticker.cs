using System;

namespace mtapi.mt5;

internal class Ticker : FromBufReader
{
	public string Name;

	public short BankId;

	private byte[] s42;

	internal override object ReadFromBuf(InBuf buf)
	{
		int num = buf.CurrentIndex + 90;
		Ticker ticker = new Ticker();
		ticker.Name = FromBufReader.GetString(buf.Bytes(64));
		ticker.BankId = BitConverter.ToInt16(buf.Bytes(2), 0);
		ticker.s42 = new byte[24];
		for (int i = 0; i < 24; i++)
		{
			ticker.s42[i] = buf.Byte();
		}
		if (buf.CurrentIndex != num)
		{
			throw new Exception("Wrong reading from buffer(buf.CurrentIndex != endInd): " + buf.CurrentIndex + " != " + num);
		}
		return ticker;
	}
}
