using System;

namespace mtapi.mt5;

internal class vAES
{
	private int m_nCipherRnd;

	private uint[] m_Ks = new uint[64];

	private uint[] m_Ke = new uint[64];

	private uint[,] s_tabIT = new uint[4, 256];

	private uint[,] s_tabFT = new uint[4, 256];

	private uint[] s_tabIB = new uint[256];

	private uint[] s_tabSB = new uint[256];

	public vAES()
	{
		m_nCipherRnd = 0;
		Array.Clear(m_Ks, 0, 64);
		Array.Clear(m_Ke, 0, 64);
	}

	private byte[] EncryptBlock(byte[] data)
	{
		uint[] array = new uint[4];
		uint[] array2 = new uint[4];
		array[0] = m_Ks[0] ^ BitConverter.ToUInt32(data, 0);
		array[1] = m_Ks[1] ^ BitConverter.ToUInt32(data, 4);
		array[2] = m_Ks[2] ^ BitConverter.ToUInt32(data, 8);
		array[3] = m_Ks[3] ^ BitConverter.ToUInt32(data, 12);
		array2[0] = s_tabFT[0, array[0] & 0xFF] ^ s_tabFT[1, (array[1] >> 8) & 0xFF] ^ s_tabFT[2, (array[2] >> 16) & 0xFF] ^ s_tabFT[3, (array[3] >> 24) & 0xFF] ^ m_Ks[4];
		array2[1] = s_tabFT[0, array[1] & 0xFF] ^ s_tabFT[1, (array[2] >> 8) & 0xFF] ^ s_tabFT[2, (array[3] >> 16) & 0xFF] ^ s_tabFT[3, (array[0] >> 24) & 0xFF] ^ m_Ks[5];
		array2[2] = s_tabFT[0, array[2] & 0xFF] ^ s_tabFT[1, (array[3] >> 8) & 0xFF] ^ s_tabFT[2, (array[0] >> 16) & 0xFF] ^ s_tabFT[3, (array[1] >> 24) & 0xFF] ^ m_Ks[6];
		array2[3] = s_tabFT[0, array[3] & 0xFF] ^ s_tabFT[1, (array[0] >> 8) & 0xFF] ^ s_tabFT[2, (array[1] >> 16) & 0xFF] ^ s_tabFT[3, (array[2] >> 24) & 0xFF] ^ m_Ks[7];
		array2.CopyTo(array, 0);
		int i;
		for (i = 0; i < m_nCipherRnd - 2; i += 2)
		{
			array2[0] = s_tabFT[0, array[0] & 0xFF] ^ s_tabFT[1, (array[1] >> 8) & 0xFF] ^ s_tabFT[2, (array[2] >> 16) & 0xFF] ^ s_tabFT[3, (array[3] >> 24) & 0xFF] ^ m_Ks[i * 4 + 8];
			array2[1] = s_tabFT[0, array[1] & 0xFF] ^ s_tabFT[1, (array[2] >> 8) & 0xFF] ^ s_tabFT[2, (array[3] >> 16) & 0xFF] ^ s_tabFT[3, (array[0] >> 24) & 0xFF] ^ m_Ks[i * 4 + 9];
			array2[2] = s_tabFT[0, array[2] & 0xFF] ^ s_tabFT[1, (array[3] >> 8) & 0xFF] ^ s_tabFT[2, (array[0] >> 16) & 0xFF] ^ s_tabFT[3, (array[1] >> 24) & 0xFF] ^ m_Ks[i * 4 + 10];
			array2[3] = s_tabFT[0, array[3] & 0xFF] ^ s_tabFT[1, (array[0] >> 8) & 0xFF] ^ s_tabFT[2, (array[1] >> 16) & 0xFF] ^ s_tabFT[3, (array[2] >> 24) & 0xFF] ^ m_Ks[i * 4 + 11];
			array2.CopyTo(array, 0);
			array2[0] = s_tabFT[0, array[0] & 0xFF] ^ s_tabFT[1, (array[1] >> 8) & 0xFF] ^ s_tabFT[2, (array[2] >> 16) & 0xFF] ^ s_tabFT[3, (array[3] >> 24) & 0xFF] ^ m_Ks[i * 4 + 12];
			array2[1] = s_tabFT[0, array[1] & 0xFF] ^ s_tabFT[1, (array[2] >> 8) & 0xFF] ^ s_tabFT[2, (array[3] >> 16) & 0xFF] ^ s_tabFT[3, (array[0] >> 24) & 0xFF] ^ m_Ks[i * 4 + 13];
			array2[2] = s_tabFT[0, array[2] & 0xFF] ^ s_tabFT[1, (array[3] >> 8) & 0xFF] ^ s_tabFT[2, (array[0] >> 16) & 0xFF] ^ s_tabFT[3, (array[1] >> 24) & 0xFF] ^ m_Ks[i * 4 + 14];
			array2[3] = s_tabFT[0, array[3] & 0xFF] ^ s_tabFT[1, (array[0] >> 8) & 0xFF] ^ s_tabFT[2, (array[1] >> 16) & 0xFF] ^ s_tabFT[3, (array[2] >> 24) & 0xFF] ^ m_Ks[i * 4 + 15];
			array2.CopyTo(array, 0);
		}
		byte[] array3 = new byte[16];
		BitConverter.GetBytes(s_tabSB[array[0] & 0xFF] ^ (s_tabSB[(array[1] >> 8) & 0xFF] << 8) ^ (s_tabSB[(array[2] >> 16) & 0xFF] << 16) ^ (s_tabSB[(array[3] >> 24) & 0xFF] << 24) ^ m_Ks[i * 4 + 8]).CopyTo(array3, 0);
		BitConverter.GetBytes(s_tabSB[array[1] & 0xFF] ^ (s_tabSB[(array[2] >> 8) & 0xFF] << 8) ^ (s_tabSB[(array[3] >> 16) & 0xFF] << 16) ^ (s_tabSB[(array[0] >> 24) & 0xFF] << 24) ^ m_Ks[i * 4 + 9]).CopyTo(array3, 4);
		BitConverter.GetBytes(s_tabSB[array[2] & 0xFF] ^ (s_tabSB[(array[3] >> 8) & 0xFF] << 8) ^ (s_tabSB[(array[0] >> 16) & 0xFF] << 16) ^ (s_tabSB[(array[1] >> 24) & 0xFF] << 24) ^ m_Ks[i * 4 + 10]).CopyTo(array3, 8);
		BitConverter.GetBytes(s_tabSB[array[3] & 0xFF] ^ (s_tabSB[(array[0] >> 8) & 0xFF] << 8) ^ (s_tabSB[(array[1] >> 16) & 0xFF] << 16) ^ (s_tabSB[(array[2] >> 24) & 0xFF] << 24) ^ m_Ks[i * 4 + 11]).CopyTo(array3, 12);
		return array3;
	}

