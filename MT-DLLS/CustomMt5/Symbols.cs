using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace mtapi.mt5;

public class Symbols
{
	internal static ConcurrentDictionary<string, ConcurrentDictionary<Symbols, byte>> Instances = new ConcurrentDictionary<string, ConcurrentDictionary<Symbols, byte>>();

	internal static readonly bool ShareTables = Environment.GetEnvironmentVariable("MT5API_SHARE_SYMBOLS") != "0";

	internal volatile bool TablesShared;

	private int Writers;

	private static readonly object ShareSync = new object();

	public SymBaseInfo Base;

	public SymGroup[] SymGroups;

	public ConcurrentDictionary<string, SymbolSessions> Sessions;

	public ConcurrentDictionary<string, SymGroup> Groups;

	public ConcurrentDictionary<string, SymbolInfo> Infos;

	public ConcurrentDictionary<int, SymbolInfo> InfosById;

	internal volatile FloatingLeverageTable FloatingLeverage;

	public List<long> HashPairs = new List<long>();

	public long MaxUpdateTime;

	public List<long> SubIds = new List<long>();

	public long SubMaxTime;

	public List<long> SymSetTimes = new List<long>();

	private MT5API Api;

	private ConcurrentDictionary<string, SymGroup> GetGroupHistory = new ConcurrentDictionary<string, SymGroup>();

	private static readonly ConcurrentDictionary<string, Regex> CommissionPatterns = new ConcurrentDictionary<string, Regex>();

	public string[] Names => Infos.Keys.ToArray();

	public string[] GroupNames
	{
		get
		{
			LinkedList<string> linkedList = new LinkedList<string>();
			SymGroup[] array = Groups.Values.ToArray();
			foreach (SymGroup symGroup in array)
			{
				linkedList.AddLast(symGroup.GroupName);
			}
			return linkedList.ToArray();
		}
	}

	public ComissionInfo[] Comissions { get; internal set; }

	internal static void AddInstance(string server, Symbols symbols)
	{
		if (server == null || symbols == null)
		{
			return;
		}
		ConcurrentDictionary<Symbols, byte> orAdd = Instances.GetOrAdd(server, (string _) => new ConcurrentDictionary<Symbols, byte>());
		if (ShareTables)
		{
			lock (ShareSync)
			{
				if (!symbols.TablesShared && symbols.Writers == 0 && symbols.Infos != null)
				{
					SymbolTables symbolTables = SymbolTables.Of(symbols);
					HashSet<object> hashSet = new HashSet<object>();
					foreach (Symbols key in orAdd.Keys)
					{
						if (key != symbols && key.Writers == 0)
						{
							SymbolTables symbolTables2 = SymbolTables.Of(key);
							if (symbolTables2.Infos != null && symbolTables2.Infos != symbolTables.Infos && hashSet.Add(symbolTables2.Infos) && SymbolTableEquality.Equal(symbolTables2, symbolTables))
							{
								key.TablesShared = true;
								symbolTables2.AssignTo(symbols);
								symbols.TablesShared = true;
								break;
							}
						}
					}
				}
			}
		}
		orAdd.TryAdd(symbols, 0);
	}

	internal void BeginWrite()
	{
		lock (ShareSync)
		{
			DetachSharedLocked();
			Writers++;
		}
	}

	internal void EndWrite()
	{
		lock (ShareSync)
		{
			Writers--;
		}
	}

	internal void DetachShared()
	{
		if (!TablesShared)
		{
			return;
		}
		lock (ShareSync)
		{
			DetachSharedLocked();
		}
	}

	internal void ResetShared()
	{
		lock (ShareSync)
		{
			TablesShared = false;
		}
	}

	private void DetachSharedLocked()
	{
		if (TablesShared)
		{
			if (Infos != null)
			{
				Infos = new ConcurrentDictionary<string, SymbolInfo>(Infos);
			}
			if (InfosById != null)
			{
				InfosById = new ConcurrentDictionary<int, SymbolInfo>(InfosById);
			}
			if (Groups != null)
			{
				Groups = new ConcurrentDictionary<string, SymGroup>(Groups);
			}
			if (Sessions != null)
			{
				Sessions = new ConcurrentDictionary<string, SymbolSessions>(Sessions);
			}
			TablesShared = false;
		}
	}

	internal static void RemoveInstance(string server, Symbols symbols)
	{
		if (server != null && symbols != null && Instances.TryGetValue(server, out var value))
		{
			value.TryRemove(symbols, out var _);
		}
	}

	public Symbols(MT5API api)
	{
		Api = api;
	}

	public SymGroup GetGroupByName(string groupName)
	{
		if (Groups == null)
		{
			throw new ConnectException();
		}
		if (!Groups.ContainsKey(groupName))
		{
			throw new Exception("Group not found: " + groupName);
		}
		return Groups[groupName];
	}

