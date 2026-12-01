using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using Ionic.Zlib;
using mtapi.mt5.Internal;

namespace mtapi.mt5;

internal class TickParser
{
	private MT5API Api;

	public TickParser(MT5API api)
	{
		Api = api;
	}

	private static byte[] Decompress(byte[] data)
	{
		try
		{
			using MemoryStream stream = new MemoryStream(data);
			using ZlibStream zlibStream = new ZlibStream(stream, Ionic.Zlib.CompressionMode.Decompress);
			using MemoryStream memoryStream = new MemoryStream();
			zlibStream.CopyTo(memoryStream);
			return memoryStream.ToArray();
		}
		catch (ZlibException)
		{
			using MemoryStream stream2 = new MemoryStream(data);
			using System.IO.Compression.DeflateStream deflateStream = new System.IO.Compression.DeflateStream(stream2, System.IO.Compression.CompressionMode.Decompress);
			using MemoryStream memoryStream2 = new MemoryStream();
			deflateStream.CopyTo(memoryStream2);
			return memoryStream2.ToArray();
		}
	}

	public void Parse(InBuf buf)
	{
		int num = buf.Int();
		byte b = buf.Byte();
		if (b != 14)
		{
			return;
		}
		string @string = FromBufReader.GetString(buf.Bytes(64));
		if (!buf.hasData)
		{
			return;
		}
		long time = buf.Long();
		DateTime dateTime = ConvertTo.DateTimeMs(time);
		ushort num2 = buf.UShort();
		ushort num3 = buf.UShort();
		int num4 = buf.Int();
		int num5 = buf.Int();
		if (num5 == 0)
		{
			ToString();
		}
		for (int i = 0; i < num5; i++)
		{
			Container container = ParseContainer(buf);
			if (Api.TickHistRequests.TryGetValue(@string, out var value))
			{
				value.Containers.Add(container);
			}
			UnpackTickBars(container);
		}
		if (num == 14 && Api.TickHistRequests.TryGetValue(@string, out var value2))
		{
			new TickHistory(Api).RequestTickHistory(value2.Symbol, value2.Year, value2.Month, value2.Day, 0u, value2.Containers.ToArray());
		}
		try
		{
			if (!buf.hasData)
			{
				return;
			}
			ContainerHeader containerHeader = UDT.ReadStruct<ContainerHeader>(buf);
			if (containerHeader.Flags.HasFlag(HeaderFlags.ZIP_BY_HOURS))
			{
				HourHeader[] array = new HourHeader[24];
				for (int j = 0; j < 24; j++)
				{
					array[j] = UDT.ReadStruct<HourHeader>(buf);
				}
				for (int k = 0; k < 24; k++)
				{
					if (array[k].ObjNumber == 0)
					{
						continue;
					}
					ZipInfo zipInfo = UDT.ReadStruct<ZipInfo>(buf);
					List<ZipRecord> list = new List<ZipRecord>();
					for (int l = 0; l < zipInfo.NumRecords; l++)
					{
						list.Add(buf.Struct<ZipRecord>());
					}
					uint num6 = 0u;
					foreach (ZipRecord item in list)
					{
						num6 += item.PackSize;
						if (num6 > zipInfo.DataSize)
						{
							throw new Exception("Wrong zip records");
						}
						byte[] data = buf.Bytes((int)item.PackSize);
						item.Data = Decompress(data);
					}
					Container cont = new Container
					{
						Header = containerHeader,
						ZipInfo = zipInfo,
						ZipRecords = list
					};
					UnpackTickBars(cont);
				}
			}
			if (buf.hasData)
			{
				ParseZeroFlag(buf);
			}
		}
		finally
		{
			if (num != 14)
			{
				Api.OnTickHistoryCall(@string, new TickBar[0]);
				Api.TickHistRequests.TryRemove(@string, out var _);
			}
		}
	}

	private void ParseZeroFlag(InBuf buf)
	{
		ContainerHeader containerHeader = UDT.ReadStruct<ContainerHeader>(buf);
		if (!containerHeader.Flags.HasFlag(HeaderFlags.ZIP_PACKED) && !containerHeader.Flags.HasFlag(HeaderFlags.ZIP_BY_HOURS))
		{
			byte[] data = buf.Bytes(containerHeader.DataSize);
			BitReader btr = new BitReader(data, containerHeader.AlignBit, containerHeader.BitSize);
			List<TickBar> list = new QuoteHistory(Api).ReadTickBarRecords(btr, containerHeader, containerHeader.Currency);
			Api.OnTickHistoryCall(containerHeader.Currency, list.ToArray());
		}
	}

