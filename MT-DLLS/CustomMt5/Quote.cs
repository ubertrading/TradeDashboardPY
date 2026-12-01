using System;

namespace mtapi.mt5;

public class Quote
{
	public string Symbol;

	public double Bid;

	public double Ask;

	public DateTime Time;

	public double Last;

	public ulong Volume;

	internal ulong UpdateMask;

	internal short BankId;

	internal DateTime CreationTime = DateTime.UtcNow;

	public override string ToString()
	{
		return Symbol + " " + Bid + " " + Ask;
	}
}