	public SymbolInfo GetInfo(string symbol)
	{
		ConcurrentDictionary<string, SymbolInfo> infos = Infos;
		if (infos != null && infos.TryGetValue(symbol, out var value))
		{
			return value;
		}
		if (infos == null || infos.IsEmpty)
		{
			Api.Connect();
			infos = Infos;
			if (infos != null && infos.TryGetValue(symbol, out value))
			{
				return value;
			}
		}
		throw new Exception("Symbol not found: " + symbol);
	}

	internal void InvalidateGroupCache(string symbol)
	{
		GetGroupHistory.TryRemove(symbol, out var _);
	}

	public SymGroup GetGroup(string symbol)
	{
		ConcurrentDictionary<string, SymGroup> groups = Groups;
		if (groups == null)
		{
			throw new ConnectException();
		}
		if (GetGroupHistory.TryGetValue(symbol, out var value))
		{
			return value;
		}
		if (groups.TryGetValue(symbol, out var value2))
		{
			SymGroup symGroup = value2.Clone();
			SymGroup[] symGroups = SymGroups;
			if (symGroups != null)
			{
				SymGroup[] array = symGroups;
				foreach (SymGroup symGroup2 in array)
				{
					if (symGroup2.GroupName.Contains("(") || symGroup2.GroupName.Contains(")"))
					{
						continue;
					}
					if (symGroup2.GroupName.Contains("\\") && symGroup.GroupName.Contains("\\"))
					{
						string text = symGroup2.GroupName.Substring(0, symGroup2.GroupName.IndexOf("\\"));
						string text2 = symGroup.GroupName.Substring(0, symGroup.GroupName.IndexOf("\\"));
						if (!text.Contains("*") && !text2.Contains("*") && text != text2)
						{
							continue;
						}
					}
					string[] array2 = symGroup2.GroupName.Replace("\\", "/").Replace(".", "\\.").Replace("+", "\\+")
						.Replace("*", ".*")
						.Split(new char[1] { ',' });
					foreach (string text3 in array2)
					{
						if (!string.IsNullOrEmpty(text3) && new Regex(text3).Matches(symGroup.GroupName.Replace("\\", "/")).Count > 0)
						{
							symGroup.CopyValues(symGroup2);
						}
					}
				}
			}
			if (double.IsNaN(symGroup.MaxLots) || double.IsInfinity(symGroup.MaxLots))
			{
				symGroup.MaxVolume = 0uL;
			}
			if (double.IsNaN(symGroup.MinLots) || double.IsInfinity(symGroup.MinLots))
			{
				symGroup.MinVolume = 0uL;
			}
			if (double.IsNaN(symGroup.LotsStep) || double.IsInfinity(symGroup.LotsStep))
			{
				symGroup.VolumeStep = 0L;
			}
			if (SymbolTableEquality.Same(symGroup, value2))
			{
				symGroup = value2;
			}
			GetGroupHistory[symbol] = symGroup;
			return symGroup;
		}
		if (groups.IsEmpty)
		{
			throw new ConnectException("Not connected");
		}
		throw new Exception("Symbol not found: " + symbol);
	}

	public SymbolInfo GetInfo(int id)
	{
		ConcurrentDictionary<int, SymbolInfo> infosById = InfosById;
		if (infosById == null)
		{
			throw new ConnectException();
		}
		if (infosById.TryGetValue(id, out var value))
		{
			return value;
		}
		throw new Exception("Symbol not found: " + id);
	}

	public bool Exist(string symbol)
	{
		ConcurrentDictionary<string, SymbolInfo> infos = Infos;
		if (infos == null)
		{
			throw new ConnectException();
		}
		if (string.IsNullOrEmpty(symbol))
		{
			return false;
		}
		return infos.ContainsKey(symbol);
	}

	public string ExistStartsWith(string symbol)
	{
		ConcurrentDictionary<string, SymbolInfo> infos = Infos;
		if (infos == null)
		{
			throw new ConnectException();
		}
		foreach (SymbolInfo value in infos.Values)
		{
			if (value.Currency.StartsWith(symbol))
			{
				return value.Currency;
			}
		}
		return null;
	}

	private static Regex CommissionPattern(string groupName)
	{
		return CommissionPatterns.GetOrAdd(groupName, (string g) => new Regex(g.Replace(".", "\\.").Replace("\\", "\\\\").Replace("*", ".*"), RegexOptions.Compiled));
	}

	public ComissionInfo GetComission(string symbol)
	{
		ConcurrentDictionary<string, SymGroup> groups = Groups;
		if (groups == null)
		{
			throw new ConnectException();
		}
		if (groups.TryGetValue(symbol, out var value))
		{
			string groupName = value.GroupName;
			ComissionInfo[] comissions = Comissions;
			if (comissions != null)
			{
				ComissionInfo[] array = comissions;
				foreach (ComissionInfo comissionInfo in array)
				{
					if (CommissionPattern(comissionInfo.GroupName).IsMatch(groupName))
					{
						return comissionInfo;
					}
				}
			}
			return null;
		}
		throw new Exception("Symbol not found: " + symbol);
	}

	public static bool AreEqual(Symbols s1, Symbols s2)
	{
		return SymbolTableEquality.Equal(SymbolTables.Of(s1), SymbolTables.Of(s2));
	}
}
