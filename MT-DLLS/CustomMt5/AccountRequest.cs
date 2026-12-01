namespace mtapi.mt5;

public class AccountRequest
{
	internal byte Random;

	public byte Type;

	internal short Revision;

	internal short Signature;

	internal byte[] Key;

	public int Time;

	public string UserName;

	public string AccType;

	internal string s19A = null;

	public string Country;

	public string City;

	public string State;

	public string ZipCode;

	public string Address;

	public string Phone;

	public string Email;

	public string CompanyName;

	public double Deposit;

	public int Leverage;

	public int LanguageId;

	public string UtmCampaign;

	public int Flags;

	public int PushID;

	public byte[] NetAddr;

	public uint AgreeFlags;

	public byte[] RanddomTail;
}
