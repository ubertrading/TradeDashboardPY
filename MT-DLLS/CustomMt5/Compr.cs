using System;

namespace mtapi.mt5;

internal class Compr
{
	private readonly int D_BITS = 14;

	private readonly uint M4_MAX_OFFSET = 49151u;

	private readonly int M2_MAX_OFFSET = 2048;

	private readonly uint M3_MAX_OFFSET = 16384u;

	private readonly byte M3_MARKER = 32;

	private readonly byte M4_MARKER = 16;

	private readonly byte M3_MAX_LEN = 33;

	private readonly byte M4_MAX_LEN = 9;

	private byte[] Src;

	private byte[] Dst;

	private uint D_MASK => LZO_MASK(D_BITS);

	private uint D_HIGH => (D_MASK >> 1) + 1;

	private unsafe void DINDEX1(ref uint d, byte* p)
	{
		d = DM(DMUL(33u, DX3(p, 5, 5, 6)) >> 5);
	}

	private unsafe uint DX3(byte* p, int s1, int s2, int s3)
	{
		return (DX2(p + 1, s2, s3) << s1) ^ *p;
	}

	private unsafe uint DX2(byte* p, int s1, int s2)
	{
		return (uint)((((p[2] << s2) ^ p[1]) << s1) ^ *p);
	}

	private uint DMUL(uint a, uint b)
	{
		return a * b;
	}

	private uint DM(uint v)
	{
		return DMS(v, 0);
	}

	private uint DMS(uint v, int s)
	{
		return (v & (D_MASK >> s)) << s;
	}

	private uint LZO_MASK(int bits)
	{
		return LZO_SIZE(bits) - 1;
	}

	private uint LZO_SIZE(int bits)
	{
		return (uint)(1 << bits);
	}

	private unsafe void GINDEX(ref byte* m_pos, uint m_off, byte*[] dict, uint dindex, byte* inn)
	{
		m_pos = dict[dindex];
	}

	private unsafe bool LZO_CHECK_MPOS_NON_DET(ref byte* m_pos, uint m_off, byte* inn, byte* ip, uint max_offset)
	{
		m_pos = ip - PTR_DIFF(ip, m_pos);
		return PTR_LT(m_pos, inn) || (m_off = PTR_DIFF(ip, m_pos)) == 0 || m_off > max_offset;
	}

	private unsafe bool PTR_LT(byte* a, byte* b)
	{
		return a < b;
	}

	private unsafe uint PTR_DIFF(byte* a, byte* b)
	{
		return (uint)(a - b);
	}

	private unsafe void DINDEX2(ref uint d, byte* p)
	{
		d = (d & (D_MASK & 0x7FFu)) ^ (D_HIGH | 0x1Fu);
	}

	private unsafe void UPDATE_I(byte*[] dict, int drun, uint index, byte* p, byte* inn)
	{
		dict[index] = p;
	}

	private unsafe void MEMCPY_DS(ref byte* dest, ref byte* src, uint len)
	{
		do
		{
			*(dest++) = *(src++);
		}
		while (--len != 0);
	}

	private unsafe bool PS(ref byte* m_pos, ref byte* ip)
	{
		return *(m_pos++) != *(ip++);
	}

