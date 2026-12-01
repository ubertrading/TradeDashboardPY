using System;

namespace mtapi.mt5;

internal class ZipInfo : FromBufReader
{
	public uint HdrSize;

	public uint DataSize;

	public uint ObjNumber;

	public uint Crc32;

	public int s10;

	public int s14;

	public int s18;

	public int s1C;

	public int s20;

	public int s24;

	public int s28;

	public int s2C;

	public int NumRecords;

	internal override object ReadFromBuf(InBuf buf)
	{
		int num = buf.CurrentIndex + 52;
		ZipInfo zipInfo = new ZipInfo();
		zipInfo.HdrSize = BitConverter.ToUInt32(buf.Bytes(4), 0);
		zipInfo.DataSize = BitConverter.ToUInt32(buf.Bytes(4), 0);
		zipInfo.ObjNumber = BitConverter.ToUInt32(buf.Bytes(4), 0);
		zipInfo.Crc32 = BitConverter.ToUInt32(buf.Bytes(4), 0);
		zipInfo.s10 = BitConverter.ToInt32(buf.Bytes(4), 0);
		zipInfo.s14 = BitConverter.ToInt32(buf.Bytes(4), 0);
		zipInfo.s18 = BitConverter.ToInt32(buf.Bytes(4), 0);
		zipInfo.s1C = BitConverter.ToInt32(buf.Bytes(4), 0);
		zipInfo.s20 = BitConverter.ToInt32(buf.Bytes(4), 0);
		zipInfo.s24 = BitConverter.ToInt32(buf.Bytes(4), 0);
		zipInfo.s28 = BitConverter.ToInt32(buf.Bytes(4), 0);
		zipInfo.s2C = BitConverter.ToInt32(buf.Bytes(4), 0);
		zipInfo.NumRecords = BitConverter.ToInt32(buf.Bytes(4), 0);
		if (buf.CurrentIndex != num)
		{
			throw new Exception("Wrong reading from buffer(buf.CurrentIndex != endInd): " + buf.CurrentIndex + " != " + num);
		}
		return zipInfo;
	}
}
