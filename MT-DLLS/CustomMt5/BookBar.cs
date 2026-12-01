namespace mtapi.mt5;

public class BookBar
{
	public ulong UpdateMask;

	public BookBarType Type;

	public double Price;

	public ulong Volume;

	internal long s19;

	public double Lots => (double)Volume / 100000.0;
}
