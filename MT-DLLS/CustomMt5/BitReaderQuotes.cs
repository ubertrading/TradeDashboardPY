using System;

namespace mtapi.mt5;

internal class BitReaderQuotes
{
	private byte Align;

	private byte Blank;

	private byte[] Data;

	internal int BitSize;

	internal int BitPos = 0;

	public BitReaderQuotes(byte[] data, HistHeader hdr)
	{
		Data = data;
		Align = hdr.AlignBit;
		Blank = (byte)((1 << (int)hdr.AlignBit) - 1);
		BitSize = hdr.BitSize;
	}

	public BitReaderQuotes(byte[] data, int bitSize)
	{
		Data = data;
		BitSize = bitSize;
	}

	internal bool GetLong(out long res)
	{
		if (!GetRecord(8, out var res2))
		{
			res = 0L;
			return false;
		}
		res = BitConverter.ToInt64(res2, 0);
		return true;
	}

	internal bool GetULong(out ulong res)
	{
		if (!GetRecord(8, out var res2))
		{
			res = 0uL;
			return false;
		}
		res = BitConverter.ToUInt64(res2, 0);
		return true;
	}

	internal bool GetInt(out int res)
	{
		if (!GetRecord(4, out var res2))
		{
			res = 0;
			return false;
		}
		res = BitConverter.ToInt32(res2, 0);
		return true;
	}

	internal bool GetShort(out short res)
	{
		if (!GetRecord(2, out var res2))
		{
			res = 0;
			return false;
		}
		res = BitConverter.ToInt16(res2, 0);
		return true;
	}

	internal bool GetSignInt(out int res)
	{
		if (!GetSignRecord(4, out var res2))
		{
			res = 0;
			return false;
		}
		res = BitConverter.ToInt32(res2, 0);
		return true;
	}

	internal bool GetSignLong(out long res)
	{
		if (!GetSignRecord(8, out var res2))
		{
			res = 0L;
			return false;
		}
		res = BitConverter.ToInt64(res2, 0);
		return true;
	}

	internal bool GetRecord(int size, out byte[] res)
	{
		byte b = 0;
		byte b2 = 0;
		do
		{
			if (!ReadValue(Data, Align, out var res2))
			{
				res = null;
				return false;
			}
			b = res2[0];
			b2 += b;
		}
		while (b == Blank);
		b2 *= 2;
		if (!ReadValue(Data, b2, out res))
		{
			res = null;
			return false;
		}
		res = Ret(res, size);
		return true;
	}

	internal bool ReadValue(byte[] data, int size, out byte[] res)
	{
		if (size + BitPos > BitSize)
		{
			res = null;
			return false;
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
		res = array;
		return true;
	}

	internal void Initialize(byte align, byte blank)
	{
		Align = align;
		Blank = blank;
	}

	internal bool GetSignRecord(int size, out byte[] res)
	{
		byte b = 0;
		byte b2 = 0;
		byte b3 = 0;
		do
		{
			if (!ReadValue(Data, Align, out var res2))
			{
				res = null;
				return false;
			}
			b = res2[0];
			b3 += b;
		}
		while (b == Blank);
		b3 *= 2;
		if (size * 8 < b3)
		{
			throw new Exception("size * 8 < bitSize");
		}
		if (!ReadValue(Data, 1, out var res3))
		{
			res = null;
			return false;
		}
		b2 = res3[0];
		if (!ReadValue(Data, b3, out res3))
		{
			res = null;
			return false;
		}
		byte[] array = Ret(res3, size);
		if (b2 == 0)
		{
			res = array;
			return true;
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
		res = array;
		return true;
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
				GetRecord(8, out var _);
			}
			startFlag <<= 1;
		}
	}
}
