using System;

namespace mtapi.mt5;

public class Comission : FromBufReader
{
	internal static readonly int Size = 160;

	public vCommissionUnitType UnitType;

	public vCommissionUnitMode UnitMode;

	public double UnitValue;

	public double MinValue;

	public double MaxValue;

	public double MinUnit;

	public string CurrencyUnit;

	public double MaxUnit;

	public byte[] s50;

	internal override object ReadFromBuf(InBuf buf)
	{
		int num = buf.CurrentIndex + 160;
		Comission comission = new Comission();
		comission.UnitType = (vCommissionUnitType)buf.Int();
		comission.UnitMode = (vCommissionUnitMode)buf.Int();
		comission.UnitValue = buf.Double();
		comission.MinValue = buf.Double();
		comission.MaxValue = buf.Double();
		comission.MinUnit = buf.Double();
		comission.CurrencyUnit = FromBufReader.GetString(buf.Bytes(32));
		comission.MaxUnit = buf.Double();
		comission.s50 = buf.Bytes(80);
		if (buf.CurrentIndex != num)
		{
			throw new Exception("Wrong reading from buffer(buf.CurrentIndex != endInd): " + buf.CurrentIndex + " != " + num);
		}
		return comission;
	}
}
