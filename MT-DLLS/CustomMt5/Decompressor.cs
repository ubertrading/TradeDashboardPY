using System;

namespace mtapi.mt5;

internal class Decompressor
{
	public unsafe static byte[] Decompress(byte[] src, int maxSize)
	{
		int num = maxSize;
		byte[] array = new byte[num + 2048];
		byte[] array2;
		fixed (byte* pSrc = src)
		{
			fixed (byte* ptr = array)
			{
				if (DecompressData(pSrc, src.Length, ptr, &num) == 0)
				{
					throw new Exception();
				}
				array2 = new byte[num];
				for (int i = 0; i < num; i++)
				{
					array2[i] = ptr[i];
				}
			}
		}
		Array.Resize(ref array, 0);
		return array2;
	}

	private unsafe static int DecompressData(byte* pSrc, int szSrc, byte* pDst, int* pszDst)
	{
		if (pSrc == null || szSrc < 3 || pDst == null || pszDst == null || *pszDst < 1)
		{
			return 0;
		}
		byte* ptr = pDst;
		byte* ptr2 = pSrc + szSrc;
		byte* ptr3 = pDst + *pszDst;
		*pszDst = 0;
		if (ptr2[-1] != 0 || ptr2[-2] != 0 || ptr2[-3] != 17)
		{
			return 0;
		}
		uint num = *pSrc;
		if (num <= 17)
		{
			goto IL_00d6;
		}
		num -= 17;
		pSrc++;
		if (num < 4)
		{
			goto IL_026c;
		}
		if (ptr3 - pDst < num || ptr2 - pSrc < num + 1)
		{
			return 0;
		}
		while (num-- != 0)
		{
			*(pDst++) = *(pSrc++);
		}
		goto IL_01d3;
		IL_00d6:
		num = *(pSrc++);
		if (num >= 16)
		{
			goto IL_02ba;
		}
		if (num == 0)
		{
			if (pSrc > ptr2)
			{
				return 0;
			}
			while (*pSrc == 0)
			{
				num += 255;
				if (++pSrc > ptr2)
				{
					return 0;
				}
			}
			num += (uint)(*(pSrc++) + 15);
		}
		if (ptr3 - pDst < num + 3 || ptr2 - pSrc < num + 4)
		{
			return 0;
		}
		*(int*)pDst = *(int*)pSrc;
		pDst += 4;
		pSrc += 4;
		if (--num != 0)
		{
			while (num >= 4)
			{
				*(int*)pDst = *(int*)pSrc;
				pDst += 4;
				pSrc += 4;
				num -= 4;
			}
		}
		while (num-- != 0)
		{
			*(pDst++) = *(pSrc++);
		}
		goto IL_01d3;
		IL_026c:
		if (ptr3 - pDst < num || ptr2 - pSrc < num + 1)
		{
			return 0;
		}
		while (num-- != 0)
		{
			*(pDst++) = *(pSrc++);
		}
		num = *(pSrc++);
		goto IL_02ba;
		IL_02ba:
		byte* ptr4;
		if (num >= 64)
		{
			ptr4 = pDst - *(pSrc++) * 8 - ((num / 4) & 7) - 1;
			num = num / 32 - 1;
			if (ptr4 < ptr || ptr3 - pDst < num + 2)
			{
				return 0;
			}
			*(pDst++) = *(ptr4++);
			*(pDst++) = *(ptr4++);
			while (num-- != 0)
			{
				*(pDst++) = *(ptr4++);
			}
		}
		else if (num >= 32)
		{
			num &= 0x1Fu;
			if (num == 0)
			{
				if (pSrc > ptr2)
				{
					return 0;
				}
				while (*pSrc == 0)
				{
					num += 255;
					if (++pSrc > ptr2)
					{
						return 0;
					}
				}
				num += (uint)(*(pSrc++) + 31);
			}
			ptr4 = pDst - *(ushort*)pSrc / 4 - 1;
			pSrc += 2;
			if (ptr4 < ptr || ptr3 - pDst < num + 2)
			{
				return 0;
			}
			if (num >= 6 && pDst - ptr4 >= 4)
			{
				*(int*)pDst = *(int*)ptr4;
				pDst += 4;
				ptr4 += 4;
				for (num -= 2; num >= 4; num -= 4)
				{
					*(int*)pDst = *(int*)ptr4;
					pDst += 4;
					ptr4 += 4;
				}
			}
			else
			{
				*(pDst++) = *(ptr4++);
				*(pDst++) = *(ptr4++);
			}
			while (num-- != 0)
			{
				*(pDst++) = *(ptr4++);
			}
		}
		else if (num >= 16)
		{
			ptr4 = pDst - ((num & 8) << 11);
			num &= 7u;
			if (num == 0)
			{
				if (pSrc > ptr2)
				{
					return 0;
				}
				while (*pSrc == 0)
				{
					num += 255;
					if (++pSrc > ptr2)
					{
						return 0;
					}
				}
				num += (uint)(*(pSrc++) + 7);
			}
			ptr4 -= *(ushort*)pSrc / 4;
			pSrc += 2;
			if (ptr4 == pDst)
			{
				*pszDst = (int)(pDst - ptr);
				return (pSrc == ptr2) ? 1 : 0;
			}
			ptr4 -= 16384;
			if (ptr4 < ptr || ptr3 - pDst < num + 2)
			{
				return 0;
			}
			if (num >= 6 && pDst - ptr4 >= 4)
			{
				*(int*)pDst = *(int*)ptr4;
				pDst += 4;
				ptr4 += 4;
				for (num -= 2; num >= 4; num -= 4)
				{
					*(int*)pDst = *(int*)ptr4;
					pDst += 4;
					ptr4 += 4;
				}
			}
			else
			{
				*(pDst++) = *(ptr4++);
				*(pDst++) = *(ptr4++);
			}
			while (num-- != 0)
			{
				*(pDst++) = *(ptr4++);
			}
		}
		else
		{
			ptr4 = pDst - *(pSrc++) * 4 - num / 4 - 1;
			*(pDst++) = *(ptr4++);
			*(pDst++) = *(ptr4++);
			if (ptr4 < ptr || ptr3 - pDst < 2)
			{
				return 0;
			}
		}
		goto IL_0254;
		IL_01d3:
		num = *(pSrc++);
		if (num >= 16)
		{
			goto IL_02ba;
		}
		ptr4 = pDst - *(pSrc++) * 4 - num / 4 - 2049;
		if (ptr4 < ptr || ptr3 - pDst < 3)
		{
			return 0;
		}
		*(pDst++) = *(ptr4++);
		*(pDst++) = *(ptr4++);
		*(pDst++) = *(ptr4++);
		goto IL_0254;
		IL_0254:
		num = pSrc[-2] & 3u;
		if (num == 0)
		{
			goto IL_00d6;
		}
		goto IL_026c;
	}

