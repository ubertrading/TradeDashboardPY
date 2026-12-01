using System;

namespace mtapi.mt5;

public class TickBar
{
	public DateTime Time;

	public double Bid;

	public double Ask;

	public double Last;

	public ulong Volume;

	internal ulong UpdateMask;
}
