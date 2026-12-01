using System;
using System.Collections.Concurrent;
using System.Collections.Generic;

namespace mtapi.mt5;

internal class OrderBook
{
	private readonly MT5API Api;

	private ConcurrentDictionary<string, SymbolBook> Books = new ConcurrentDictionary<string, SymbolBook>();

	private ConcurrentDictionary<string, byte> Subscribed = new ConcurrentDictionary<string, byte>();

	internal OrderBook(MT5API api)
	{
		Api = api;
	}

	public void Subscribe(string symbol)
	{
		Subscribed.TryAdd(symbol, 0);
		ICollection<string> keys = Subscribed.Keys;
		OutBuf outBuf = new OutBuf();
		outBuf.LongToBuffer((uint)keys.Count);
		foreach (string item in keys)
		{
			int id = Api.Symbols.GetInfo(item).Id;
			outBuf.LongToBuffer((uint)id);
		}
		Api.Connection.SendPacket(106, outBuf).Wait();
	}

	public void Unsubscribe(string symbol)
	{
		if (!Subscribed.TryRemove(symbol, out var _))
		{
			return;
		}
		ICollection<string> keys = Subscribed.Keys;
		OutBuf outBuf = new OutBuf();
		outBuf.LongToBuffer((uint)keys.Count);
		foreach (string item in keys)
		{
			int id = Api.Symbols.GetInfo(item).Id;
			outBuf.LongToBuffer((uint)id);
		}
		Api.Connection.SendPacket(106, outBuf).Wait();
	}

	public void ParseBooks(InBuf buf)
	{
		int left = buf.Left;
		if (left <= 0)
		{
			return;
		}
		byte[] array = buf.Bytes(buf.Left);
		BitReader bitReader = new BitReader(array, 2, array.Length * 8);
		while (bitReader.BitPos < array.Length)
		{
			SymbolBook symbolBook = ReadBook(bitReader);
			if ((symbolBook.Operation & 2) <= 0)
			{
				if (!Books.TryGetValue(symbolBook.Symbol, out var value))
				{
					value = new SymbolBook
					{
						Symbol = symbolBook.Symbol
					};
					Books.TryAdd(symbolBook.Symbol, value);
				}
				UpdateSymbolBook(value, symbolBook.Bars);
				Api.OnOrderBookCall(value);
			}
		}
	}

	private void UpdateSymbolBook(SymbolBook symbolBook, ConcurrentDictionary<double, BookBar> newBars)
	{
		foreach (BookBar value2 in newBars.Values)
		{
			BookBar value;
			if (value2.Volume == 0)
			{
				symbolBook.Bars.TryRemove(value2.Price, out value);
				continue;
			}
			if (value2.Type == BookBarType.Reset)
			{
				symbolBook.Bars.Clear();
				continue;
			}
			BookBar barByPriceAndType = GetBarByPriceAndType(symbolBook, value2.Price, value2.Type);
			if (barByPriceAndType == null)
			{
				symbolBook.Bars[value2.Price] = value2;
				continue;
			}
			barByPriceAndType.Volume += value2.Volume;
			if (barByPriceAndType.Volume == 0)
			{
				symbolBook.Bars.TryRemove(value2.Price, out value);
			}
		}
	}

	private BookBar GetBarByPriceAndType(SymbolBook rec, double price, BookBarType type)
	{
		if (rec.Bars.TryGetValue(price, out var value) && value.Type == type)
		{
			return value;
		}
		return null;
	}

	private SymbolBook ReadBook(BitReader br)
	{
		SymbolBook symbolBook = new SymbolBook();
		symbolBook.Symbol = Api.Symbols.GetInfo(br.GetInt()).Currency;
		symbolBook.Time = br.GetLong();
		symbolBook.UpdateMask = br.GetULong();
		ulong uLong = br.GetULong();
		for (ulong num = 0uL; num < uLong; num++)
		{
			BookBar bookBar = new BookBar();
			bookBar.UpdateMask = br.GetULong();
			bookBar.Type = (BookBarType)br.GetByte();
			bookBar.Price = Math.Round((double)br.GetLong() * Api.Symbols.GetInfo(symbolBook.Symbol).Points, 8);
			bookBar.Volume = (ulong)br.GetSignLong();
			bookBar.s19 = br.GetLong();
			symbolBook.Bars[bookBar.Price] = bookBar;
		}
		return symbolBook;
	}
}
