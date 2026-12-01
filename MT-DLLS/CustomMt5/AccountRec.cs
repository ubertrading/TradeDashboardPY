using System;

namespace mtapi.mt5;

public class AccountRec : FromBufReader
{
	public ulong Login;

	private byte[] s8;

	public string Type;

	private byte[] s30;

	public string UserName;

	public int TradeFlags;

	private int s1CC;

	private int s1D0;

	private int s1D4;

	private byte[] s1D8;

	private int s210;

	private int s214;

	private byte[] s218;

	private string s220;

	private string s260;

	public string Country;

	public string City;

	public string State;

	public string ZipCode;

	public string UserAddress;

	public string Phone;

	public string Email;

	private string s540;

	private string s5C0;

	private string s600;

	private string s620;

	private int s6A0;

	private byte[] s6A4;

	public double Balance;

	public double Credit;

	private double s73C;

	private double s744;

	private double s74C;

	private byte[] s754;

	public double Blocked;

	private byte[] s790;

	public int Leverage;

	private int s7E8;

	private int s7EC;

	private int s7F0;

	private double s7F4;

	private byte[] s7FC;

	private byte[] s934;

	private byte[] s9B4;

	private byte[] sAB4;

	internal override object ReadFromBuf(InBuf buf)
	{
		int num = buf.CurrentIndex + 2996;
		AccountRec accountRec = new AccountRec();
		accountRec.Login = BitConverter.ToUInt64(buf.Bytes(8), 0);
		accountRec.s8 = new byte[8];
		for (int i = 0; i < 8; i++)
		{
			accountRec.s8[i] = buf.Byte();
		}
		accountRec.Type = FromBufReader.GetString(buf.Bytes(32));
		accountRec.s30 = new byte[152];
		for (int j = 0; j < 152; j++)
		{
			accountRec.s30[j] = buf.Byte();
		}
		accountRec.UserName = FromBufReader.GetString(buf.Bytes(256));
		accountRec.TradeFlags = BitConverter.ToInt32(buf.Bytes(4), 0);
		accountRec.s1CC = BitConverter.ToInt32(buf.Bytes(4), 0);
		accountRec.s1D0 = BitConverter.ToInt32(buf.Bytes(4), 0);
		accountRec.s1D4 = BitConverter.ToInt32(buf.Bytes(4), 0);
		accountRec.s1D8 = new byte[56];
		for (int k = 0; k < 56; k++)
		{
			accountRec.s1D8[k] = buf.Byte();
		}
		accountRec.s210 = BitConverter.ToInt32(buf.Bytes(4), 0);
		accountRec.s214 = BitConverter.ToInt32(buf.Bytes(4), 0);
		accountRec.s218 = new byte[8];
		for (int l = 0; l < 8; l++)
		{
			accountRec.s218[l] = buf.Byte();
		}
		accountRec.s220 = FromBufReader.GetString(buf.Bytes(64));
		accountRec.s260 = FromBufReader.GetString(buf.Bytes(64));
		accountRec.Country = FromBufReader.GetString(buf.Bytes(64));
		accountRec.City = FromBufReader.GetString(buf.Bytes(64));
		accountRec.State = FromBufReader.GetString(buf.Bytes(64));
		accountRec.ZipCode = FromBufReader.GetString(buf.Bytes(32));
		accountRec.UserAddress = FromBufReader.GetString(buf.Bytes(256));
		accountRec.Phone = FromBufReader.GetString(buf.Bytes(64));
		accountRec.Email = FromBufReader.GetString(buf.Bytes(128));
		accountRec.s540 = FromBufReader.GetString(buf.Bytes(128));
		accountRec.s5C0 = FromBufReader.GetString(buf.Bytes(64));
		accountRec.s600 = FromBufReader.GetString(buf.Bytes(32));
		accountRec.s620 = FromBufReader.GetString(buf.Bytes(128));
		accountRec.s6A0 = BitConverter.ToInt32(buf.Bytes(4), 0);
		accountRec.s6A4 = new byte[136];
		for (int m = 0; m < 136; m++)
		{
			accountRec.s6A4[m] = buf.Byte();
		}
		accountRec.Balance = BitConverter.ToDouble(buf.Bytes(8), 0);
		accountRec.Credit = BitConverter.ToDouble(buf.Bytes(8), 0);
		accountRec.s73C = BitConverter.ToDouble(buf.Bytes(8), 0);
		accountRec.s744 = BitConverter.ToDouble(buf.Bytes(8), 0);
		accountRec.s74C = BitConverter.ToDouble(buf.Bytes(8), 0);
		accountRec.s754 = new byte[52];
		for (int n = 0; n < 52; n++)
		{
			accountRec.s754[n] = buf.Byte();
		}
		accountRec.Blocked = BitConverter.ToDouble(buf.Bytes(8), 0);
		accountRec.s790 = new byte[84];
		for (int num2 = 0; num2 < 84; num2++)
		{
			accountRec.s790[num2] = buf.Byte();
		}
		accountRec.Leverage = BitConverter.ToInt32(buf.Bytes(4), 0);
		accountRec.s7E8 = BitConverter.ToInt32(buf.Bytes(4), 0);
		accountRec.s7EC = BitConverter.ToInt32(buf.Bytes(4), 0);
		accountRec.s7F0 = BitConverter.ToInt32(buf.Bytes(4), 0);
		accountRec.s7F4 = BitConverter.ToDouble(buf.Bytes(8), 0);
		accountRec.s7FC = new byte[312];
		for (int num3 = 0; num3 < 312; num3++)
		{
			accountRec.s7FC[num3] = buf.Byte();
		}
		accountRec.s934 = new byte[128];
		for (int num4 = 0; num4 < 128; num4++)
		{
			accountRec.s934[num4] = buf.Byte();
		}
		accountRec.s9B4 = new byte[256];
		for (int num5 = 0; num5 < 256; num5++)
		{
			accountRec.s9B4[num5] = buf.Byte();
		}
		accountRec.sAB4 = new byte[256];
		for (int num6 = 0; num6 < 256; num6++)
		{
			accountRec.sAB4[num6] = buf.Byte();
		}
		if (buf.CurrentIndex != num)
		{
			throw new Exception("Wrong reading from buffer(buf.CurrentIndex != endInd): " + buf.CurrentIndex + " != " + num);
		}
		return accountRec;
	}
}
