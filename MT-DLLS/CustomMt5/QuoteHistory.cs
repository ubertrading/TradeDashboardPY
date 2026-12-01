using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;

namespace mtapi.mt5;

internal class QuoteHistory
{
	private readonly MT5API QuoteClient;

	internal QuoteHistory(MT5API qc)
	{
		QuoteClient = qc;
	}

	internal static async Task ReqTicks(Connection connection, uint id)
	{
		OutBuf buf = new OutBuf();
		buf.ByteToBuffer(9);
		if (id == 0)
		{
			buf.LongToBuffer(0u);
		}
		else
		{
			buf.LongToBuffer(1u);
			buf.LongToBuffer(id);
		}
		await connection.SendPacket(105, buf);
	}

	internal static async Task ReqProcess(Connection connection, string symbol)
	{
		OutBuf buf = new OutBuf();
		buf.Add((byte)14);
		byte[] bytes = Encoding.Unicode.GetBytes(symbol);
		buf.Add(bytes);
		buf.Add(new byte[64 - bytes.Length]);
		buf.Add((ushort)1);
		buf.Add((byte)0);
		buf.Add(0);
		buf.Add((ushort)0);
		await connection.SendPacket(102, buf);
	}

	internal static async Task ReqStart(Connection connection, string symbol, ushort date)
	{
		OutBuf buf = new OutBuf();
		buf.Add((byte)14);
		byte[] bytes = Encoding.Unicode.GetBytes(symbol);
		buf.Add(bytes);
		buf.Add(new byte[64 - bytes.Length]);
		buf.Add((ushort)0);
		buf.Add(date);
		await connection.SendPacket(102, buf);
	}

	internal static async Task ReqSend(Connection connection, string symbol, ushort a, ushort b)
	{
		OutBuf buf = new OutBuf();
		buf.Add((byte)9);
		byte[] bytes = Encoding.Unicode.GetBytes(symbol);
		buf.Add(bytes);
		buf.Add(new byte[64 - bytes.Length]);
		buf.Add(a);
		buf.Add(b);
		await connection.SendPacket(102, buf);
	}

	internal void Parse(InBuf buf)
	{
		while (buf.hasData)
		{
			byte b = buf.Byte();
			string symbol = ConvertBytes.ToUnicode(buf.Bytes(64));
			try
			{
				switch (b)
				{
				case 14:
					QuoteClient.OnQuoteHistoryCall(symbol, ParseStart(buf, symbol));
					return;
				case 9:
					QuoteClient.OnQuoteHistoryCall(symbol, ParseSelect(buf, symbol));
					break;
				default:
					throw new NotImplementedException("Parse quote hist cmd = " + b);
				}
			}
			catch (Exception ex)
			{
				QuoteClient.OnQuoteHistoryErrorCall(symbol, ex);
				throw;
			}
		}
	}

	internal List<Bar> ParseSelect(InBuf buf, string symbol)
	{
		int num = buf.Int();
		if (num != 0)
		{
			throw new ServerException((Msg)num, "Quote history request for " + symbol + " rejected:");
		}
		ushort num2 = buf.UShort();
		List<Bar> list = new List<Bar>();
		for (int i = 0; i < num2; i++)
		{
			list.InsertRange(0, ParseContainer(buf, symbol));
		}
		return list;
	}

	internal List<Bar> ParseStart(InBuf buf, string symbol)
	{
		int num = buf.Int();
		switch (num)
		{
		case 1:
			return new List<Bar>();
		default:
			throw new ServerException((Msg)num, "Quote history request for " + symbol + " rejected:");
		case 0:
		{
			ushort num2 = buf.UShort();
			if (buf.UShort() == 0)
			{
				return ParseContainer(buf, symbol);
			}
			throw new NotImplementedException("num != 0");
		}
		}
	}

	private List<Bar> ParseContainer(InBuf buf, string symbol)
	{
		HistHeader histHeader = UDT.ReadStruct<HistHeader>(buf.Bytes(129), 0, 129);
		if (((uint)histHeader.Flags & (true ? 1u : 0u)) != 0)
		{
			throw new Exception("Compressed");
		}
		byte[] data = buf.Bytes(histHeader.DataSize);
		return ReadBarRecords(new BitReader(data, histHeader), histHeader, symbol);
	}