	private Container ParseContainer(InBuf buf)
	{
		ContainerHeader containerHeader = UDT.ReadStruct<ContainerHeader>(buf);
		if (containerHeader.Flags.HasFlag(HeaderFlags.ZIP_PACKED) && !containerHeader.Flags.HasFlag(HeaderFlags.ZIP_BY_HOURS))
		{
			ZipInfo zipInfo = UDT.ReadStruct<ZipInfo>(buf);
			List<ZipRecord> list = new List<ZipRecord>();
			for (int i = 0; i < zipInfo.NumRecords; i++)
			{
				list.Add(buf.Struct<ZipRecord>());
			}
			uint num = 0u;
			foreach (ZipRecord item in list)
			{
				num += item.PackSize;
				if (num > zipInfo.DataSize)
				{
					throw new Exception("Wrong zip records");
				}
				byte[] data = buf.Bytes((int)item.PackSize);
				item.Data = Decompress(data);
			}
			return new Container
			{
				Header = containerHeader,
				ZipInfo = zipInfo,
				ZipRecords = list
			};
		}
		if (containerHeader.Flags.HasFlag(HeaderFlags.ZIP_BY_HOURS))
		{
			HourHeader[] array = new HourHeader[24];
			for (int j = 0; j < 24; j++)
			{
				array[j] = UDT.ReadStruct<HourHeader>(buf);
			}
			ZipInfo zipInfo2 = null;
			List<ZipRecord> list2 = new List<ZipRecord>();
			for (int k = 0; k < 24; k++)
			{
				if (array[k].ObjNumber == 0)
				{
					continue;
				}
				zipInfo2 = UDT.ReadStruct<ZipInfo>(buf);
				for (int l = 0; l < zipInfo2.NumRecords; l++)
				{
					list2.Add(buf.Struct<ZipRecord>());
				}
				uint num2 = 0u;
				foreach (ZipRecord item2 in list2)
				{
					num2 += item2.PackSize;
					if (num2 > zipInfo2.DataSize)
					{
						throw new Exception("Wrong zip records");
					}
					byte[] data2 = buf.Bytes((int)item2.PackSize);
					item2.Data = Decompress(data2);
				}
			}
			return new Container
			{
				Header = containerHeader,
				HourHeaders = array,
				ZipInfo = zipInfo2,
				ZipRecords = list2
			};
		}
		byte[] data3 = buf.Bytes(containerHeader.DataSize);
		BitReader btr = new BitReader(data3, containerHeader.AlignBit, containerHeader.BitSize);
		List<TickBar> list3 = new QuoteHistory(Api).ReadTickBarRecords(btr, containerHeader, containerHeader.Currency);
		Api.OnTickHistoryCall(containerHeader.Currency, list3.ToArray());
		return new Container
		{
			Header = containerHeader
		};
	}

	public void UnpackTickBars(Container cont, int flags = 479)
	{
		if (cont.ZipInfo == null)
		{
			return;
		}
		string currency = cont.Header.Currency;
		uint objNumber = cont.ZipInfo.ObjNumber;
		if (objNumber != 0)
		{
			TickBar[] array = new TickBar[objNumber];
			for (int i = 0; i < objNumber; i++)
			{
				TickBar tickBar = new TickBar();
				array[i] = tickBar;
			}
			ZipRecord zipRecord = GetZipRecord(1, cont.ZipRecords);
			if (zipRecord != null)
			{
				UnpackTime(zipRecord, array, objNumber);
			}
			ZipRecord zipRecord2 = GetZipRecord(16, cont.ZipRecords);
			if (zipRecord2 != null)
			{
				UnpackVolume(zipRecord2, array, objNumber);
			}
			ZipRecord zipRecord3 = GetZipRecord(64, cont.ZipRecords);
			if (zipRecord3 != null)
			{
				UnpackUpdateMask(zipRecord3, array, objNumber);
			}
			ZipRecord zipRecord4 = GetZipRecord(2, cont.ZipRecords);
			if (zipRecord4 != null)
			{
				UnpackBid(zipRecord4, array, objNumber);
			}
			ZipRecord zipRecord5 = GetZipRecord(4, cont.ZipRecords);
			if (zipRecord5 != null)
			{
				UnpackAsk(zipRecord5, array, objNumber);
			}
			ZipRecord zipRecord6 = GetZipRecord(8, cont.ZipRecords);
			if (zipRecord6 != null)
			{
				UnpackLast(zipRecord6, array, objNumber);
			}
			Api.OnTickHistoryCall(currency, array);
		}
	}

	private ZipRecord GetZipRecord(int type, List<ZipRecord> list)
	{
		foreach (ZipRecord item in list)
		{
			if (item.Type == type)
			{
				return item;
			}
		}
		return null;
	}

	private void UnpackTime(ZipRecord rec, TickBar[] ticks, uint numRec)
	{
		InBuf inBuf = new InBuf(rec.Data, 0);
		long num = 0L;
		for (uint num2 = 0u; num2 < numRec; num2++)
		{
			long num3 = inBuf.Long();
			num3 += num;
			ticks[num2].Time = ConvertTo.DateTimeMs(num3);
			num = num3;
		}
	}

	private void UnpackVolume(ZipRecord rec, TickBar[] ticks, uint numRec)
	{
		InBuf inBuf = new InBuf(rec.Data, 0);
		for (uint num = 0u; num < numRec; num++)
		{
			ticks[num].Volume = inBuf.ULong();
		}
	}

	private void UnpackUpdateMask(ZipRecord rec, TickBar[] ticks, uint numRec)
	{
		InBuf inBuf = new InBuf(rec.Data, 0);
		for (uint num = 0u; num < numRec; num++)
		{
			ticks[num].UpdateMask = inBuf.ULong();
		}
	}

	private void UnpackBid(ZipRecord rec, TickBar[] ticks, uint numRec)
	{
		InBuf inBuf = new InBuf(rec.Data, 0);
		for (uint num = 0u; num < numRec; num++)
		{
			ticks[num].Bid = inBuf.Double();
		}
	}

	private void UnpackAsk(ZipRecord rec, TickBar[] ticks, uint numRec)
	{
		InBuf inBuf = new InBuf(rec.Data, 0);
		for (uint num = 0u; num < numRec; num++)
		{
			ticks[num].Ask = inBuf.Double();
		}
	}

	private void UnpackLast(ZipRecord rec, TickBar[] ticks, uint numRec)
	{
		InBuf inBuf = new InBuf(rec.Data, 0);
		for (uint num = 0u; num < numRec; num++)
		{
			ticks[num].Last = inBuf.Double();
		}
	}
}
