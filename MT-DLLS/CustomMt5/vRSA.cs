using System;

namespace mtapi.mt5;

internal class vRSA
{
	private ulong P;

	private ulong Q;

	private ulong M;

	private ulong N;

	private ulong D;

	private ulong Y;

	public vRSA(ulong p)
	{
		P = p ^ 0x151D8255;
		Q = p ^ 0x274ECC00;
		M = 465992738619895673uL;
		N = 14757395258967641292uL;
		D = 32882249924737uL;
		Y = 23407534262244673uL;
	}

	public ulong ComputePacketKey(byte[] data)
	{
		return ExpMod64(PrepareKey(data) % N, N, M);
	}

	public ulong ComputeFileKey(byte[] data)
	{
		return ExpMod64(PrepareKey(data) % M, D, M);
	}

	public bool CheckKey(byte[] data)
	{
		if (data.Length < 8)
		{
			return false;
		}
		int num = data.Length - 8;
		byte[] array = new byte[num];
		Array.Copy(data, array, num);
		ulong num2 = PrepareKey(array);
		ulong rem = BitConverter.ToUInt64(data, num);
		return ExpMod64(rem, Y, M) == num2 % M;
	}

	private ulong PrepareKey(byte[] data)
	{
		if (data.Length < 1)
		{
			return 0uL;
		}
		ulong num = 0uL;
		ulong num2 = 4886718345uL;
		for (int i = 0; i < data.Length / 8; i++)
		{
			ulong num3 = BitConverter.ToUInt64(data, i * 8);
			num ^= num3;
			uint num4 = (uint)num3;
			uint num5 = (uint)(num3 >> 32);
			ulong num6 = (((num5 & 0x80000000u) != 0) ? 18446744069414584320uL : 0);
			ulong num7 = ((ulong)(num5 ^ num4) << 32) | (num4 ^ num5);
			num7 += num6;
			num7 += ((ulong)num4 << 32) | num5 | num6;
			num7 += num2;
			num7 += num3;
			num2 ^= num7;
		}
		int num8 = data.Length & 7;
		if (num8 != 0)
		{
			long num9 = 0L;
			long num10 = 0L;
			long num11 = 1234567890123L;
			int num12 = 0;
			if (num8 >= 2)
			{
				int num13 = (num8 - 2) / 2 + 1;
				num12 = num13 * 2;
				int num14 = data.Length - num8;
				int num15 = 0;
				int num16 = 0;
				while (num16 < num13)
				{
					num9 += (long)(sbyte)data[num16 * 2 + num14] << num15;
					num10 += (long)(sbyte)data[num16 * 2 + 1 + num14] << num15 + 8;
					num16++;
					num15 += 16;
				}
			}
			if (num12 < num8)
			{
				num11 += (long)(sbyte)data[^1] << (num12 << 8);
			}
			ulong num17 = (ulong)(num9 + num10 + num11);
			num ^= num17;
			uint num18 = (uint)num17;
			uint num19 = (uint)(num17 >> 32);
			ulong num20 = (((num19 & 0x80000000u) != 0) ? 18446744069414584320uL : 0);
			ulong num21 = ((ulong)(num19 ^ num18) << 32) | (num18 ^ num19);
			num21 += num20;
			num21 += ((ulong)num18 << 32) | num19 | num20;
			num21 += num2;
			num21 += num17;
			num2 ^= num21;
		}
		return ((ulong)(data.Length * 4294967297L) ^ num2 ^ num) & 0xFFFFFFFFFFFuL;
	}

	private ulong ExpMod64(ulong rem, ulong n, ulong m)
	{
		ulong num = 1uL;
		ulong num2 = rem;
		for (int i = 0; i < 64; i++)
		{
			if (((n >> i) & 1) != 0)
			{
				num = MulMod64(num, num2, m);
			}
			num2 = MulMod64(num2, num2, m);
		}
		return num;
	}

	private ulong MulMod64(ulong k, ulong n, ulong m)
	{
		ulong num = 0uL;
		ulong num2 = k;
		for (int i = 0; i < 64; i++)
		{
			if (((n >> i) & 1) != 0)
			{
				num = (num + num2) % m;
			}
			num2 = num2 * 2 % m;
		}
		return num;
	}
}