	public unsafe static byte[] Compress(byte[] src)
	{
		int num = src.Length;
		byte[] array = new byte[num];
		int num2 = 0;
		fixed (byte* ptr3 = src)
		{
			fixed (byte* ptr = array)
			{
				byte* ptr2 = ptr;
				if (num > 13)
				{
					num = CompressData(ptr3, num, ptr, &num2, array);
					ptr2 = ptr + num2;
				}
				if (num > 0)
				{
					byte* ptr4 = ptr3 + src.Length - num;
					if (ptr2 == ptr && num <= 238)
					{
						*(ptr2++) = (byte)(num + 17);
					}
					else if (num <= 3)
					{
						byte* num3 = ptr2 + -2;
						*num3 |= (byte)num;
					}
					else if (num <= 18)
					{
						*(ptr2++) = (byte)(num - 3);
					}
					else
					{
						ptr2++;
						int num4 = num - 18;
						if (num4 > 255)
						{
							ulong num5 = (ulong)(2155905153u * (num4 - 1));
							int num6 = (int)(num5 >> 39);
							ptr2 += num6;
							for (int i = 0; i < num6; i++)
							{
								num4 -= 255;
							}
						}
						*(ptr2++) = (byte)num4;
					}
					for (int j = 0; j < num; j++)
					{
						*(ptr2++) = *(ptr4++);
					}
				}
				*(ptr2++) = 17;
				ptr2 += 2;
				num2 = (int)(ptr2 - ptr);
			}
		}
		byte[] array2 = new byte[num2];
		for (int k = 0; k < num2; k++)
		{
			array2[k] = array[k];
		}
		return array2;
	}

