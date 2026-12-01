using System;

namespace mtapi.mt5;

[Flags]
public enum HeaderFlags : ushort
{
	COMPRESSED = 1,
	ZIP_BY_HOURS = 2,
	ZIP_PACKED = 4,
	NEED_UPDATE = 8
}
