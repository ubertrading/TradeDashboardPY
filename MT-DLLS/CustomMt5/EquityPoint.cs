using System;

namespace mtapi.mt5;

public class EquityPoint
{
	public DateTime Time;

	public double Balance;

	public double Equity;

	public double BalanceDrawdownRaw;

	public double BalanceDrawdownRelative;

	public double EquityDrawdownRaw;

	public double EquityDrawdownRelative;

	public double RealizedPL;

	public double UnrealizedPL;
}
