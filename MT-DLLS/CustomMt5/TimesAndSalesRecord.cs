using System;

namespace mtapi.mt5;

public class TimesAndSalesRecord
{
	public string Symbol;

	public DateTime Time;

	public double Price;

	public double Volume;

	public ulong VolumeRaw;

	public double Bid;

	public double Ask;

	public TimesAndSalesFlags Flags;

	public ulong UpdateMask;

	public TimesAndSalesDirection Direction;

	public bool DirectionIsEstimated;

	public short BankId = -1;

	public bool IsHistory;

	public override string ToString()
	{
		return $"{Symbol} {Time:O} {Price} {Volume} {Direction}";
	}
}
