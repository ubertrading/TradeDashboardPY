using System.Collections.Generic;

namespace mtapi.mt5;

internal class TickHistReq
{
	public List<Container> Containers = new List<Container>();

	public string Symbol;

	public int Year;

	public int Month;

	public int Day;

	public TickHistReq(string symbol, int year, int month, int day)
	{
		Symbol = symbol;
		Year = year;
		Month = month;
		Day = day;
	}
}