	private byte[] DecryptBlock(byte[] data)
	{
		uint[] array = new uint[4];
		uint[] array2 = new uint[4];
		array[0] = m_Ke[0] ^ BitConverter.ToUInt32(data, 0);
		array[1] = m_Ke[1] ^ BitConverter.ToUInt32(data, 4);
		array[2] = m_Ke[2] ^ BitConverter.ToUInt32(data, 8);
		array[3] = m_Ke[3] ^ BitConverter.ToUInt32(data, 12);
		array2[0] = s_tabIT[0, array[0] & 0xFF] ^ s_tabIT[1, (array[3] >> 8) & 0xFF] ^ s_tabIT[2, (array[2] >> 16) & 0xFF] ^ s_tabIT[3, (array[1] >> 24) & 0xFF] ^ m_Ke[4];
		array2[1] = s_tabIT[0, array[1] & 0xFF] ^ s_tabIT[1, (array[0] >> 8) & 0xFF] ^ s_tabIT[2, (array[3] >> 16) & 0xFF] ^ s_tabIT[3, (array[2] >> 24) & 0xFF] ^ m_Ke[5];
		array2[2] = s_tabIT[0, array[2] & 0xFF] ^ s_tabIT[1, (array[1] >> 8) & 0xFF] ^ s_tabIT[2, (array[0] >> 16) & 0xFF] ^ s_tabIT[3, (array[3] >> 24) & 0xFF] ^ m_Ke[6];
		array2[3] = s_tabIT[0, array[3] & 0xFF] ^ s_tabIT[1, (array[2] >> 8) & 0xFF] ^ s_tabIT[2, (array[1] >> 16) & 0xFF] ^ s_tabIT[3, (array[0] >> 24) & 0xFF] ^ m_Ke[7];
		array2.CopyTo(array, 0);
		int i;
		for (i = 0; i < m_nCipherRnd - 2; i += 2)
		{
			array2[0] = s_tabIT[0, array[0] & 0xFF] ^ s_tabIT[1, (array[3] >> 8) & 0xFF] ^ s_tabIT[2, (array[2] >> 16) & 0xFF] ^ s_tabIT[3, (array[1] >> 24) & 0xFF] ^ m_Ke[i * 4 + 8];
			array2[1] = s_tabIT[0, array[1] & 0xFF] ^ s_tabIT[1, (array[0] >> 8) & 0xFF] ^ s_tabIT[2, (array[3] >> 16) & 0xFF] ^ s_tabIT[3, (array[2] >> 24) & 0xFF] ^ m_Ke[i * 4 + 9];
			array2[2] = s_tabIT[0, array[2] & 0xFF] ^ s_tabIT[1, (array[1] >> 8) & 0xFF] ^ s_tabIT[2, (array[0] >> 16) & 0xFF] ^ s_tabIT[3, (array[3] >> 24) & 0xFF] ^ m_Ke[i * 4 + 10];
			array2[3] = s_tabIT[0, array[3] & 0xFF] ^ s_tabIT[1, (array[2] >> 8) & 0xFF] ^ s_tabIT[2, (array[1] >> 16) & 0xFF] ^ s_tabIT[3, (array[0] >> 24) & 0xFF] ^ m_Ke[i * 4 + 11];
			array2.CopyTo(array, 0);
			array2[0] = s_tabIT[0, array[0] & 0xFF] ^ s_tabIT[1, (array[3] >> 8) & 0xFF] ^ s_tabIT[2, (array[2] >> 16) & 0xFF] ^ s_tabIT[3, (array[1] >> 24) & 0xFF] ^ m_Ke[i * 4 + 12];
			array2[1] = s_tabIT[0, array[1] & 0xFF] ^ s_tabIT[1, (array[0] >> 8) & 0xFF] ^ s_tabIT[2, (array[3] >> 16) & 0xFF] ^ s_tabIT[3, (array[2] >> 24) & 0xFF] ^ m_Ke[i * 4 + 13];
			array2[2] = s_tabIT[0, array[2] & 0xFF] ^ s_tabIT[1, (array[1] >> 8) & 0xFF] ^ s_tabIT[2, (array[0] >> 16) & 0xFF] ^ s_tabIT[3, (array[3] >> 24) & 0xFF] ^ m_Ke[i * 4 + 14];
			array2[3] = s_tabIT[0, array[3] & 0xFF] ^ s_tabIT[1, (array[2] >> 8) & 0xFF] ^ s_tabIT[2, (array[1] >> 16) & 0xFF] ^ s_tabIT[3, (array[0] >> 24) & 0xFF] ^ m_Ke[i * 4 + 15];
			array2.CopyTo(array, 0);
		}
		byte[] array3 = new byte[16];
		BitConverter.GetBytes(s_tabIB[array[0] & 0xFF] ^ (s_tabIB[(array[3] >> 8) & 0xFF] << 8) ^ (s_tabIB[(array[2] >> 16) & 0xFF] << 16) ^ (s_tabIB[(array[1] >> 24) & 0xFF] << 24) ^ m_Ke[i * 4 + 8]).CopyTo(array3, 0);
		BitConverter.GetBytes(s_tabIB[array[1] & 0xFF] ^ (s_tabIB[(array[0] >> 8) & 0xFF] << 8) ^ (s_tabIB[(array[3] >> 16) & 0xFF] << 16) ^ (s_tabIB[(array[2] >> 24) & 0xFF] << 24) ^ m_Ke[i * 4 + 9]).CopyTo(array3, 4);
		BitConverter.GetBytes(s_tabIB[array[2] & 0xFF] ^ (s_tabIB[(array[1] >> 8) & 0xFF] << 8) ^ (s_tabIB[(array[0] >> 16) & 0xFF] << 16) ^ (s_tabIB[(array[3] >> 24) & 0xFF] << 24) ^ m_Ke[i * 4 + 10]).CopyTo(array3, 8);
		BitConverter.GetBytes(s_tabIB[array[3] & 0xFF] ^ (s_tabIB[(array[2] >> 8) & 0xFF] << 8) ^ (s_tabIB[(array[1] >> 16) & 0xFF] << 16) ^ (s_tabIB[(array[0] >> 24) & 0xFF] << 24) ^ m_Ke[i * 4 + 11]).CopyTo(array3, 12);
		return array3;
	}

