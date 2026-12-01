using System;

namespace mtapi.mt5;

internal static class UDTSaver
{
	public static byte[] WriteCryptStruct<T>(T obj, int size) where T : ToBufWriter
	{
		OutBuf outBuf = new OutBuf();
		obj.WriteToBuf(outBuf);
		byte[] array = outBuf.ToArray();
		Crypt.EasyCrypt(array);
		if (array.Length != size)
		{
			throw new Exception($"Size mismatch: expected {size}, got {array.Length}");
		}
		return array;
	}

	public static byte[] WriteStruct<T>(T obj, int size) where T : ToBufWriter
	{
		OutBuf outBuf = new OutBuf();
		obj.WriteToBuf(outBuf);
		byte[] array = outBuf.ToArray();
		if (array.Length != size)
		{
			throw new Exception($"Size mismatch: expected {size}, got {array.Length}");
		}
		return array;
	}
}