	private List<Bar> ReadBarRecords(BitReader btr, HistHeader hdr, string symbol)
	{
		ulong num = 0uL;
		bool flag = false;
		bool flag2 = false;
		int num2 = 0;
		List<Bar> list = new List<Bar>();
		BarRecord rec = default(BarRecord);
		while (btr.BitPos <= btr.BitSize && num2 < hdr.NumberBars)
		{
			switch (BitConverter.ToInt64(btr.GetRecord(8), 0))
			{
			case 0L:
				num = BitConverter.ToUInt64(btr.GetRecord(8), 0);
				rec.Time = BitConverter.ToInt64(btr.GetRecord(8), 0);
				rec.OpenPrice = BitConverter.ToInt32(btr.GetSignRecord(8), 0);
				rec.High = BitConverter.ToInt32(btr.GetRecord(4), 0);
				rec.Low = BitConverter.ToInt32(btr.GetRecord(4), 0);
				rec.Close = BitConverter.ToInt32(btr.GetSignRecord(4), 0);
				rec.TickVolume = BitConverter.ToUInt64(btr.GetRecord(8), 0);
				if ((num & 1) != 0)
				{
					flag = true;
					rec.Spread = BitConverter.ToInt32(btr.GetSignRecord(4), 0);
				}
				if ((num & 2) != 0)
				{
					flag2 = true;
					rec.Volume = BitConverter.ToUInt64(btr.GetRecord(8), 0);
				}
				btr.SkipRecords(num, 4uL);
				list.Add(RecordToBar(rec, hdr.Digits));
				num2++;
				break;
			case 1L:
			{
				long long2 = btr.GetLong();
				for (long num3 = 0L; num3 < long2; num3++)
				{
					rec.Time += 60L;
					long signLong = btr.GetSignLong();
					rec.OpenPrice += hdr.LimitPoints * signLong + rec.Close;
					int @int = btr.GetInt();
					rec.High = (int)(hdr.LimitPoints * @int);
					@int = btr.GetInt();
					rec.Low = (int)(hdr.LimitPoints * @int);
					signLong = btr.GetSignLong();
					rec.Close = (int)(hdr.LimitPoints * (int)signLong);
					rec.TickVolume = btr.GetULong();
					if (flag)
					{
						rec.Spread = btr.GetSignInt();
					}
					if (flag2)
					{
						rec.Volume = btr.GetULong();
					}
					btr.SkipRecords(num, 4uL);
					list.Add(RecordToBar(rec, hdr.Digits));
					num2++;
				}
				break;
			}
			case 2L:
			{
				long @long = btr.GetLong();
				rec.Time += @long * 60;
				break;
			}
			}
		}
		return list;
	}

	private Bar RecordToBar(BarRecord rec, int digits)
	{
		return new Bar
		{
			Time = ConvertTo.DateTime(rec.Time),
			OpenPrice = ConvertTo.LongLongToDouble(digits, rec.OpenPrice),
			HighPrice = ConvertTo.LongLongToDouble(digits, rec.OpenPrice + rec.High),
			LowPrice = ConvertTo.LongLongToDouble(digits, rec.OpenPrice - rec.Low),
			ClosePrice = ConvertTo.LongLongToDouble(digits, rec.OpenPrice + rec.Close),
			Volume = rec.Volume,
			TickVolume = rec.TickVolume,
			Spread = rec.Spread
		};
	}

	private TickBar TickRecordToBar(TickBarRecord rec, int digits)
	{
		return new TickBar
		{
			Time = ConvertTo.DateTimeMs(rec.TimeMs),
			Bid = ConvertTo.LongLongToDouble(digits, rec.Bid),
			Ask = ConvertTo.LongLongToDouble(digits, rec.Ask),
			Last = ConvertTo.LongLongToDouble(digits, rec.Last),
			Volume = rec.Volume
		};
	}

	public List<TickBar> ReadTickBarRecords(BitReader btr, ContainerHeader hdr, string symbol)
	{
		ulong num = 0uL;
		bool flag = false;
		bool flag2 = false;
		int num2 = 0;
		List<TickBar> list = new List<TickBar>();
		TickBarRecord tickBarRecord = new TickBarRecord();
		while (btr.BitPos <= btr.BitSize && num2 < hdr.NumberTicks)
		{
			long num3 = BitConverter.ToInt64(btr.GetRecord(8), 0);
			if (num3 == 5)
			{
				tickBarRecord.TimeMs = BitConverter.ToInt64(btr.GetRecord(8), 0);
				tickBarRecord.Bid = BitConverter.ToInt64(btr.GetSignRecord(8), 0);
				tickBarRecord.Ask = BitConverter.ToInt64(btr.GetSignRecord(8), 0);
				tickBarRecord.Last = BitConverter.ToInt64(btr.GetSignRecord(8), 0);
				tickBarRecord.Volume = BitConverter.ToUInt64(btr.GetRecord(8), 0);
				tickBarRecord.UpdataMask = BitConverter.ToUInt64(btr.GetRecord(8), 0);
				tickBarRecord.BankId = BitConverter.ToUInt32(btr.GetRecord(4), 0);
				tickBarRecord.s38 = btr.GetSignRecord(1)[0];
				ulong num4 = BitConverter.ToUInt64(btr.GetRecord(8), 0);
				tickBarRecord.Volume = tickBarRecord.Volume * 100000000 + num4;
				list.Add(TickRecordToBar(tickBarRecord, hdr.Digits));
				num2++;
				continue;
			}
			throw new NotImplementedException();
		}
		return list;
	}
}
