using System;
using System.Collections.Generic;
using System.Text;

namespace mtapi.mt5;

public class OutBuf
{
	internal List<byte> List;

	internal OutBuf()
	{
		List = new List<byte>();
	}

	internal OutBuf(byte[] bytes)
	{
		List = new List<byte>(bytes);
	}

	public void CreateHeader(byte type, int id, bool compressed)
	{
		byte[] array = new byte[9] { type, 0, 0, 0, 0, 0, 0, 0, 0 };
		BitConverter.GetBytes(List.Count).CopyTo(array, 1);
		BitConverter.GetBytes((ushort)id).CopyTo(array, 5);
		if (compressed)
		{
			BitConverter.GetBytes((ushort)3).CopyTo(array, 7);
		}
		else
		{
			BitConverter.GetBytes((ushort)2).CopyTo(array, 7);
		}
		List.InsertRange(0, array);
	}

	public byte[] ToArray()
	{
		return List.ToArray();
	}

	public void Add(byte b)
	{
		List.Add(b);
	}

	public void Add(ulong l)
	{
		Add(BitConverter.GetBytes(l));
	}

	public void Add(long l)
	{
		Add(BitConverter.GetBytes(l));
	}

	public void Add(int l)
	{
		Add(BitConverter.GetBytes(l));
	}

	public void Add(short l)
	{
		Add(BitConverter.GetBytes(l));
	}

	public void Add(ushort l)
	{
		Add(BitConverter.GetBytes(l));
	}

	public void Add(uint l)
	{
		Add(BitConverter.GetBytes(l));
	}

	public void Add(byte[] bytes)
	{
		List.AddRange(bytes);
	}

	internal void ByteToBuffer(byte v)
	{
		Add(v);
	}

	internal void LongToBuffer(uint v)
	{
		Add(v);
	}

	internal void IntToBuffer(int v)
	{
		Add(v);
	}

	internal void WordToBuffer(ushort v)
	{
		Add(v);
	}

	internal void LongLongToBuffer(long v)
	{
		Add(v);
	}

	internal void ULongLongToBuffer(ulong v)
	{
		Add(v);
	}

	internal void DataToBuffer(byte[] v)
	{
		Add(v);
	}

	internal void Add(string str, int len)
	{
		byte[] array = new byte[len * 4];
		if (str != null)
		{
			byte[] array2 = Encoding.Unicode.GetBytes(str);
			if (array2.Length > array.Length)
			{
				Array.Resize(ref array2, array.Length);
			}
			array2.CopyTo(array, 0);
		}
		Add(array);
	}

	internal void Add(double price)
	{
		Add(BitConverter.GetBytes(price));
	}

	internal void Add(byte[] ar, int len)
	{
		byte[] array = new byte[len];
		ar?.CopyTo(array, 0);
		Add(array);
	}
}
