using System;

namespace mtapi.mt5;

internal class PacketHdrEx : FromBufReader
{
	public byte Type;

	public int PacketSize;

	public ushort Id;

	public ushort Flags;

	public uint m_nOriginalSize;

	public uint m_nCompressSize;

	internal override object ReadFromBuf(InBuf buf)
	{
		int num = buf.CurrentIndex + 17;
		PacketHdrEx packetHdrEx = new PacketHdrEx();
		packetHdrEx.Type = buf.Byte();
		packetHdrEx.PacketSize = BitConverter.ToInt32(buf.Bytes(4), 0);
		packetHdrEx.Id = BitConverter.ToUInt16(buf.Bytes(2), 0);
		packetHdrEx.Flags = BitConverter.ToUInt16(buf.Bytes(2), 0);
		packetHdrEx.m_nOriginalSize = BitConverter.ToUInt32(buf.Bytes(4), 0);
		packetHdrEx.m_nCompressSize = BitConverter.ToUInt32(buf.Bytes(4), 0);
		if (buf.CurrentIndex != num)
		{
			throw new Exception("Wrong reading from buffer(buf.CurrentIndex != endInd): " + buf.CurrentIndex + " != " + num);
		}
		return packetHdrEx;
	}
}
