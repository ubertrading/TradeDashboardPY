using System;

namespace mtapi.mt5;

internal class ZipRecord : FromBufReader
{
	public uint Offset;

	public uint PackSize;

	public uint DataSize;

	public int Type;

	public uint Crc32;

	public int s14;

	public int s18;

	public int s1C;

	public int s20;

	public byte[] Data;

	internal override object ReadFromBuf(InBuf buf)
	{
		int num = buf.CurrentIndex + 36;
		ZipRecord zipRecord = new ZipRecord();
		zipRecord.Offset = BitConverter.ToUInt32(buf.Bytes(4), 0);
		zipRecord.PackSize = BitConverter.ToUInt32(buf.Bytes(4), 0);
		zipRecord.DataSize = BitConverter.ToUInt32(buf.Bytes(4), 0);
		zipRecord.Type = BitConverter.ToInt32(buf.Bytes(4), 0);
		zipRecord.Crc32 = BitConverter.ToUInt32(buf.Bytes(4), 0);
		zipRecord.s14 = BitConverter.ToInt32(buf.Bytes(4), 0);
		zipRecord.s18 = BitConverter.ToInt32(buf.Bytes(4), 0);
		zipRecord.s1C = BitConverter.ToInt32(buf.Bytes(4), 0);
		zipRecord.s20 = BitConverter.ToInt32(buf.Bytes(4), 0);
		if (buf.CurrentIndex != num)
		{
			throw new Exception("Wrong reading from buffer(buf.CurrentIndex != endInd): " + buf.CurrentIndex + " != " + num);
		}
		return zipRecord;
	}
}
