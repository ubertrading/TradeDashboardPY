using System;

namespace mtapi.mt5.Internal;

internal struct Date
{
	[BitfieldLength(5u)]
	public uint Day;

	[BitfieldLength(4u)]
	public uint Month;

	[BitfieldLength(7u)]
	public uint Year;

	public static ushort Convert(DateTime dt)
	{
		Date t = default(Date);
		t.Day = (uint)dt.Day;
		t.Month = (uint)dt.Month;
		t.Year = (uint)dt.Year;
		return (ushort)PrimitiveConversion.ToLong(t);
	}

	public static ushort Convert(int day, int month, int year)
	{
		Date t = default(Date);
		t.Day = (uint)day;
		t.Month = (uint)month;
		t.Year = (uint)year;
		return (ushort)PrimitiveConversion.ToLong(t);
	}
}
