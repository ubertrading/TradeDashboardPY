using System;

namespace mtapi.mt5;

internal sealed class FloatingLeverageRule : FromBufReader
{
	internal static readonly int Size = 932;

	internal string Name;

	internal string Description;

	internal string GroupName;

	internal int Mode;

	internal string Currency;

	internal int MarginDigits;

	internal FloatingLeverageTier[] Tiers;

	internal string ModeName => (Mode == 0) ? "volume" : ((Mode == 1) ? "volume per symbol" : ((Mode == 2) ? "notional" : ((Mode == 3) ? "notional per symbol" : "unknown")));

	internal override object ReadFromBuf(InBuf buf)
	{
		int num = buf.CurrentIndex + Size;
		FloatingLeverageRule floatingLeverageRule = new FloatingLeverageRule();
		floatingLeverageRule.Name = FromBufReader.GetString(buf.Bytes(128));
		floatingLeverageRule.Description = FromBufReader.GetString(buf.Bytes(128));
		floatingLeverageRule.GroupName = FromBufReader.GetString(buf.Bytes(256));
		buf.Bytes(64);
		floatingLeverageRule.Mode = BitConverter.ToInt32(buf.Bytes(4), 0);
		floatingLeverageRule.Currency = FromBufReader.GetString(buf.Bytes(32));
		floatingLeverageRule.MarginDigits = BitConverter.ToInt32(buf.Bytes(4), 0);
		buf.Bytes(316);
		if (buf.CurrentIndex != num)
		{
			throw new Exception("Wrong reading from buffer(buf.CurrentIndex != endInd): " + buf.CurrentIndex + " != " + num);
		}
		return floatingLeverageRule;
	}
}
