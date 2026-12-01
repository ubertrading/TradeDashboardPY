using System.Collections.Concurrent;

namespace mtapi.mt5;

internal sealed class SymbolTables
{
	public SymGroup[] SymGroups;

	public ConcurrentDictionary<string, SymbolSessions> Sessions;

	public ConcurrentDictionary<string, SymGroup> Groups;

	public ConcurrentDictionary<string, SymbolInfo> Infos;

	public ConcurrentDictionary<int, SymbolInfo> InfosById;

	public static SymbolTables Of(Symbols s)
	{
		return new SymbolTables
		{
			SymGroups = s.SymGroups,
			Sessions = s.Sessions,
			Groups = s.Groups,
			Infos = s.Infos,
			InfosById = s.InfosById
		};
	}

	public void AssignTo(Symbols s)
	{
		s.SymGroups = SymGroups;
		s.Sessions = Sessions;
		s.Groups = Groups;
		s.Infos = Infos;
		s.InfosById = InfosById;
	}
}
