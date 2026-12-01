using System;

namespace mtapi.mt5.Struct;

internal class SymbolConfig : FromBufReader
{
	internal static readonly int Size = 32;

	public int s0;

	public UpdateAction Action;

	public int Number;

	public int Index;

	public int s10;

	public int s14;

	public int s18;

	public int s1C;

	internal override object ReadFromBuf(InBuf buf)
	{
		int num = buf.CurrentIndex + Size;
		SymbolConfig symbolConfig = new SymbolConfig();
		symbolConfig.s0 = BitConverter.ToInt32(buf.Bytes(4), 0);
		symbolConfig.Action = (UpdateAction)BitConverter.ToInt32(buf.Bytes(4), 0);
		symbolConfig.Number = BitConverter.ToInt32(buf.Bytes(4), 0);
		symbolConfig.Index = BitConverter.ToInt32(buf.Bytes(4), 0);
		symbolConfig.s10 = BitConverter.ToInt32(buf.Bytes(4), 0);
		symbolConfig.s14 = BitConverter.ToInt32(buf.Bytes(4), 0);
		symbolConfig.s18 = BitConverter.ToInt32(buf.Bytes(4), 0);
		symbolConfig.s1C = BitConverter.ToInt32(buf.Bytes(4), 0);
		if (buf.CurrentIndex != num)
		{
			throw new Exception("Wrong reading from buffer(buf.CurrentIndex != endInd): " + buf.CurrentIndex + " != " + num);
		}
		return symbolConfig;
	}
}
