using System;

namespace mtapi.mt5;

internal sealed class FloatingLeverageTier : FromBufReader
{
	internal static readonly int Size = 160;

	internal double Lower;

	internal double Upper;

	internal double InitialRate;

	internal double MaintenanceRate;

	internal bool IsValid => !double.IsNaN(Lower) && !double.IsNaN(Upper) && Lower <= Upper && !double.IsNaN(InitialRate) && !double.IsInfinity(InitialRate) && InitialRate >= 0.0 && !double.IsNaN(MaintenanceRate) && !double.IsInfinity(MaintenanceRate) && MaintenanceRate >= 0.0;

	internal override object ReadFromBuf(InBuf buf)
	{
		int num = buf.CurrentIndex + Size;
		FloatingLeverageTier floatingLeverageTier = new FloatingLeverageTier();
		floatingLeverageTier.Lower = BitConverter.ToDouble(buf.Bytes(8), 0);
		floatingLeverageTier.Upper = BitConverter.ToDouble(buf.Bytes(8), 0);
		floatingLeverageTier.InitialRate = BitConverter.ToDouble(buf.Bytes(8), 0);
		floatingLeverageTier.MaintenanceRate = BitConverter.ToDouble(buf.Bytes(8), 0);
		buf.Bytes(128);
		if (buf.CurrentIndex != num)
		{
			throw new Exception("Wrong reading from buffer(buf.CurrentIndex != endInd): " + buf.CurrentIndex + " != " + num);
		}
		return floatingLeverageTier;
	}
}
