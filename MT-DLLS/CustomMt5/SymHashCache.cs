using System.Collections.Concurrent;
using System.Collections.Generic;

namespace mtapi.mt5;

internal static class SymHashCache
{
	private sealed class Entry
	{
		public List<long> Pairs;

		public long MaxUpdateTime;

		public List<long> SubIds;

		public long SubMaxTime;

		public List<long> SymSetTimes;
	}

	private static readonly ConcurrentDictionary<string, Entry> Store = new ConcurrentDictionary<string, Entry>();

	private static string Key(MT5API qc)
	{
		return qc.Host + "_" + qc.Port + "_" + qc.User;
	}

	private static Entry Get(MT5API qc)
	{
		return Store.GetOrAdd(Key(qc), (string _) => new Entry());
	}

	public static void Save(MT5API qc, List<long> pairs, long maxUpdateTime)
	{
		if (pairs != null && pairs.Count >= 2)
		{
			Entry entry = Get(qc);
			entry.Pairs = new List<long>(pairs);
			entry.MaxUpdateTime = maxUpdateTime;
		}
	}

	public static bool Load(MT5API qc, out List<long> pairs, out long maxUpdateTime)
	{
		pairs = null;
		maxUpdateTime = 0L;
		if (Store.TryGetValue(Key(qc), out var value) && value.Pairs != null && value.Pairs.Count >= 2)
		{
			pairs = new List<long>(value.Pairs);
			maxUpdateTime = value.MaxUpdateTime;
			return true;
		}
		return false;
	}

	public static void SaveSubs(MT5API qc, List<long> ids, long maxTime)
	{
		Entry entry = Get(qc);
		entry.SubIds = ((ids == null) ? new List<long>() : new List<long>(ids));
		entry.SubMaxTime = maxTime;
	}

	public static bool LoadSubs(MT5API qc, out List<long> ids, out long maxTime)
	{
		ids = null;
		maxTime = 0L;
		if (Store.TryGetValue(Key(qc), out var value) && value.SubIds != null)
		{
			ids = new List<long>(value.SubIds);
			maxTime = value.SubMaxTime;
			return true;
		}
		return false;
	}

	public static void SaveSymSets(MT5API qc, List<long> times)
	{
		Entry entry = Get(qc);
		entry.SymSetTimes = ((times == null) ? new List<long>() : new List<long>(times));
	}

	public static bool LoadSymSets(MT5API qc, out List<long> times)
	{
		times = null;
		if (Store.TryGetValue(Key(qc), out var value) && value.SymSetTimes != null)
		{
			times = new List<long>(value.SymSetTimes);
			return true;
		}
		return false;
	}
}
