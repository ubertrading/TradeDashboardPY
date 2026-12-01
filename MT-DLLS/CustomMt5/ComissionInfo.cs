using System;

namespace mtapi.mt5;

public class ComissionInfo : FromBufReader
{
	internal static readonly int Size = 908;

	public Comission[] Comissions;

	public string s0;

	public string s80;

	public string GroupName;

	public byte[] s200;

	public int s240;

	public CommissionType Type;

	public CommissionPeriod Period;

	public string MoneyCurrency;

	public InstantCommissionType InstantType;

	public int s270;

	public int s274;

	public int s278;

	public byte[] s27C;

	internal override object ReadFromBuf(InBuf buf)
	{
		int num = buf.CurrentIndex + Size;
		ComissionInfo comissionInfo = new ComissionInfo();
		comissionInfo.s0 = FromBufReader.GetString(buf.Bytes(128));
		comissionInfo.s80 = FromBufReader.GetString(buf.Bytes(128));
		comissionInfo.GroupName = FromBufReader.GetString(buf.Bytes(256));
		comissionInfo.s200 = buf.Bytes(64);
		comissionInfo.s240 = BitConverter.ToInt32(buf.Bytes(4), 0);
		comissionInfo.Type = (CommissionType)BitConverter.ToInt32(buf.Bytes(4), 0);
		comissionInfo.Period = (CommissionPeriod)BitConverter.ToInt32(buf.Bytes(4), 0);
		comissionInfo.MoneyCurrency = FromBufReader.GetString(buf.Bytes(32));
		comissionInfo.InstantType = (InstantCommissionType)BitConverter.ToInt32(buf.Bytes(4), 0);
		comissionInfo.s270 = BitConverter.ToInt32(buf.Bytes(4), 0);
		comissionInfo.s274 = BitConverter.ToInt32(buf.Bytes(4), 0);
		comissionInfo.s278 = BitConverter.ToInt32(buf.Bytes(4), 0);
		comissionInfo.s27C = buf.Bytes(272);
		if (buf.CurrentIndex != num)
		{
			throw new Exception("Wrong reading from buffer(buf.CurrentIndex != endInd): " + buf.CurrentIndex + " != " + num);
		}
		return comissionInfo;
	}
}
