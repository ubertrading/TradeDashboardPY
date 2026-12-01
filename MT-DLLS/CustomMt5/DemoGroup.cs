namespace mtapi.mt5;

public class DemoGroup
{
	public string Type;

	public string Name;

	public string Currency;

	public int AccMethod;

	public int Leverage;

	public double Deposit;

	public uint Flags;

	public override string ToString()
	{
		return $"{Name} [{Currency}] type='{Type}' lev={Leverage} dep={Deposit} method={AccMethod} flags=0x{Flags:X}";
	}
}
