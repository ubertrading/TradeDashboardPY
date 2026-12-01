namespace mtapi.mt5;

public class Access
{
	public AccessRec AccessRec;

	public AddressRec[] Addresses;

	public Access Clone()
	{
		Access access = new Access();
		access.AccessRec = new AccessRec
		{
			ServerName = AccessRec.ServerName,
			s40 = (byte[])AccessRec.s40.Clone(),
			sC0 = AccessRec.sC0,
			sC4 = AccessRec.sC4,
			sC8 = (byte[])AccessRec.sC8.Clone()
		};
		if (Addresses != null)
		{
			access.Addresses = new AddressRec[Addresses.Length];
			for (int i = 0; i < Addresses.Length; i++)
			{
				AddressRec addressRec = Addresses[i];
				access.Addresses[i] = new AddressRec
				{
					Address = addressRec.Address,
					s80 = addressRec.s80,
					s84 = addressRec.s84,
					s88 = addressRec.s88,
					s8C = addressRec.s8C,
					s90 = addressRec.s90
				};
			}
		}
		return access;
	}
}
