using System;

namespace mtapi.mt5;

internal class vSHA1
{
	private uint[] Regs = new uint[5];

	private int nBitCount = 0;

	private uint dwData = 0u;

	private byte[] dwBlock = new byte[64];

	private int dwCount = 0;

	private int dbCount = 0;

	public vSHA1()
	{
		nBitCount = 0;
		dwData = 0u;
		dwCount = 0;
		dbCount = 0;
		Regs[0] = 1732584193u;
		Regs[1] = 4023233417u;
		Regs[2] = 2562383102u;
		Regs[3] = 271733878u;
		Regs[4] = 3285377520u;
		Array.Clear(dwBlock, 0, 16);
	}

	public void HashData(byte[] data)
	{
		for (int i = 0; i < data.Length; i++)
		{
			dwData = (dwData << 8) + data[i];
			nBitCount += 8;
			if (++dbCount >= 4)
			{
				dbCount = 0;
				BitConverter.GetBytes(dwData).CopyTo(dwBlock, dwCount * 4);
				if (++dwCount >= 16)
				{
					dwCount = 0;
					Transform(dwBlock);
				}
				dwData = 0u;
			}
		}
	}

	public byte[] FinalizeHash()
	{
		int value = nBitCount;
		dwData = (dwData << 8) + 128;
		while (true)
		{
			nBitCount += 8;
			if (++dbCount >= 4)
			{
				dbCount = 0;
				BitConverter.GetBytes(dwData).CopyTo(dwBlock, dwCount * 4);
				if (++dwCount >= 16)
				{
					dwCount = 0;
					Transform(dwBlock);
				}
				dwData = 0u;
			}
			if (dbCount == 0 && dwCount == 14)
			{
				break;
			}
			dwData <<= 8;
		}
		BitConverter.GetBytes(0).CopyTo(dwBlock, dwCount * 4);
		if (++dwCount >= 16)
		{
			dwCount = 0;
			Transform(dwBlock);
		}
		BitConverter.GetBytes(value).CopyTo(dwBlock, dwCount * 4);
		if (++dwCount >= 16)
		{
			dwCount = 0;
			Transform(dwBlock);
		}
		return new byte[20]
		{
			(byte)(Regs[0] >> 24),
			(byte)(Regs[0] >> 16),
			(byte)(Regs[0] >> 8),
			(byte)Regs[0],
			(byte)(Regs[1] >> 24),
			(byte)(Regs[1] >> 16),
			(byte)(Regs[1] >> 8),
			(byte)Regs[1],
			(byte)(Regs[2] >> 24),
			(byte)(Regs[2] >> 16),
			(byte)(Regs[2] >> 8),
			(byte)Regs[2],
			(byte)(Regs[3] >> 24),
			(byte)(Regs[3] >> 16),
			(byte)(Regs[3] >> 8),
			(byte)Regs[3],
			(byte)(Regs[4] >> 24),
			(byte)(Regs[4] >> 16),
			(byte)(Regs[4] >> 8),
			(byte)Regs[4]
		};
	}

	public byte[] ComputeHash(byte[] data)
	{
		int num = data.Length;
		int num2 = 0;
		if (num >= 64)
		{
			byte[] array = new byte[64];
			for (int i = 0; i < num / 64; i++)
			{
				for (int j = 0; j < 64; j++)
				{
					array[j] = data[i * 64 + j];
				}
				Transform(array);
				num2 += 64;
			}
		}
		int num3 = num % 64;
		if (num3 > 0)
		{
			byte[] array2 = new byte[64];
			for (int k = 0; k < num3; k++)
			{
				array2[k] = data[num2 + k];
			}
			Transform(array2);
		}
		return new byte[20]
		{
			(byte)Regs[0],
			(byte)(Regs[0] >> 8),
			(byte)(Regs[0] >> 16),
			(byte)(Regs[0] >> 24),
			(byte)Regs[1],
			(byte)(Regs[1] >> 8),
			(byte)(Regs[1] >> 16),
			(byte)(Regs[1] >> 24),
			(byte)Regs[2],
			(byte)(Regs[2] >> 8),
			(byte)(Regs[2] >> 16),
			(byte)(Regs[2] >> 24),
			(byte)Regs[3],
			(byte)(Regs[3] >> 8),
			(byte)(Regs[3] >> 16),
			(byte)(Regs[3] >> 24),
			(byte)Regs[4],
			(byte)(Regs[4] >> 8),
			(byte)(Regs[4] >> 16),
			(byte)(Regs[4] >> 24)
		};
	}

	private uint SHA1Shift(int bits, uint word)
	{
		return (word << bits) | (word >> 32 - bits);
	}

	private void Transform(byte[] data)
	{
		uint[] array = new uint[80];
		for (int i = 0; i < 16; i++)
		{
			array[i] = BitConverter.ToUInt32(data, i * 4);
		}
		for (int j = 16; j < 80; j++)
		{
			array[j] = SHA1Shift(1, array[j - 3] ^ array[j - 8] ^ array[j - 14] ^ array[j - 16]);
		}
		uint num = Regs[0];
		uint num2 = Regs[1];
		uint num3 = Regs[2];
		uint num4 = Regs[3];
		uint num5 = Regs[4];
		for (int k = 0; k < 20; k++)
		{
			uint num6 = SHA1Shift(5, num) + ((num2 & num3) | (~num2 & num4)) + num5 + array[k] + 1518500249;
			num5 = num4;
			num4 = num3;
			num3 = SHA1Shift(30, num2);
			num2 = num;
			num = num6;
		}
		for (int l = 20; l < 40; l++)
		{
			uint num6 = SHA1Shift(5, num) + (num2 ^ num3 ^ num4) + num5 + array[l] + 1859775393;
			num5 = num4;
			num4 = num3;
			num3 = SHA1Shift(30, num2);
			num2 = num;
			num = num6;
		}
		for (int m = 40; m < 60; m++)
		{
			uint num6 = SHA1Shift(5, num) + ((num2 & num3) | (num2 & num4) | (num3 & num4)) + num5 + array[m] + 2400959708u;
			num5 = num4;
			num4 = num3;
			num3 = SHA1Shift(30, num2);
			num2 = num;
			num = num6;
		}
		for (int n = 60; n < 80; n++)
		{
			uint num6 = SHA1Shift(5, num) + (num2 ^ num3 ^ num4) + num5 + array[n] + 3395469782u;
			num5 = num4;
			num4 = num3;
			num3 = SHA1Shift(30, num2);
			num2 = num;
			num = num6;
		}
		Regs[0] += num;
		Regs[1] += num2;
		Regs[2] += num3;
		Regs[3] += num4;
		Regs[4] += num5;
	}
}
