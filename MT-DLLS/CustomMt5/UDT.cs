using System;
using System.Runtime.InteropServices;

namespace mtapi.mt5;

internal class UDT
{
	public static T ReadStruct<T>(InBuf buf) where T : FromBufReader, new()
	{
		T val = new T();
		return (T)val.ReadFromBuf(buf);
	}

	public static void WriteStruct<T>(OutBuf buf) where T : ToBufWriter, new()
	{
		new T().WriteToBuf(buf);
	}

	public static T ReadStruct<T>(byte[] data, int offset, int size) where T : FromBufReader, new()
	{
		InBuf buf = new InBuf(data, offset);
		T val = new T();
		return (T)val.ReadFromBuf(buf);
	}

	public static byte[] GetBytes(AccountRequest obj)
	{
		int num = 1418;
		byte[] array = new byte[num];
		IntPtr intPtr = Marshal.AllocHGlobal(num);
		Marshal.StructureToPtr(obj, intPtr, fDeleteOld: false);
		Marshal.Copy(intPtr, array, 0, num);
		Marshal.FreeHGlobal(intPtr);
		return array;
	}

	public static byte[] GetBytes(TradeRequest req)
	{
		OutBuf outBuf = new OutBuf();
		req.WriteToBuf(outBuf);
		return outBuf.List.ToArray();
	}
}
