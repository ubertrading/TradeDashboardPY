using System.Collections.Concurrent;
using System.Collections.Generic;

namespace mtapi.mt5;

public static class ConcurrentBagHelper
{
	public static void AddRange<T>(this ConcurrentBag<T> @this, IEnumerable<T> toAdd)
	{
		foreach (T item in toAdd)
		{
			@this.Add(item);
		}
	}
}
