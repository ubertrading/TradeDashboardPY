using System;

namespace mtapi.mt5;

public class PacketHdr : FromBufReader
{
	public byte Type;

	public int PacketSize;

	public ushort Id;

	public ushort Flags;

	internal override object ReadFromBuf(InBuf buf)
	{
		int num = buf.CurrentIndex + 9;
		PacketHdr packetHdr = new PacketHdr();
		packetHdr.Type = buf.Byte();
		packetHdr.PacketSize = BitConverter.ToInt32(buf.Bytes(4), 0);
		packetHdr.Id = BitConverter.ToUInt16(buf.Bytes(2), 0);
		packetHdr.Flags = BitConverter.ToUInt16(buf.Bytes(2), 0);
		if (buf.CurrentIndex != num)
		{
			throw new Exception("Wrong reading from buffer(buf.CurrentIndex != endInd): " + buf.CurrentIndex + " != " + num);
		}
		return packetHdr;
	}
}
