using System;

namespace mtapi.mt5;

internal class HistHeader : FromBufReader
{
	public short HdrSize;

	public string Currency;

	public short s42;

	public short Date;

	public short s46;

	public int DataSize;

	public int InflateSize;

	public int BitSize;

	public int NumberBars;

	public byte AlignBit;

	public int Time;

	public short Digits;

	public short Flags;

	public uint LimitPoints;

	public int Spread;

	public float fSwapLong;

	public float fSwapShort;

	private long s71;

	private long s79;

	internal override object ReadFromBuf(InBuf buf)
	{
		int num = buf.CurrentIndex + 129;
		HistHeader histHeader = new HistHeader();
		histHeader.HdrSize = BitConverter.ToInt16(buf.Bytes(2), 0);
		histHeader.Currency = FromBufReader.GetString(buf.Bytes(64));
		histHeader.s42 = BitConverter.ToInt16(buf.Bytes(2), 0);
		histHeader.Date = BitConverter.ToInt16(buf.Bytes(2), 0);
		histHeader.s46 = BitConverter.ToInt16(buf.Bytes(2), 0);
		histHeader.DataSize = BitConverter.ToInt32(buf.Bytes(4), 0);
		histHeader.InflateSize = BitConverter.ToInt32(buf.Bytes(4), 0);
		histHeader.BitSize = BitConverter.ToInt32(buf.Bytes(4), 0);
		histHeader.NumberBars = BitConverter.ToInt32(buf.Bytes(4), 0);
		histHeader.AlignBit = buf.Byte();
		histHeader.Time = BitConverter.ToInt32(buf.Bytes(4), 0);
		histHeader.Digits = BitConverter.ToInt16(buf.Bytes(2), 0);
		histHeader.Flags = BitConverter.ToInt16(buf.Bytes(2), 0);
		histHeader.LimitPoints = BitConverter.ToUInt32(buf.Bytes(4), 0);
		histHeader.Spread = BitConverter.ToInt32(buf.Bytes(4), 0);
		histHeader.fSwapLong = BitConverter.ToInt32(buf.Bytes(4), 0);
		histHeader.fSwapShort = BitConverter.ToInt32(buf.Bytes(4), 0);
		histHeader.s71 = BitConverter.ToInt64(buf.Bytes(8), 0);
		histHeader.s79 = BitConverter.ToInt64(buf.Bytes(8), 0);
		if (buf.CurrentIndex != num)
		{
			throw new Exception("Wrong reading from buffer(buf.CurrentIndex != endInd): " + buf.CurrentIndex + " != " + num);
		}
		return histHeader;
	}
}
