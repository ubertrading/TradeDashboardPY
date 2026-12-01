using System;
using System.Security.Cryptography;

namespace mtapi.mt5;

public class Crypt
{
	public static byte[] CryptKey = new byte[16]
	{
		65, 182, 127, 88, 56, 12, 240, 45, 123, 57,
		8, 254, 33, 187, 65, 88
	};

	private static byte[] _HardId = new byte[16];

	public static byte[] EasyCrypt(byte[] buf)
	{
		int num = 0;
		for (int i = 0; i < buf.Length; i++)
		{
			buf[i] ^= (byte)(num + CryptKey[i & 0xF]);
			num = buf[i];
		}
		return buf;
	}

	public static byte[] EasyDecrypt(byte[] buf)
	{
		int num = 0;
		for (int i = 0; i < buf.Length; i++)
		{
			int num2 = num;
			num = buf[i];
			buf[i] ^= (byte)(num2 + CryptKey[i & 0xF]);
		}
		return buf;
	}

	public static byte[] Encrypt(byte[] buf)
	{
		int num = 0;
		byte[] array = new byte[buf.Length];
		for (int i = 0; i < buf.Length; i++)
		{
			array[i] = (byte)(buf[i] ^ (num + CryptKey[i & 0xF]));
			num = array[i];
		}
		return buf;
	}

	public static byte[] Decrypt(byte[] buf)
	{
		int num = 0;
		byte[] array = new byte[buf.Length];
		for (int i = 0; i < buf.Length; i++)
		{
			array[i] = (byte)(buf[i] ^ (num + CryptKey[i & 0xF]));
			num = buf[i];
		}
		return array;
	}

	public static byte[] Encode(byte[] buf, byte[] key)
	{
		int num = 0;
		byte[] array = new byte[buf.Length];
		for (int i = 0; i < buf.Length; i++)
		{
			array[i] = (byte)(buf[i] ^ (num + key[i % key.Length]));
			num = array[i];
		}
		return array;
	}

	public static byte[] Decode(byte[] buf, byte[] key)
	{
		int num = 0;
		byte[] array = new byte[buf.Length];
		for (int i = 0; i < buf.Length; i++)
		{
			array[i] = (byte)(buf[i] ^ (num + key[i % key.Length]));
			num = buf[i];
		}
		return array;
	}

	private static void CreateHardId()
	{
		uint num = (uint)DateTime.Now.Ticks;
		byte[] array = new byte[256];
		for (int i = 0; i < 256; i++)
		{
			num = num * 214013 + 2531011;
			array[i] = (byte)((num >> 16) & 0xFFu);
		}
		MD5 mD = new MD5CryptoServiceProvider();
		_HardId = mD.ComputeHash(array);
		_HardId[0] = 0;
		for (int j = 1; j < 16; j++)
		{
			_HardId[0] += _HardId[j];
		}
	}

	public static byte[] GetHardId()
	{
		lock (_HardId)
		{
			if (_HardId[0] == 0 || _HardId[15] == 0)
			{
				CreateHardId();
			}
		}
		return _HardId;
	}
}
