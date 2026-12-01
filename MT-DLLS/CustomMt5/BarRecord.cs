namespace mtapi.mt5;

internal struct BarRecord
{
	public long Time;

	public long OpenPrice;

	public int High;

	public int Low;

	public int Close;

	public int Spread;

	public ulong TickVolume;

	public ulong Volume;
}
