namespace mtapi.mt5;

public class TickBarRecord
{
	public long TimeMs;

	public int Index;

	public long Bid;

	public long Ask;

	public long Last;

	public ulong Volume;

	public ulong UpdateMask;

	public uint BankId;

	public byte s38;

	internal ulong UpdataMask;
}
