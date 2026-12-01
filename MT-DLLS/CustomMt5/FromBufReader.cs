using System;
using System.Text;

namespace mtapi.mt5;

public abstract class FromBufReader
{
	internal abstract object ReadFromBuf(InBuf buf);

	internal static string GetString(byte[] buf)
	{
		int num = 0;
		for (int i = 0; i < buf.Length && (buf[i] != 0 || buf[i + 1] != 0); i += 2)
		{
			num++;
		}
		byte[] array = new byte[num * 2];
		for (int j = 0; j < num * 2; j++)
		{
			array[j] = buf[j];
		}
		return Encoding.Unicode.GetString(array);
	}

	internal static byte[] GetBytes(string str, int size)
	{
		byte[] bytes = Encoding.Unicode.GetBytes(str ?? "");
		byte[] array = new byte[size];
		int length = Math.Min(bytes.Length, size - 2);
		Array.Copy(bytes, array, length);
		return array;
	}
}
