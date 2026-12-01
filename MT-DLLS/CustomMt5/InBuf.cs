using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text;

namespace mtapi.mt5;

public class InBuf
{
	public byte[] Buf;

	protected int Ind;

	public PacketHdr Hdr;

	public short SymBuild;

	public virtual int CurrentIndex => Ind;

	public virtual int Left => Buf.Length - Ind;

	public virtual bool hasData => Ind < Buf.Length;

	public InBuf(byte[] buf, int start)
	{
		Buf = buf;
		Ind = start;
	}

	public T Struct<T>() where T : FromBufReader, new()
	{
		return UDT.ReadStruct<T>(this);
	}

	public T CryptStruct<T>(int size) where T : FromBufReader, new()
	{
		byte[] array = Bytes(size);
		Crypt.EasyDecrypt(array);
		return UDT.ReadStruct<T>(array, 0, size);
	}

	public T[] CryptArray<T>(int size) where T : FromBufReader, new()
	{
		int num = Int();
		T[] array = new T[num];
		for (int i = 0; i < num; i++)
		{
			array[i] = CryptStruct<T>(size);
		}
		return array;
	}

	public T[] Array<T>() where T : FromBufReader, new()
	{
		int num = Int();
		T[] array = new T[num];
		for (int i = 0; i < num; i++)
		{
			array[i] = Struct<T>();
		}
		return array;
	}

	public Dictionary<long, ConcurrentDictionary<long, DealInternal>> ArrayDeal()
	{
		int num = Int();
		Dictionary<long, ConcurrentDictionary<long, DealInternal>> dictionary = new Dictionary<long, ConcurrentDictionary<long, DealInternal>>();
		for (int i = 0; i < num; i++)
		{
			DealInternal dealInternal = Struct<DealInternal>();
			if (!dictionary.ContainsKey(dealInternal.PositionTicket))
			{
				dictionary.Add(dealInternal.PositionTicket, new ConcurrentDictionary<long, DealInternal>());
			}
			dictionary[dealInternal.PositionTicket].TryAdd(dealInternal.TicketNumber, dealInternal);
		}
		return dictionary;
	}

	internal T CryptStruct<T>(object size)
	{
		throw new NotImplementedException();
	}

	public void SetBuf(byte[] buf)
	{
		Buf = buf;
		Hdr.PacketSize = buf.Length;
		Ind = 0;
	}

	public InBuf(byte[] buf, PacketHdr hdr)
	{
		Buf = buf;
		Hdr = hdr;
	}

	public byte[] ToBytes()
	{
		return Buf;
	}

	public virtual byte Byte()
	{
		if (Ind >= Buf.Length)
		{
			throw new Exception("Not enough data");
		}
		return Buf[Ind++];
	}

	internal string String(int v)
	{
		throw new NotImplementedException();
	}

	public byte[] Bytes(int count)
	{
		byte[] array = new byte[count];
		for (int i = 0; i < count; i++)
		{
			array[i] = Byte();
		}
		return array;
	}

	public int Int()
	{
		return BitConverter.ToInt32(Bytes(4), 0);
	}

	public long Long()
	{
		return BitConverter.ToInt64(Bytes(8), 0);
	}

	public double Double()
	{
		return BitConverter.ToDouble(Bytes(8), 0);
	}

	public ulong ULong()
	{
		return BitConverter.ToUInt64(Bytes(8), 0);
	}

	public ushort UShort()
	{
		return BitConverter.ToUInt16(Bytes(2), 0);
	}

	public string Str()
	{
		int count = Int();
		return Encoding.Unicode.GetString(Bytes(count));
	}

	public byte[] ByteAr()
	{
		int num = Int();
		byte[] array = new byte[num];
		for (int i = 0; i < num; i++)
		{
			array[i] = Byte();
		}
		return array;
	}
}
