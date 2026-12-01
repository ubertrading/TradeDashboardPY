using System;

namespace mtapi.mt5;

public class AddressRec : FromBufReader, ToBufWriter
{
	internal static readonly int Size = 148;

	public string Address;

	internal int s80;

	internal int s84;

	internal int s88;

	internal int s8C;

	internal int s90;

	public AddressRec Clone()
	{
		return new AddressRec
		{
			Address = Address,
			s80 = s80,
			s84 = s84,
			s88 = s88,
			s8C = s8C,
			s90 = s90
		};
	}

	internal override object ReadFromBuf(InBuf buf)
	{
		int num = buf.CurrentIndex + 148;
		AddressRec addressRec = new AddressRec();
		addressRec.Address = FromBufReader.GetString(buf.Bytes(128));
		addressRec.s80 = BitConverter.ToInt32(buf.Bytes(4), 0);
		addressRec.s84 = BitConverter.ToInt32(buf.Bytes(4), 0);
		addressRec.s88 = BitConverter.ToInt32(buf.Bytes(4), 0);
		addressRec.s8C = BitConverter.ToInt32(buf.Bytes(4), 0);
		addressRec.s90 = BitConverter.ToInt32(buf.Bytes(4), 0);
		if (buf.CurrentIndex != num)
		{
			throw new Exception("Wrong reading from buffer(buf.CurrentIndex != endInd): " + buf.CurrentIndex + " != " + num);
		}
		return addressRec;
	}

	public void WriteToBuf(OutBuf buf)
	{
		int count = buf.List.Count;
		buf.Add(FromBufReader.GetBytes(Address, 128));
		buf.Add(s80);
		buf.Add(s84);
		buf.Add(s88);
		buf.Add(s8C);
		buf.Add(s90);
		int num = buf.List.Count - count;
		if (num != Size)
		{
			throw new Exception($"Wrong writing to buffer (Size mismatch): {num} != {Size}");
		}
	}
}