	private uint upr(uint x)
	{
		return (x << 8) | (x >> 24);
	}

	public void GenerateTables()
	{
		byte[] array = new byte[256];
		byte[] array2 = new byte[256];
		array[0] = 0;
		byte b = 1;
		for (int i = 0; i < 256; i++)
		{
			uint num = b;
			array[num] = (byte)i;
			array2[i] = b;
			b ^= (byte)((num << 1) ^ (int)(((b & 0x80u) != 0) ? 27u : 0u));
		}
		array2[255] = 0;
		for (int j = 0; j < 256; j++)
		{
			byte b2 = array2[255 - array[j]];
			b = (byte)((uint)((((((((b2 >> 1) ^ b2) >> 1) ^ b2) >> 1) ^ b2) >> 4) ^ (((((((b2 << 1) ^ b2) << 1) ^ b2) << 1) ^ b2) << 1) ^ b2) ^ 0x63u);
			s_tabSB[j] = b;
			s_tabIB[b] = (uint)j;
		}
		for (int k = 0; k < 256; k++)
		{
			byte b3 = (byte)s_tabSB[k];
			byte b4 = (byte)(b3 << 1);
			if ((b3 & 0x80u) != 0)
			{
				b4 = (byte)(b4 ^ 0x1Bu);
			}
			uint num2 = (uint)(((b3 ^ b4) << 24) | (b3 << 16) | (b3 << 8) | b4);
			s_tabFT[0, k] = num2;
			num2 = upr(num2);
			s_tabFT[1, k] = num2;
			num2 = upr(num2);
			s_tabFT[2, k] = num2;
			num2 = upr(num2);
			s_tabFT[3, k] = num2;
			num2 = 0u;
			byte b5 = (byte)s_tabIB[k];
			if (b5 != 0)
			{
				num2 = (uint)((array2[(array[b5] + 104) % 255] << 24) ^ (array2[(array[b5] + 238) % 255] << 16) ^ (array2[(array[b5] + 199) % 255] << 8) ^ array2[(array[b5] + 223) % 255]);
			}
			s_tabIT[0, k] = num2;
			num2 = upr(num2);
			s_tabIT[1, k] = num2;
			num2 = upr(num2);
			s_tabIT[2, k] = num2;
			num2 = upr(num2);
			s_tabIT[3, k] = num2;
		}
	}