	private unsafe static int CompressData(byte* pSrc, int szSrc, byte* pDst, int* pszDst, byte[] dstBuf)
	{
		byte*[] array = new byte*[16384];
		byte* ptr = pDst;
		byte* ptr2 = pSrc + 4;
		byte* ptr3 = pSrc;
		byte* ptr4 = pSrc + szSrc;
		do
		{
			int num = (((((ptr2[3] << 6) ^ ptr2[2]) << 5) ^ ptr2[1]) << 5) ^ *ptr2;
			num += num << 5;
			num = (num >> 5) & 0x3FFF;
			byte* ptr5 = array[num];
			if (ptr5 >= pSrc)
			{
				szSrc = (int)(ptr2 - ptr5);
				if (szSrc != 0 && szSrc <= 49151)
				{
					if (szSrc <= 2048 || ptr5[3] == ptr2[3])
					{
						goto IL_010d;
					}
					num &= 0x7FF;
					num ^= 0x201F;
					ptr5 = array[num];
					if (ptr5 >= pSrc)
					{
						szSrc = (int)(ptr2 - ptr5);
						if (szSrc != 0 && szSrc <= 49151 && (szSrc <= 2048 || ptr5[3] == ptr2[3]))
						{
							goto IL_010d;
						}
					}
				}
			}
			goto IL_04d1;
			IL_010d:
			if (*ptr5 != *ptr2 || ptr5[1] != ptr2[1] || ptr5[2] != ptr2[2])
			{
				goto IL_04d1;
			}
			array[num] = ptr2;
			int num2 = (int)(ptr2 - ptr3);
			if (num2 != 0)
			{
				if (num2 <= 3)
				{
					byte* num3 = ptr + -2;
					*num3 |= (byte)num2;
				}
				else if (num2 <= 18)
				{
					*(ptr++) = (byte)(num2 - 3);
				}
				else
				{
					*(ptr++) = 0;
					int num4 = num2 - 18;
					if (num4 > 255)
					{
						ulong num5 = (ulong)(2155905153u * (num4 - 1));
						int num6 = (int)(num5 >> 39);
						ptr += num6;
						for (int i = 0; i < num6; i++)
						{
							num4 -= 255;
						}
					}
					*(ptr++) = (byte)num4;
				}
				for (int j = 0; j < num2; j++)
				{
					*(ptr++) = *(ptr3++);
				}
			}
			ptr2 += 3;
			if (*(ptr2++) == ptr5[3] && *(ptr2++) == ptr5[4] && *(ptr2++) == ptr5[5] && *(ptr2++) == ptr5[6] && *(ptr2++) == ptr5[7] && *(ptr2++) == ptr5[8])
			{
				for (ptr5 += 9; ptr2 < ptr4 && *ptr5 == *ptr2; ptr2++)
				{
					ptr5++;
				}
				num2 = (int)(ptr2 - ptr3);
				if (szSrc <= 16384)
				{
					szSrc--;
					if (num2 <= 33)
					{
						*(ptr++) = (byte)((uint)(num2 - 2) | 0x20u);
					}
					else
					{
						*(ptr++) = 32;
						int num7 = num2 - 33;
						if (num7 > 255)
						{
							ulong num8 = (ulong)(2155905153u * (num7 - 1));
							int num9 = (int)(num8 >> 39);
							ptr += num9;
							for (int k = 0; k < num9; k++)
							{
								num7 -= 255;
							}
						}
						*(ptr++) = (byte)num7;
					}
				}
				else
				{
					szSrc -= 16384;
					if (num2 <= 9)
					{
						*(ptr++) = (byte)(((uint)(szSrc >> 11) & 8u) | (uint)(num2 - 2) | 0x10u);
					}
					else
					{
						*(ptr++) = (byte)(((uint)(szSrc >> 11) & 8u) | 0x10u);
						int num10 = num2 - 9;
						if (num10 > 255)
						{
							ulong num11 = (ulong)(2155905153u * (num10 - 1));
							int num12 = (int)(num11 >> 39);
							ptr += num12;
							for (int l = 0; l < num12; l++)
							{
								num10 -= 255;
							}
						}
						*(ptr++) = (byte)num10;
					}
				}
				*(ptr++) = (byte)(szSrc << 2);
				*(ptr++) = (byte)(szSrc >> 6);
			}
			else
			{
				num2 = (int)(--ptr2 - ptr3);
				if (szSrc <= 2048)
				{
					szSrc--;
					*(ptr++) = (byte)((num2 + 7 << 5) | ((szSrc & 7) << 2));
					*(ptr++) = (byte)(szSrc >> 3);
				}
				else if (szSrc <= 16384)
				{
					*(ptr++) = (byte)((uint)(num2 - 2) | 0x20u);
					szSrc--;
					*(ptr++) = (byte)(szSrc << 2);
					*(ptr++) = (byte)(szSrc >> 6);
				}
				else
				{
					szSrc -= 16384;
					*(ptr++) = (byte)(((uint)(szSrc >> 11) & 8u) | (uint)(num2 - 2) | 0x10u);
					*(ptr++) = (byte)(szSrc << 2);
					*(ptr++) = (byte)(szSrc >> 6);
				}
			}
			ptr3 = ptr2;
			continue;
			IL_04d1:
			array[num] = ptr2++;
		}
		while (ptr2 < ptr4 - 13);
		*pszDst = (int)(ptr - pDst);
		return (int)(ptr4 - ptr3);
	}
}
