using System.Collections.Generic;

namespace mtapi.mt5;

public class ClusterDetails
{
	public ServerRec General;

	public Dictionary<string, AddressRec[]> Servers;
}
