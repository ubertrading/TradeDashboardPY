using System;

namespace mtapi.mt5;

internal class BitReader
{
	private byte Align;

	private byte Blank;

	private byte[] Data;

	internal int BitSize;

	internal int BitPos = 0;

	public BitReader(byte[] data, byte alignBit, int bitSize)
	{
		Data = data;
		Align = alignBit;
		Blank = (byte)((1 << (int)Align) - 1);
		BitSize = bitSize;
	}

	public BitReader(byte[] data, HistHeader hdr)
	{
		Data = data;
		Align = hdr.AlignBit;
		Blank = (byte)((1 << (int)hdr.AlignBit) - 1);
		BitSize = hdr.BitSize;
	}

	public BitReader(byte[] data, int bitSize)
	{
		Data = data;
		BitSize = bitSize;
	}

	internal long GetLong()
	{
		return BitConverter.ToInt64(GetRecord(8), 0);
	}

	internal ulong GetULong()
	{
		return BitConverter.ToUInt64(GetRecord(8), 0);
	}

	internal int GetInt()
	{
		return BitConverter.ToInt32(GetRecord(4), 0);
	}

	internal short GetShort()
	{
		return BitConverter.ToInt16(GetRecord(2), 0);
	}

	internal short GetByte()
	{
		return GetRecord(1)[0];
	}

	internal int GetSignInt()
	{
		return BitConverter.ToInt32(GetSignRecord(4), 0);
	}

	public long GetSignLong()
	{
		return BitConverter.ToInt64(GetSignRecord(8), 0);
	}

	public byte[] GetRecord(int size)
	{
		byte b = 0;
		byte b2 = 0;
		do
		{
			b = ReadValue(Data, Align)[0];
			b2 += b;
		}
		while (b == Blank);
		b2 *= 2;
		if (size * 8 < b2)
		{
			throw new Exception("size * 8 < bitSize");
		}
		byte[] data = ReadValue(Data, b2);
		return Ret(data, size);
	}

	internal byte[] ReadValue(byte[] data, int size)
	{
		if (size == 0)
		{
			return new byte[0];
		}
		if (size + BitPos > BitSize)
		{
			throw new Exception("End of stream");
		}
		int num = BitPos % 8;
		int num2 = 0;
		int num3 = 0;
		byte[] array = new byte[size];
		int num4 = BitPos / 8;
		while (size > 0)
		{
			for (int i = num; i < 8; i++)
			{
				if (size == 0)
				{
					break;
				}
				if (num2 >= 8)
				{
					num3++;
					num2 = 0;
				}
				byte b = data[num4];
				byte b2 = data[num4];
				if ((b2 & (1 << i)) > 0)
				{
					array[num3] |= (byte)(1 << num2);
				}
				else
				{
					array[num3] &= (byte)(~(1 << num2));
				}
				BitPos++;
				size--;
				num2++;
			}
			if (size == 0)
			{
				break;
			}
			num4++;
			num = 0;
		}
		return array;
	}

	internal void Initialize(byte align, byte blank)
	{
		Align = align;
		Blank = blank;
	}

	internal byte[] GetSignRecord(int size)
	{
		byte b = 0;
		byte b2 = 0;
		byte b3 = 0;
		do
		{
			b = ReadValue(Data, Align)[0];
			b3 += b;
		}
		while (b == Blank);
		b3 *= 2;
		if (size * 8 < b3)
		{
			throw new Exception("size * 8 < bitSize");
		}
		b2 = ReadValue(Data, 1)[0];
		byte[] array = Ret(ReadValue(Data, b3), size);
		if (b2 == 0)
		{
			return array;
		}
		switch (size)
		{
		case 1:
			array[0] = (byte)(-array[0]);
			break;
		case 2:
		{
			short num3 = BitConverter.ToInt16(array, 0);
			BitConverter.GetBytes(-num3).CopyTo(array, 0);
			break;
		}
		case 4:
		{
			int num2 = BitConverter.ToInt32(array, 0);
			BitConverter.GetBytes(-num2).CopyTo(array, 0);
			break;
		}
		case 8:
		{
			long num = BitConverter.ToInt64(array, 0);
			BitConverter.GetBytes(-num).CopyTo(array, 0);
			break;
		}
		}
		return array;
	}

	internal void AlignBitPosition(int pos)
	{
		BitPos = (BitPos / 8 + pos) * 8;
	}

	private byte[] Ret(byte[] data, int size)
	{
		if (data.Length == 0)
		{
			return new byte[size];
		}
		byte[] array = new byte[size];
		if (data.Length < array.Length)
		{
			data.CopyTo(array, 0);
		}
		else
		{
			Array.Copy(data, 0, array, 0, array.Length);
		}
		return array;
	}

	internal void SkipRecords(ulong mask, ulong startFlag)
	{
		startFlag <<= 1;
		if (mask < startFlag)
		{
			return;
		}
		while (startFlag != 0 && startFlag <= 9223372036854775808uL)
		{
			if ((startFlag & mask) != 0)
			{
				ulong num = BitConverter.ToUInt64(GetRecord(8), 0);
			}
			startFlag <<= 1;
		}
	}
}
