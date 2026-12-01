using System;

namespace mtapi.mt5;

public class ContainerHeader : FromBufReader
{
	public ushort HdrSize;

	public string Currency;

	public ushort Date;

	public ushort s44;

	public int DataSize;

	public int InflateSize;

	public int BitSize;

	public int NumberTicks;

	public byte AlignBit;

	public int Time;

	public ushort Digits;

	public HeaderFlags Flags;

	public uint LimitPoints;

	public int s63;

	public uint Crc32;

	public int LastVolumeTicks;

	public int s6F;

	internal override object ReadFromBuf(InBuf buf)
	{
		int num = buf.CurrentIndex + 115;
		ContainerHeader containerHeader = new ContainerHeader();
		containerHeader.HdrSize = BitConverter.ToUInt16(buf.Bytes(2), 0);
		containerHeader.Currency = FromBufReader.GetString(buf.Bytes(64));
		containerHeader.Date = BitConverter.ToUInt16(buf.Bytes(2), 0);
		containerHeader.s44 = BitConverter.ToUInt16(buf.Bytes(2), 0);
		containerHeader.DataSize = BitConverter.ToInt32(buf.Bytes(4), 0);
		containerHeader.InflateSize = BitConverter.ToInt32(buf.Bytes(4), 0);
		containerHeader.BitSize = BitConverter.ToInt32(buf.Bytes(4), 0);
		containerHeader.NumberTicks = BitConverter.ToInt32(buf.Bytes(4), 0);
		containerHeader.AlignBit = buf.Byte();
		containerHeader.Time = BitConverter.ToInt32(buf.Bytes(4), 0);
		containerHeader.Digits = BitConverter.ToUInt16(buf.Bytes(2), 0);
		containerHeader.Flags = (HeaderFlags)BitConverter.ToUInt16(buf.Bytes(2), 0);
		containerHeader.LimitPoints = BitConverter.ToUInt32(buf.Bytes(4), 0);
		containerHeader.s63 = BitConverter.ToInt32(buf.Bytes(4), 0);
		containerHeader.Crc32 = BitConverter.ToUInt32(buf.Bytes(4), 0);
		containerHeader.LastVolumeTicks = BitConverter.ToInt32(buf.Bytes(4), 0);
		containerHeader.s6F = BitConverter.ToInt32(buf.Bytes(4), 0);
		if (buf.CurrentIndex != num)
		{
			throw new Exception("Wrong reading from buffer(buf.CurrentIndex != endInd): " + buf.CurrentIndex + " != " + num);
		}
		return containerHeader;
	}
}
