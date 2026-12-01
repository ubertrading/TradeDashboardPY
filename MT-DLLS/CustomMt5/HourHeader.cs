using System;

namespace mtapi.mt5;

internal class HourHeader : FromBufReader
{
	public uint DataSize;

	public uint ObjNumber;

	public uint Crc32;

	public int sC;

	internal override object ReadFromBuf(InBuf buf)
	{
		int num = buf.CurrentIndex + 16;
		HourHeader hourHeader = new HourHeader();
		hourHeader.DataSize = BitConverter.ToUInt32(buf.Bytes(4), 0);
		hourHeader.ObjNumber = BitConverter.ToUInt32(buf.Bytes(4), 0);
		hourHeader.Crc32 = BitConverter.ToUInt32(buf.Bytes(4), 0);
		hourHeader.sC = BitConverter.ToInt32(buf.Bytes(4), 0);
		if (buf.CurrentIndex != num)
		{
			throw new Exception("Wrong reading from buffer(buf.CurrentIndex != endInd): " + buf.CurrentIndex + " != " + num);
		}
		return hourHeader;
	}
}
