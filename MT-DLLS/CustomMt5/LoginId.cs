using System;

namespace mtapi.mt5;

internal class LoginId
{
	public static class GlobalMembers
	{
		public static ulong[] t00000B98 = new ulong[64]
		{
			1uL, 2uL, 4uL, 8uL, 16uL, 32uL, 64uL, 128uL, 256uL, 512uL,
			1024uL, 2048uL, 4096uL, 8192uL, 16384uL, 32768uL, 65536uL, 131072uL, 262144uL, 524288uL,
			1048576uL, 2097152uL, 4194304uL, 8388608uL, 16777216uL, 33554432uL, 67108864uL, 134217728uL, 268435456uL, 536870912uL,
			1073741824uL, 2147483648uL, 4294967296uL, 8589934592uL, 17179869184uL, 34359738368uL, 68719476736uL, 137438953472uL, 274877906944uL, 549755813888uL,
			1099511627776uL, 2199023255552uL, 4398046511104uL, 8796093022208uL, 17592186044416uL, 35184372088832uL, 70368744177664uL, 140737488355328uL, 281474976710656uL, 562949953421312uL,
			1125899906842624uL, 2251799813685248uL, 4503599627370496uL, 9007199254740992uL, 18014398509481984uL, 36028797018963968uL, 72057594037927936uL, 144115188075855872uL, 288230376151711744uL, 576460752303423488uL,
			1152921504606846976uL, 2305843009213693952uL, 4611686018427387904uL, 9223372036854775808uL
		};
	}

	private ulong s0;

	private ulong s8;

	private ulong s10;

	private ulong s18;

	public ulong Decode(byte[] data)
	{
		ulong[] array = new ulong[data.Length / 8];
		for (int i = 0; i < array.Length; i++)
		{
			array[i] = BitConverter.ToUInt64(data, i * 8);
		}
		return Decode(array, (uint)array.Length, 0);
	}