	private uint bKs(int index)
	{
		uint num = m_Ks[index / 4];
		return (index % 4) switch
		{
			0 => num & 0xFFu, 
			1 => (num >> 8) & 0xFFu, 
			2 => (num >> 16) & 0xFFu, 
			3 => (num >> 24) & 0xFFu, 
			_ => 0u, 
		};
	}

	public void EncodeKey(byte[] key, int szKey)
	{
		if (szKey > 256)
		{
			return;
		}
		if (s_tabSB[0] == 0)
		{
			GenerateTables();
		}
		for (int i = 0; i < szKey / 32; i++)
		{
			m_Ks[i] = BitConverter.ToUInt32(key, i * 4);
		}
		byte b = 1;
		int num;
		switch (szKey)
		{
		case 128:
		{
			for (int l = 0; l < 2; l++)
			{
				m_Ks[l * 20 + 4] = (((((s_tabSB[bKs(l * 80 + 12)] << 8) ^ s_tabSB[bKs(l * 80 + 15)]) << 8) ^ s_tabSB[bKs(l * 80 + 14)]) << 8) ^ s_tabSB[bKs(l * 80 + 13)] ^ m_Ks[l * 20] ^ b;
				m_Ks[l * 20 + 5] = m_Ks[l * 20 + 1] ^ m_Ks[l * 20 + 4];
				m_Ks[l * 20 + 6] = m_Ks[l * 20 + 1] ^ m_Ks[l * 20 + 2] ^ m_Ks[l * 20 + 4];
				m_Ks[l * 20 + 7] = m_Ks[l * 20 + 3] ^ m_Ks[l * 20 + 6];
				uint num2 = b;
				b = (byte)((num2 << 1) ^ (int)(((b & 0x80u) != 0) ? 27u : 0u));
				m_Ks[l * 20 + 8] = (((((s_tabSB[bKs(l * 80 + 28)] << 8) ^ s_tabSB[bKs(l * 80 + 31)]) << 8) ^ s_tabSB[bKs(l * 80 + 30)]) << 8) ^ s_tabSB[bKs(l * 80 + 29)] ^ m_Ks[l * 20 + 4] ^ b;
				m_Ks[l * 20 + 9] = m_Ks[l * 20 + 5] ^ m_Ks[l * 20 + 8];
				m_Ks[l * 20 + 10] = m_Ks[l * 20 + 5] ^ m_Ks[l * 20 + 6] ^ m_Ks[l * 20 + 8];
				m_Ks[l * 20 + 11] = m_Ks[l * 20 + 7] ^ m_Ks[l * 20 + 10];
				num2 = b;
				b = (byte)((num2 << 1) ^ (int)(((b & 0x80u) != 0) ? 27u : 0u));
				m_Ks[l * 20 + 12] = (((((s_tabSB[bKs(l * 80 + 44)] << 8) ^ s_tabSB[bKs(l * 80 + 47)]) << 8) ^ s_tabSB[bKs(l * 80 + 46)]) << 8) ^ s_tabSB[bKs(l * 80 + 45)] ^ m_Ks[l * 20 + 8] ^ b;
				m_Ks[l * 20 + 13] = m_Ks[l * 20 + 9] ^ m_Ks[l * 20 + 12];
				m_Ks[l * 20 + 14] = m_Ks[l * 20 + 9] ^ m_Ks[l * 20 + 10] ^ m_Ks[l * 20 + 12];
				m_Ks[l * 20 + 15] = m_Ks[l * 20 + 11] ^ m_Ks[l * 20 + 14];
				num2 = b;
				b = (byte)((num2 << 1) ^ (int)(((b & 0x80u) != 0) ? 27u : 0u));
				m_Ks[l * 20 + 16] = (((((s_tabSB[bKs(l * 80 + 60)] << 8) ^ s_tabSB[bKs(l * 80 + 63)]) << 8) ^ s_tabSB[bKs(l * 80 + 62)]) << 8) ^ s_tabSB[bKs(l * 80 + 61)] ^ m_Ks[l * 20 + 12] ^ b;
				m_Ks[l * 20 + 17] = m_Ks[l * 20 + 13] ^ m_Ks[l * 20 + 16];
				m_Ks[l * 20 + 18] = m_Ks[l * 20 + 13] ^ m_Ks[l * 20 + 14] ^ m_Ks[l * 20 + 16];
				m_Ks[l * 20 + 19] = m_Ks[l * 20 + 15] ^ m_Ks[l * 20 + 18];
				num2 = b;
				b = (byte)((num2 << 1) ^ (int)(((b & 0x80u) != 0) ? 27u : 0u));
				m_Ks[l * 20 + 20] = (((((s_tabSB[bKs(l * 80 + 76)] << 8) ^ s_tabSB[bKs(l * 80 + 79)]) << 8) ^ s_tabSB[bKs(l * 80 + 78)]) << 8) ^ s_tabSB[bKs(l * 80 + 77)] ^ m_Ks[l * 20 + 16] ^ b;
				m_Ks[l * 20 + 21] = m_Ks[l * 20 + 17] ^ m_Ks[l * 20 + 20];
				m_Ks[l * 20 + 22] = m_Ks[l * 20 + 17] ^ m_Ks[l * 20 + 18] ^ m_Ks[l * 20 + 20];
				m_Ks[l * 20 + 23] = m_Ks[l * 20 + 19] ^ m_Ks[l * 20 + 22];
				num2 = b;
				b = (byte)((num2 << 1) ^ (int)(((b & 0x80u) != 0) ? 27u : 0u));
			}
			m_nCipherRnd = 10;
			num = 160;
			break;
		}
		case 196:
		{
			for (int k = 0; k < 2; k++)
			{
				m_Ks[k * 24 + 6] = (((((s_tabSB[bKs(k * 96 + 20)] << 8) ^ s_tabSB[bKs(k * 96 + 23)]) << 8) ^ s_tabSB[bKs(k * 96 + 22)]) << 8) ^ s_tabSB[bKs(k * 96 + 21)] ^ m_Ks[k * 24] ^ b;
				m_Ks[k * 24 + 7] = m_Ks[k * 24 + 1] ^ m_Ks[k * 24 + 6];
				m_Ks[k * 24 + 8] = m_Ks[k * 24 + 1] ^ m_Ks[k * 24 + 2] ^ m_Ks[k * 24 + 6];
				m_Ks[k * 24 + 9] = m_Ks[k * 24 + 3] ^ m_Ks[k * 24 + 8];
				m_Ks[k * 24 + 10] = m_Ks[k * 24 + 3] ^ m_Ks[k * 24 + 4] ^ m_Ks[k * 24 + 8];
				m_Ks[k * 24 + 11] = m_Ks[k * 24 + 5] ^ m_Ks[k * 24 + 10];
				b <<= 1;
				m_Ks[k * 24 + 12] = (((((s_tabSB[bKs(k * 96 + 44)] << 8) ^ s_tabSB[bKs(k * 96 + 47)]) << 8) ^ s_tabSB[bKs(k * 96 + 46)]) << 8) ^ s_tabSB[bKs(k * 96 + 45)] ^ m_Ks[k * 24 + 6] ^ b;
				m_Ks[k * 24 + 13] = m_Ks[k * 24 + 7] ^ m_Ks[k * 24 + 12];
				m_Ks[k * 24 + 14] = m_Ks[k * 24 + 7] ^ m_Ks[k * 24 + 8] ^ m_Ks[k * 24 + 12];
				m_Ks[k * 24 + 15] = m_Ks[k * 24 + 9] ^ m_Ks[k * 24 + 14];
				m_Ks[k * 24 + 16] = m_Ks[k * 24 + 9] ^ m_Ks[k * 24 + 10] ^ m_Ks[k * 24 + 14];
				m_Ks[k * 24 + 17] = m_Ks[k * 24 + 11] ^ m_Ks[k * 24 + 16];
				b <<= 1;
				m_Ks[k * 24 + 18] = (((((s_tabSB[bKs(k * 96 + 68)] << 8) ^ s_tabSB[bKs(k * 96 + 71)]) << 8) ^ s_tabSB[bKs(k * 96 + 70)]) << 8) ^ s_tabSB[bKs(k * 96 + 69)] ^ m_Ks[k * 24 + 12] ^ b;
				m_Ks[k * 24 + 19] = m_Ks[k * 24 + 13] ^ m_Ks[k * 24 + 18];
				m_Ks[k * 24 + 20] = m_Ks[k * 24 + 13] ^ m_Ks[k * 24 + 14] ^ m_Ks[k * 24 + 18];
				m_Ks[k * 24 + 21] = m_Ks[k * 24 + 15] ^ m_Ks[k * 24 + 20];
				m_Ks[k * 24 + 22] = m_Ks[k * 24 + 15] ^ m_Ks[k * 24 + 16] ^ m_Ks[k * 24 + 20];
				m_Ks[k * 24 + 23] = m_Ks[k * 24 + 17] ^ m_Ks[k * 24 + 22];
				b <<= 1;
				m_Ks[k * 24 + 24] = (((((s_tabSB[bKs(k * 96 + 92)] << 8) ^ s_tabSB[bKs(k * 96 + 95)]) << 8) ^ s_tabSB[bKs(k * 96 + 94)]) << 8) ^ s_tabSB[bKs(k * 96 + 93)] ^ m_Ks[k * 24 + 18] ^ b;
				m_Ks[k * 24 + 25] = m_Ks[k * 24 + 19] ^ m_Ks[k * 24 + 18];
				m_Ks[k * 24 + 26] = m_Ks[k * 24 + 19] ^ m_Ks[k * 24 + 20] ^ m_Ks[k * 24 + 18];
				m_Ks[k * 24 + 27] = m_Ks[k * 24 + 21] ^ m_Ks[k * 24 + 26];
				m_Ks[k * 24 + 28] = m_Ks[k * 24 + 21] ^ m_Ks[k * 24 + 22] ^ m_Ks[k * 24 + 26];
				m_Ks[k * 24 + 29] = m_Ks[k * 24 + 23] ^ m_Ks[k * 24 + 28];
				b <<= 1;
			}
			m_nCipherRnd = 12;
			num = 192;
			break;
		}
		case 256:
		{
			for (int j = 0; j < 7; j++)
			{
				m_Ks[j * 8 + 8] = (((((s_tabSB[bKs(j * 32 + 28)] << 8) ^ s_tabSB[bKs(j * 32 + 31)]) << 8) ^ s_tabSB[bKs(j * 32 + 30)]) << 8) ^ s_tabSB[bKs(j * 32 + 29)] ^ m_Ks[j * 8] ^ b;
				m_Ks[j * 8 + 9] = m_Ks[j * 8 + 1] ^ m_Ks[j * 8 + 8];
				m_Ks[j * 8 + 10] = m_Ks[j * 8 + 1] ^ m_Ks[j * 8 + 2] ^ m_Ks[j * 8 + 8];
				m_Ks[j * 8 + 11] = m_Ks[j * 8 + 3] ^ m_Ks[j * 8 + 10];
				b <<= 1;
				m_Ks[j * 8 + 12] = (((((s_tabSB[bKs(j * 32 + 44)] << 8) ^ s_tabSB[bKs(j * 32 + 47)]) << 8) ^ s_tabSB[bKs(j * 32 + 46)]) << 8) ^ s_tabSB[bKs(j * 32 + 45)] ^ m_Ks[j * 8 + 4];
				m_Ks[j * 8 + 13] = m_Ks[j * 8 + 5] ^ m_Ks[j * 8 + 12];
				m_Ks[j * 8 + 14] = m_Ks[j * 8 + 5] ^ m_Ks[j * 8 + 6] ^ m_Ks[j * 8 + 12];
				m_Ks[j * 8 + 15] = m_Ks[j * 8 + 7] ^ m_Ks[j * 8 + 14];
			}
			m_nCipherRnd = 14;
			num = 224;
			break;
		}
		default:
			m_nCipherRnd = 0;
			return;
		}
		m_Ke[0] = m_Ks[num / 4];
		m_Ke[1] = m_Ks[num / 4 + 1];
		m_Ke[2] = m_Ks[num / 4 + 2];
		m_Ke[3] = m_Ks[num / 4 + 3];
		int num3 = 0;
		int num4 = (m_nCipherRnd - 1) * 4;
		while (num4 > 0)
		{
			num += ((((uint)num4 & 3u) != 0) ? 1 : (-7)) * 4;
			m_Ke[num3 + 4] = s_tabIT[3, s_tabSB[bKs(num + 15)]] ^ s_tabIT[2, s_tabSB[bKs(num + 14)]] ^ s_tabIT[1, s_tabSB[bKs(num + 13)]] ^ s_tabIT[0, s_tabSB[bKs(num + 12)]];
			num4--;
			num3++;
		}
		m_Ke[num3 + 4] = m_Ks[num / 4 - 4];
		m_Ke[num3 + 5] = m_Ks[num / 4 - 3];
		m_Ke[num3 + 6] = m_Ks[num / 4 - 2];
		m_Ke[num3 + 7] = m_Ks[num / 4 - 1];
	}

