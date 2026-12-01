namespace mtapi.mt5.Struct;

public class SymbolUpdate
{
	public string Symbol { get; set; }

	public SymGroup Group { get; set; }

	public SymbolSessions Sessions { get; set; }

	internal SymTicks Ticks { get; set; }

	public UpdateAction Action { get; set; }

	public SymbolUpdate(string symbol, SymGroup group, SymbolSessions sessions, UpdateAction action)
	{
		Symbol = symbol;
		Group = group;
		Sessions = sessions;
		Action = action;
	}
}
