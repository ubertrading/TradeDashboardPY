using System;

namespace mtapi.mt5;

[Flags]
public enum ExpirationFlags
{
	NONE = 0,
	GTC = 1,
	DAY = 2,
	SPECIFIED = 4,
	SPECIFIED_DAY = 8,
	ALL = 0xF
}
