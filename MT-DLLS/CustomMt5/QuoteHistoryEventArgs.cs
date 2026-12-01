using System.Collections.Generic;

namespace mtapi.mt5;

public struct QuoteHistoryEventArgs
{
	public string Symbol;

	public List<Bar> Bars;
}
