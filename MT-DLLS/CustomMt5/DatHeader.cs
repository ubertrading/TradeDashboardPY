using System;

namespace mtapi.mt5;

public class DatHeader : FromBufReader, ToBufWriter
{
	public uint Id = 506u;

	public string Copyright = "Copyright 2000-2025, MetaQuotes Ltd.";

	public string DataType = "Servers";

	public long FileTime;

	public int ObjNumber;

	public byte[] Md5Key = new byte[16];

	private byte[] sC0 = new byte[228];

	private int s1A4;

	private int s1A8;

	public static readonly int Size = 428;

	internal override object ReadFromBuf(InBuf buf)
	{
		int num = buf.CurrentIndex + Size;
		DatHeader datHeader = new DatHeader();
		datHeader.Id = BitConverter.ToUInt32(buf.Bytes(4), 0);
		datHeader.Copyright = FromBufReader.GetString(buf.Bytes(128));
		datHeader.DataType = FromBufReader.GetString(buf.Bytes(32));
		datHeader.FileTime = BitConverter.ToInt64(buf.Bytes(8), 0);
		datHeader.ObjNumber = BitConverter.ToInt32(buf.Bytes(4), 0);
		datHeader.Md5Key = new byte[16];
		for (int i = 0; i < 16; i++)
		{
			datHeader.Md5Key[i] = buf.Byte();
		}
		datHeader.sC0 = new byte[228];
		for (int j = 0; j < 228; j++)
		{
			datHeader.sC0[j] = buf.Byte();
		}
		datHeader.s1A4 = BitConverter.ToInt32(buf.Bytes(4), 0);
		datHeader.s1A8 = BitConverter.ToInt32(buf.Bytes(4), 0);
		if (buf.CurrentIndex != num)
		{
			throw new Exception("Wrong reading from buffer(buf.CurrentIndex != endInd): " + buf.CurrentIndex + " != " + num);
		}
		return datHeader;
	}

	public void WriteToBuf(OutBuf buf)
	{
		int count = buf.List.Count;
		buf.Add(Id);
		buf.Add(FromBufReader.GetBytes(Copyright, 128));
		buf.Add(FromBufReader.GetBytes(DataType, 32));
		buf.Add(FileTime);
		buf.Add(ObjNumber);
		buf.Add(Md5Key);
		buf.Add(sC0);
		buf.Add(s1A4);
		buf.Add(s1A8);
		int num = buf.List.Count - count;
		if (num != Size)
		{
			throw new Exception($"Wrong writing to buffer (Size mismatch): {num} != {Size}");
		}
	}
}
