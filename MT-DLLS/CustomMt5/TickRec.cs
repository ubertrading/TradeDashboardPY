using System;

namespace mtapi.mt5;

internal class TickRec : FromBufReader
{
	public int Id;

	public long Time;

	public long TimeMs;

	public ulong UpdateMask;

	public long Bid;

	public long Ask;

	public long Last;

	public ulong Volume;

	internal long s3C;

	internal long s44;

	public short BankId;

	internal override object ReadFromBuf(InBuf buf)
	{
		int num = buf.CurrentIndex + 78;
		TickRec tickRec = new TickRec();
		tickRec.Id = BitConverter.ToInt32(buf.Bytes(4), 0);
		tickRec.Time = BitConverter.ToInt64(buf.Bytes(8), 0);
		tickRec.TimeMs = BitConverter.ToInt64(buf.Bytes(8), 0);
		tickRec.UpdateMask = BitConverter.ToUInt64(buf.Bytes(8), 0);
		tickRec.Bid = BitConverter.ToInt64(buf.Bytes(8), 0);
		tickRec.Ask = BitConverter.ToInt64(buf.Bytes(8), 0);
		tickRec.Last = BitConverter.ToInt64(buf.Bytes(8), 0);
		tickRec.Volume = BitConverter.ToUInt64(buf.Bytes(8), 0);
		tickRec.s3C = BitConverter.ToInt64(buf.Bytes(8), 0);
		tickRec.s44 = BitConverter.ToInt64(buf.Bytes(8), 0);
		tickRec.BankId = BitConverter.ToInt16(buf.Bytes(2), 0);
		if (buf.CurrentIndex != num)
		{
			throw new Exception("Wrong reading from buffer(buf.CurrentIndex != endInd): " + buf.CurrentIndex + " != " + num);
		}
		return tickRec;
	}
}
