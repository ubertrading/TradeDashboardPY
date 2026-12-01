using System.Security.Cryptography;

namespace mtapi.mt5.Internal;

internal static class Fb80Key
{
	public static string MakePwPrefix10(string password)
	{
		return password + "MQ";
	}

	public static byte[] ComputeK(ulong nLogin, string pwPlusMQ)
	{
		pwPlusMQ = pwPlusMQ ?? "";
		byte[] array = new byte[8 + pwPlusMQ.Length * 2];
		for (int i = 0; i < 8; i++)
		{
			array[i] = (byte)((nLogin >> i * 8) & 0xFF);
		}
		for (int j = 0; j < pwPlusMQ.Length; j++)
		{
			ushort num = pwPlusMQ[j];
			array[8 + j * 2] = (byte)(num & 0xFFu);
			array[8 + j * 2 + 1] = (byte)((uint)(num >> 8) & 0xFFu);
		}
		using SHA256 sHA = SHA256.Create();
		return sHA.ComputeHash(array);
	}
}