	private unsafe uint DoDeflate(byte* pSrc, uint szSrc, byte* pDst, uint szDst, byte*[] m_pBuffer)
	{
		byte* dest = pDst;
		byte* ip = pSrc + 4;
		byte* src = pSrc;
		byte* ptr = pSrc + szSrc;
		byte* ptr2 = pSrc + szSrc - 13;
		if (m_pBuffer != null)
		{
			do
			{
				byte* m_pos = null;
				uint num = 0u;
				uint d = 0u;
				while (true)
				{
					DINDEX1(ref d, ip);
					GINDEX(ref m_pos, num, m_pBuffer, d, pSrc);
					if (LZO_CHECK_MPOS_NON_DET(ref m_pos, num, pSrc, ip, M4_MAX_OFFSET))
					{
						break;
					}
					if (num <= M2_MAX_OFFSET || m_pos[3] == ip[3])
					{
						if (*m_pos != *ip || m_pos[1] != ip[1] || m_pos[2] != ip[2])
						{
							break;
						}
					}
					else
					{
						DINDEX2(ref d, ip);
						GINDEX(ref m_pos, num, m_pBuffer, d, pSrc);
						if (LZO_CHECK_MPOS_NON_DET(ref m_pos, num, pSrc, ip, M4_MAX_OFFSET) || (num > M2_MAX_OFFSET && m_pos[3] != ip[3]) || *m_pos != *ip || m_pos[1] != ip[1] || m_pos[2] != ip[2])
						{
							break;
						}
					}
					UPDATE_I(m_pBuffer, 0, d, ip, pSrc);
					uint num2 = Pd(ip, src);
					if (num2 != 0)
					{
						switch (num2)
						{
						case 0u:
						case 1u:
						case 2u:
						case 3u:
						{
							byte* num4 = dest + -2;
							*num4 |= (byte)num2;
							break;
						}
						case 4u:
						case 5u:
						case 6u:
						case 7u:
						case 8u:
						case 9u:
						case 10u:
						case 11u:
						case 12u:
						case 13u:
						case 14u:
						case 15u:
						case 16u:
						case 17u:
						case 18u:
							*(dest++) = (byte)(num2 - 3);
							break;
						default:
						{
							uint num3 = num2 - 18;
							*(dest++) = 0;
							if (num3 > 255)
							{
								DZERO_BLK(dest, num3);
							}
							*(dest++) = (byte)num3;
							break;
						}
						}
						MEMCPY_DS(ref dest, ref src, num2);
					}
					m_pos += 3;
					ip += 3;
					if (PS(ref m_pos, ref ip) || PS(ref m_pos, ref ip) || PS(ref m_pos, ref ip) || PS(ref m_pos, ref ip) || PS(ref m_pos, ref ip) || PS(ref m_pos, ref ip))
					{
						ip--;
						uint num5 = Pd(ip, src);
						if (num <= M2_MAX_OFFSET)
						{
							num--;
							*(dest++) = (byte)((num5 - 1 << 5) | ((num & 7) << 2));
							*(dest++) = (byte)(num >> 3);
						}
						else if (num <= M3_MAX_OFFSET)
						{
							num--;
							*(dest++) = (byte)(M3_MARKER | (num5 - 2));
							*(dest++) = (byte)(num << 2);
							*(dest++) = (byte)(num >> 6);
						}
						else
						{
							num -= 16384;
							*(dest++) = (byte)(M4_MARKER | ((num >> 11) & 8u) | (num5 - 2));
							*(dest++) = (byte)(num << 2);
							*(dest++) = (byte)(num >> 6);
						}
					}
					else
					{
						for (; ip < ptr && *m_pos == *ip; ip++)
						{
							m_pos++;
						}
						uint num6 = Pd(ip, src);
						if (num <= M3_MAX_OFFSET)
						{
							num--;
							if (num6 <= M3_MAX_LEN)
							{
								*(dest++) = (byte)(M3_MARKER | (num6 - 2));
							}
							else
							{
								num6 -= M3_MAX_LEN;
								*(dest++) = (byte)(M3_MARKER | 0u);
								if (num6 > 255)
								{
									DZERO_BLK(dest, num6);
								}
								*(dest++) = (byte)num6;
							}
						}
						else
						{
							num -= 16384;
							if (num6 <= M4_MAX_LEN)
							{
								*(dest++) = (byte)(M4_MARKER | ((num >> 11) & 8u) | (num6 - 2));
							}
							else
							{
								num6 -= M4_MAX_LEN;
								*(dest++) = (byte)(M4_MARKER | ((num >> 11) & 8u));
								if (num6 > 255)
								{
									DZERO_BLK(dest, num6);
								}
								*(dest++) = (byte)num6;
							}
						}
						*(dest++) = (byte)(num << 2);
						*(dest++) = (byte)(num >> 6);
					}
					src = ip;
				}
				UPDATE_I(m_pBuffer, 0, d, ip, pSrc);
			}
			while (++ip < ptr2);
		}
		szDst = Pd(dest, pDst);
		return Pd(ptr, src);
	}

	public unsafe byte[] Deflate(byte[] src)
	{
		Src = src;
		uint num = (uint)src.Length;
		byte[] array = (Dst = new byte[num]);
		uint num2 = 0u;
		fixed (byte* pSrc = src)
		{
			fixed (byte* pDst = array)
			{
				byte*[] pBuffer = null;
				if (!Deflate(pSrc, num, pDst, &num2, pBuffer))
				{
					throw new Exception("Cannot deflate");
				}
			}
		}
		byte[] array2 = new byte[num2];
		for (int i = 0; i < num2; i++)
		{
			array2[i] = array[i];
		}
		return array2;
	}

	private unsafe bool Deflate(byte* pSrc, uint szSrc, byte* pDst, uint* pszDst, byte*[] m_pBuffer)
	{
		byte* ptr = pDst;
		uint num = 0u;
		uint num2;
		if (szSrc <= 13)
		{
			num2 = szSrc;
		}
		else
		{
			if (m_pBuffer == null)
			{
				m_pBuffer = new byte*[16384];
			}
			if (m_pBuffer == null)
			{
				return false;
			}
			num2 = DoDeflate(pSrc, szSrc, pDst, num, m_pBuffer);
			ptr += num;
		}
		if (num2 != 0)
		{
			byte* ptr2 = pSrc + szSrc - num2;
			if (ptr == pDst && num2 <= 238)
			{
				*(ptr++) = (byte)(num2 + 17);
			}
			else
			{
				switch (num2)
				{
				case 0u:
				case 1u:
				case 2u:
				case 3u:
				{
					byte* num4 = ptr + -2;
					*num4 |= (byte)num2;
					break;
				}
				case 4u:
				case 5u:
				case 6u:
				case 7u:
				case 8u:
				case 9u:
				case 10u:
				case 11u:
				case 12u:
				case 13u:
				case 14u:
				case 15u:
				case 16u:
				case 17u:
				case 18u:
					*(ptr++) = (byte)(num2 - 3);
					break;
				default:
				{
					*(ptr++) = 0;
					uint num3 = num2 - 18;
					if (num3 > 255)
					{
						DZERO_BLK(ptr, num3);
					}
					*(ptr++) = (byte)num3;
					break;
				}
				}
			}
			do
			{
				*(ptr++) = *(ptr2++);
			}
			while (--num2 != 0);
		}
		*(short*)ptr = 17;
		ptr += 2;
		*(ptr++) = 0;
		*pszDst = Pd(ptr, pDst);
		return true;
	}

	private unsafe uint Pd(byte* a, byte* b)
	{
		return (uint)(a - b);
	}

	private unsafe void DZERO_BLK(byte* s, uint n)
	{
		uint num = (n - 256) / 255 + 1;
		Memset(s, 0, num);
		s += num;
		do
		{
			n -= 255;
		}
		while (--num != 0);
	}

	private unsafe void Memset(byte* s, byte value, uint size)
	{
		for (int i = 0; i < size; i++)
		{
			s[i] = value;
		}
	}
}
