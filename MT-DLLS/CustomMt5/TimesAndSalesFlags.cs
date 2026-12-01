using System;

namespace mtapi.mt5;

[Flags]
public enum TimesAndSalesFlags : ulong
{
	None = 0uL,
	Bid = 2uL,
	Ask = 4uL,
	Last = 8uL,
	Volume = 0x10uL,
	Buy = 0x20uL,
	Sell = 0x40uL
}
