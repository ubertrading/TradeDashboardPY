using System.Collections.Concurrent;

namespace mtapi.mt5;

public class SymbolBook
{
	public string Symbol;

	internal long Time;

	internal ulong UpdateMask;

	public ConcurrentDictionary<double, BookBar> Bars = new ConcurrentDictionary<double, BookBar>();

	internal long Operation;
}
