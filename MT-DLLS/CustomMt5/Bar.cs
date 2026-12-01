using System;

namespace mtapi.mt5;

public class Bar
{
	public DateTime Time;

	public double OpenPrice;

	public double HighPrice;

	public double LowPrice;

	public double ClosePrice;

	public ulong TickVolume;

	public int Spread;

	public ulong Volume;

	public override string ToString()
	{
		return Time.ToString() + " " + OpenPrice;
	}
}