	private ulong Decode(ulong[] pData, uint szData, int arg8)
	{
		ulong[] array = new ulong[53];
		ulong num = array[0];
		ulong num2 = array[1];
		ulong num3 = array[2];
		ulong num4 = array[3];
		ulong num5 = array[4];
		ulong num6 = array[5];
		ulong num7 = array[6];
		ulong num8 = array[7];
		ulong num9 = array[8];
		ulong num10 = array[9];
		ulong num11 = array[10];
		ulong num12 = array[11];
		ulong num13 = array[12];
		ulong num14 = array[13];
		ulong num15 = array[14];
		ulong num16 = array[15];
		ulong num17 = array[16];
		ulong num18 = array[17];
		ulong num19 = array[18];
		ulong num20 = array[19];
		ulong num21 = array[20];
		ulong num22 = array[21];
		ulong num23 = array[22];
		ulong num24 = array[23];
		ulong num25 = array[24];
		ulong num26 = array[25];
		ulong num27 = array[26];
		ulong num28 = array[27];
		ulong num29 = array[28];
		ulong num30 = array[29];
		ulong num31 = array[30];
		ulong num32 = array[31];
		ulong num33 = array[32];
		ulong num34 = array[33];
		ulong num35 = array[34];
		ulong num36 = array[35];
		ulong num37 = array[36];
		ulong num38 = array[37];
		ulong num39 = array[38];
		ulong num40 = array[39];
		ulong num41 = array[40];
		ulong num42 = array[41];
		ulong num43 = array[42];
		ulong num44 = array[43];
		ulong num45 = array[44];
		ulong num46 = array[45];
		ulong num47 = array[46];
		ulong num48 = array[47];
		ulong num49 = array[48];
		ulong num50 = array[49];
		ulong num51 = array[50];
		ulong num52 = array[51];
		ulong num53 = array[52];
		num44 = pData[0];
		num41 = 0uL;
		s8 = 0uL;
		while (true)
		{
			num15 = num44;
			num27 = num44;
			num26 = pData[s8];
			num18 = 0uL;
			num20 = 0uL;
			for (int i = 0; i < 64; i++)
			{
				num21 = Convert.ToUInt64((num26 & GlobalMembers.t00000B98[i]) != 0);
				num16 = Convert.ToUInt64((num27 & GlobalMembers.t00000B98[i]) != 0);
				num10 = num21 ^ num16 ^ num20;
				num20 = (((Convert.ToBoolean(num21) & Convert.ToBoolean(num16)) || (Convert.ToBoolean(num21) & Convert.ToBoolean(num20))) ? 1 : (num16 & num20));
				num14 = (ulong)((num10 != 0L) ? (-1) : 0);
				num18 |= GlobalMembers.t00000B98[i] & num14;
			}
			num27 = num18;
			num26 = ~num15 + 1;
			num18 = 0uL;
			num20 = 0uL;
			for (int j = 0; j < 64; j++)
			{
				num21 = Convert.ToUInt64((num27 & GlobalMembers.t00000B98[j]) != 0);
				num16 = Convert.ToUInt64((num26 & GlobalMembers.t00000B98[j]) != 0);
				num28 = num21 ^ num16 ^ num20;
				num20 = ((Convert.ToBoolean(num21 & num16) || Convert.ToBoolean(num21 & num20)) ? 1 : (num16 & num20));
				num12 = (ulong)((num28 != 0L) ? (-1) : 0);
				num18 |= GlobalMembers.t00000B98[j] & num12;
			}
			num33 = 28uL;
			num40 = 21uL;
			num43 = (uint)((num18 >> 32) & 0xFFFFFFFFu) | ((ulong)(uint)(num18 & 0xFFFFFFFFu) << 32);
			num38 = ~num40 + 1;
			num16 = 0uL;
			num23 = 0uL;
			for (int k = 0; k < 64; k++)
			{
				num24 = Convert.ToUInt64((num33 & GlobalMembers.t00000B98[k]) != 0);
				num20 = Convert.ToUInt64((num38 & GlobalMembers.t00000B98[k]) != 0);
				num19 = num24 ^ num20 ^ num23;
				num23 = ((Convert.ToBoolean(num24 & num20) || Convert.ToBoolean(num23 & num24)) ? 1 : (num20 & num23));
				num14 = (ulong)((num19 != 0L) ? (-1) : 0);
				num16 |= GlobalMembers.t00000B98[k] & num14;
			}
			num43 = ((uint)(num43 & 0xFFFFFFFFu) >> 21) | ((ulong)(uint)((int)((uint)(((long)num43 >> 32) & 0xFFFFFFFFu) >> 21) | ((int)(num43 & 0xFFFFFFFFu) << 11)) << 32);
			num = num16 + 1;
			num4 = (ulong)(-1L << (int)(num & 0xFFFFFFFFu));
			num5 = (uint)(((long)num43 >> 32) & 0xFFFFFFFFu) | ((ulong)(uint)(num43 & 0xFFFFFFFFu) << 32);
			num41 = num5 & ~num4;
			num26 = 216uL;
			num22 = num41;
			num27 = ~num26 + 1;
			num25 = 0uL;
			num24 = 0uL;
			for (int l = 0; l < 64; l++)
			{
				num18 = Convert.ToUInt64((num22 & GlobalMembers.t00000B98[l]) != 0);
				num21 = Convert.ToUInt64((num27 & GlobalMembers.t00000B98[l]) != 0);
				num14 = num18 ^ num21 ^ num24;
				num24 = ((Convert.ToBoolean(num18 & num21) || Convert.ToBoolean(num24 & num18)) ? 1 : (num21 & num24));
				num13 = (ulong)((num14 != 0L) ? (-1) : 0);
				num25 |= GlobalMembers.t00000B98[l] & num13;
			}
			if (num25 == 0)
			{
				break;
			}
			s10 = pData[(uint)((s8 + 1) & 0xFFFFFFFFu)];
			num13 = s8;
			num14 = 2uL;
			do
			{
				num14 = num13 ^ num14;
				num13 = (num13 & ~num14) << 1;
			}
			while (num13 != 0);
			s18 = pData[(uint)(num14 & 0xFFFFFFFFu)];
			num33 = 28uL;
			num40 = 21uL;
			num43 = (uint)(((long)s10 >> 32) & 0xFFFFFFFFu) | ((ulong)(uint)(s10 & 0xFFFFFFFFu) << 32);
			num38 = ~num40 + 1;
			num16 = 0uL;
			num23 = 0uL;
			for (int m = 0; m < 64; m++)
			{
				num24 = Convert.ToUInt64((num33 & GlobalMembers.t00000B98[m]) != 0);
				num20 = Convert.ToUInt64((num38 & GlobalMembers.t00000B98[m]) != 0);
				num19 = num24 ^ num20 ^ num23;
				num23 = ((Convert.ToBoolean(num24 & num20) || Convert.ToBoolean(num23 & num24)) ? 1 : (num20 & num23));
				num14 = (ulong)((num19 != 0L) ? (-1) : 0);
				num16 |= GlobalMembers.t00000B98[m] & num14;
			}
			num43 = ((uint)(num43 & 0xFFFFFFFFu) >> 21) | ((ulong)(uint)((int)((uint)(((long)num43 >> 32) & 0xFFFFFFFFu) >> 21) | ((int)(num43 & 0xFFFFFFFFu) << 11)) << 32);
			num = num16 + 1;
			num4 = (ulong)(-1L << (int)(num & 0xFFFFFFFFu));
			num5 = (uint)(((long)num43 >> 32) & 0xFFFFFFFFu) | ((ulong)(uint)(num43 & 0xFFFFFFFFu) << 32);
			num14 = num5 & ~num4;
			num17 = ~(num14 ^ 0xFFFFFFFFFFFFFF0AuL);
			if (num17 == 0)
			{
				s10 = s0;
			}
			num26 = 84uL;
			num22 = num41;
			num27 = ~num26 + 1;
			num25 = 0uL;
			num24 = 0uL;
			for (int n = 0; n < 64; n++)
			{
				num18 = Convert.ToUInt64((num22 & GlobalMembers.t00000B98[n]) != 0);
				num21 = Convert.ToUInt64((num27 & GlobalMembers.t00000B98[n]) != 0);
				num16 = num18 ^ num21 ^ num24;
				num24 = ((Convert.ToBoolean(num18 & num21) || Convert.ToBoolean(num18 & num24)) ? 1 : (num24 & num21));
				num14 = (ulong)((num16 != 0L) ? (-1) : 0);
				num25 |= GlobalMembers.t00000B98[n] & num14;
			}
			if (num25 == 0)
			{
				s0 = s10 & s18;
			}
			num38 = 112uL;
			num26 = num41;
			num33 = ~num38 + 1;
			num21 = 0uL;
			num19 = 0uL;
			for (int num54 = 0; num54 < 64; num54++)
			{
				num16 = Convert.ToUInt64((num26 & GlobalMembers.t00000B98[num54]) != 0);
				num24 = Convert.ToUInt64((num33 & GlobalMembers.t00000B98[num54]) != 0);
				num12 = num16 ^ num24 ^ num19;
				num19 = ((Convert.ToBoolean(num16 & num24) || Convert.ToBoolean(num16 & num19)) ? 1 : (num24 & num19));
				num14 = (ulong)((num12 != 0L) ? (-1) : 0);
				num21 |= GlobalMembers.t00000B98[num54] & num14;
			}
			if (num21 == 0)
			{
				s0 = s10 | s18;
			}
			num33 = 145uL;
			num27 = num41;
			num26 = ~num33 + 1;
			num18 = 0uL;
			num20 = 0uL;
			for (int num55 = 0; num55 < 64; num55++)
			{
				num21 = Convert.ToUInt64((num27 & GlobalMembers.t00000B98[num55]) != 0);
				num16 = Convert.ToUInt64((num26 & GlobalMembers.t00000B98[num55]) != 0);
				num14 = num21 ^ num16 ^ num20;
				num20 = ((Convert.ToBoolean(num16 & num21) || Convert.ToBoolean(num21 & num20)) ? 1 : (num16 & num20));
				num13 = (ulong)((num14 != 0L) ? (-1) : 0);
				num18 |= GlobalMembers.t00000B98[num55] & num13;
			}
			if (num18 == 0)
			{
				s0 = s10 ^ s18;
			}
			num33 = 171uL;
			num27 = num41;
			num26 = ~num33 + 1;
			num18 = 0uL;
			num20 = 0uL;
			for (int num56 = 0; num56 < 64; num56++)
			{
				num21 = Convert.ToUInt64((num27 & GlobalMembers.t00000B98[num56]) != 0);
				num16 = Convert.ToUInt64((num26 & GlobalMembers.t00000B98[num56]) != 0);
				num12 = num21 ^ num16 ^ num20;
				num20 = ((Convert.ToBoolean(num21 & num16) || Convert.ToBoolean(num21 & num20)) ? 1 : (num16 & num20));
				num14 = (ulong)((num12 != 0L) ? (-1) : 0);
				num18 |= GlobalMembers.t00000B98[num56] & num14;
			}
			if (num18 == 0)
			{
				num12 = s10;
				num13 = s18;
				do
				{
					num13 = num12 ^ num13;
					num12 = (num12 & ~num13) << 1;
				}
				while (num12 != 0);
				s0 = num13;
			}
			num27 = 169uL;
			num23 = num41;
			num22 = ~num27 + 1;
			num29 = 0uL;
			num16 = 0uL;
			for (int num57 = 0; num57 < 64; num57++)
			{
				num25 = Convert.ToUInt64((num23 & GlobalMembers.t00000B98[num57]) != 0);
				num18 = Convert.ToUInt64((num22 & GlobalMembers.t00000B98[num57]) != 0);
				num14 = num25 ^ num18 ^ num16;
				num16 = ((Convert.ToBoolean(num25 & num18) || Convert.ToBoolean(num25 & num16)) ? 1 : (num18 & num16));
				num12 = (ulong)((num14 != 0L) ? (-1) : 0);
				num29 |= GlobalMembers.t00000B98[num57] & num12;
			}
			if (num29 == 0)
			{
				num9 = s10;
				num10 = ~s18 + 1;
				do
				{
					num10 = num9 ^ num10;
					num9 = (num9 & ~num10) << 1;
				}
				while (num9 != 0);
				s0 = num10;
			}
			num27 = 177uL;
			num23 = num41;
			num22 = ~num27 + 1;
			num29 = 0uL;
			num16 = 0uL;
			for (int num58 = 0; num58 < 64; num58++)
			{
				num25 = Convert.ToUInt64((num23 & GlobalMembers.t00000B98[num58]) != 0);
				num18 = Convert.ToUInt64((num22 & GlobalMembers.t00000B98[num58]) != 0);
				num21 = num25 ^ num18 ^ num16;
				num16 = ((Convert.ToBoolean(num25 & num18) || Convert.ToBoolean(num25 & num16)) ? 1 : (num18 & num16));
				num14 = (ulong)((num21 != 0L) ? (-1) : 0);
				num29 |= GlobalMembers.t00000B98[num58] & num14;
			}
			if (num29 == 0)
			{
				num43 = s18 % 24;
				num15 = s10;
				num42 = 0uL;
				while (true)
				{
					num20 = num42;
					num24 = num43;
					num19 = ~num24 + 1;
					num45 = 0uL;
					num48 = 1uL;
					num47 = 1uL;
					num46 = 0uL;
					num23 = 0uL;
					num22 = 0uL;
					num27 = 0uL;
					num26 = 0uL;
					for (int num59 = 0; num59 < 64; num59++)
					{
						num23 = Convert.ToUInt64((num20 & GlobalMembers.t00000B98[num59]) != 0);
						num22 = Convert.ToUInt64((num24 & GlobalMembers.t00000B98[num59]) != 0);
						num27 = Convert.ToUInt64((num19 & GlobalMembers.t00000B98[num59]) != 0);
						if (num23 != 0L && num22 == 0)
						{
							num45 = 0uL;
						}
						if (num23 == 0L && num22 != 0)
						{
							num45 = 1uL;
						}
						num49 = num23 ^ num27 ^ num26;
						num26 = ((Convert.ToBoolean(num23 & num27) || Convert.ToBoolean(num23 & num26)) ? 1 : (num27 & num26));
						if (num49 != 0)
						{
							num47 = 0uL;
							if (num59 <= 7)
							{
								num48 = Convert.ToUInt64(num48 == 0);
							}
						}
					}
					if (num23 == 0L && num22 != 0L && num49 != 0)
					{
						num46 = 1uL;
					}
					if (num23 != 0L && num22 == 0L && num49 == 0)
					{
						num46 = 1uL;
					}
					if (num45 == 0)
					{
						break;
					}
					num27 = num15;
					num26 = num15;
					num18 = 0uL;
					num20 = 0uL;
					for (int num60 = 0; num60 < 64; num60++)
					{
						num21 = Convert.ToUInt64((num26 & GlobalMembers.t00000B98[num60]) != 0);
						num16 = Convert.ToUInt64((num27 & GlobalMembers.t00000B98[num60]) != 0);
						num10 = num21 ^ num16 ^ num20;
						num20 = ((Convert.ToBoolean(num21 & num16) || Convert.ToBoolean(num21 & num20)) ? 1 : (num16 & num20));
						num14 = (ulong)((num10 != 0L) ? (-1) : 0);
						num18 |= GlobalMembers.t00000B98[num60] & num14;
					}
					num15 = num18;
					num42++;
				}
				s0 = num15;
			}
			num17 = num41 ^ 0xC8;
			if (num17 == 0)
			{
				num53 = s18 % 24;
				num51 = s10;
				num33 = 0uL;
				num45 = 0uL;
				while (true)
				{
					num35 = num45;
					num31 = 64uL;
					num29 = ~num31 + 1;
					num48 = 0uL;
					num47 = 1uL;
					num49 = 1uL;
					num52 = 0uL;
					num25 = 0uL;
					num18 = 0uL;
					num21 = 0uL;
					num16 = 0uL;
					for (int num61 = 0; num61 < 64; num61++)
					{
						num25 = Convert.ToUInt64((num35 & GlobalMembers.t00000B98[num61]) != 0);
						num18 = Convert.ToUInt64((num31 & GlobalMembers.t00000B98[num61]) != 0);
						num21 = Convert.ToUInt64((num29 & GlobalMembers.t00000B98[num61]) != 0);
						if (num25 != 0L && num18 == 0)
						{
							num48 = 0uL;
						}
						if (num25 == 0L && num18 != 0)
						{
							num48 = 1uL;
						}
						num46 = num25 ^ num21 ^ num16;
						num16 = ((Convert.ToBoolean(num25 & num21) || Convert.ToBoolean(num25 & num16)) ? 1 : (num21 & num16));
						if (num46 != 0)
						{
							num49 = 0uL;
							if (num61 <= 7)
							{
								num47 = Convert.ToUInt64(num47 == 0);
							}
						}
					}
					if (num25 == 0L && num18 != 0L && num46 != 0)
					{
						num52 = 1uL;
					}
					if (num25 != 0L && num18 == 0L && num46 == 0)
					{
						num52 = 1uL;
					}
					if (num48 == 0)
					{
						break;
					}
					num17 = num51 & GlobalMembers.t00000B98[num45];
					if (num17 != 0L && num45 >= num53)
					{
						num27 = num53;
						num23 = num45;
						num22 = ~num27 + 1;
						num29 = 0uL;
						num16 = 0uL;
						for (int num62 = 0; num62 < 64; num62++)
						{
							num25 = Convert.ToUInt64((num23 & GlobalMembers.t00000B98[num62]) != 0);
							num18 = Convert.ToUInt64((num22 & GlobalMembers.t00000B98[num62]) != 0);
							num21 = num25 ^ num18 ^ num16;
							num16 = ((Convert.ToBoolean(num25 & num18) || Convert.ToBoolean(num25 & num16)) ? 1 : (num18 & num16));
							num12 = (ulong)((num21 != 0L) ? (-1) : 0);
							num29 |= GlobalMembers.t00000B98[num62] & num12;
						}
						num33 ^= GlobalMembers.t00000B98[num29];
					}
					num45++;
				}
				s0 = num33;
			}
			s8 += 3uL;
		}
		num4 = s0;
		s0 = 0uL;
		return num4;
	}
}
