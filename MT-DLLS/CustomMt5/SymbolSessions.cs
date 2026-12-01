using System.Collections;
using System.Collections.Generic;

namespace mtapi.mt5;

public class SymbolSessions : IEqualityComparer<SymbolSessions>, IEqualityComparer
{
	public List<Session>[] Quotes;

	public List<Session>[] Trades;

	public static bool AreEqual(SymbolSessions ss1, SymbolSessions ss2)
	{
		if (!AreSessionListsEqual(ss1.Quotes, ss2.Quotes))
		{
			return false;
		}
		if (!AreSessionListsEqual(ss1.Trades, ss2.Trades))
		{
			return false;
		}
		return true;
	}

	private static bool AreSessionListsEqual(List<Session>[] lists1, List<Session>[] lists2)
	{
		if (lists1 == null || lists2 == null)
		{
			return lists1 == lists2;
		}
		if (lists1.Length != lists2.Length)
		{
			return false;
		}
		for (int i = 0; i < lists1.Length; i++)
		{
			List<Session> list = lists1[i];
			List<Session> list2 = lists2[i];
			if (!AreSessionListsEqual(list, list2))
			{
				return false;
			}
		}
		return true;
	}

	private static bool AreSessionListsEqual(List<Session> list1, List<Session> list2)
	{
		if (list1 == null || list2 == null)
		{
			return list1 == list2;
		}
		if (list1.Count != list2.Count)
		{
			return false;
		}
		for (int i = 0; i < list1.Count; i++)
		{
			if (!AreSessionsEqual(list1[i], list2[i]))
			{
				return false;
			}
		}
		return true;
	}

	private static bool AreSessionsEqual(Session s1, Session s2)
	{
		return s1.StartTime == s2.StartTime && s1.EndTime == s2.EndTime;
	}

	public new bool Equals(object x, object y)
	{
		return AreEqual((SymbolSessions)x, (SymbolSessions)y);
	}

	public int GetHashCode(object obj)
	{
		return obj.GetHashCode();
	}

	public bool Equals(SymbolSessions x, SymbolSessions y)
	{
		return AreEqual(x, y);
	}

	public int GetHashCode(SymbolSessions obj)
	{
		return obj.GetHashCode();
	}
}