	public byte[] EncryptData(byte[] data, byte[] key)
	{
		EncodeKey(key, key.Length * 8);
		byte[] array = new byte[(data.Length + 15) & -16];
		byte[] array2 = new byte[16];
		int num = 0;
		int num2 = 0;
		while (num2 < data.Length / 16)
		{
			for (int i = 0; i < 16; i++)
			{
				array2[i] ^= data[num + i];
			}
			array2 = EncryptBlock(array2);
			Array.Copy(array2, 0, array, num, 16);
			num2++;
			num += 16;
		}
		if (((uint)data.Length & 0xFu) != 0)
		{
			for (int j = 0; j < (data.Length & 0xF); j++)
			{
				array2[j] ^= data[num + j];
			}
			array2 = EncryptBlock(array2);
			Array.Copy(array2, 0, array, num, 16);
		}
		return array;
	}

	public byte[] DecryptData(byte[] data, byte[] key)
	{
		EncodeKey(key, key.Length * 8);
		byte[] array = new byte[data.Length];
		byte[] array2 = new byte[16];
		byte[] array3 = new byte[16];
		byte[] array4 = new byte[16];
		byte[] array5 = new byte[16];
		byte[] array6 = new byte[16];
		int num = 0;
		int num2 = data.Length / 16;
		while (num2 > 0)
		{
			if ((num2 & 1) == 0)
			{
				Array.Copy(data, num, array2, 0, 16);
				Array.Copy(data, num, array4, 0, 16);
				array4 = DecryptBlock(array4);
				for (int i = 0; i < 16; i++)
				{
					array6[i] = (byte)(array3[i] ^ array4[i]);
				}
			}
			else
			{
				Array.Copy(data, num, array3, 0, 16);
				Array.Copy(data, num, array5, 0, 16);
				array5 = DecryptBlock(array5);
				for (int j = 0; j < 16; j++)
				{
					array6[j] = (byte)(array2[j] ^ array5[j]);
				}
			}
			Array.Copy(array6, 0, array, num, 16);
			num2--;
			num += 16;
		}
		return array;
	}
}
