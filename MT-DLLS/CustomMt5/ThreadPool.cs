using System;
using System.Threading;
using System.Threading.Tasks;

namespace mtapi.mt5;

internal class ThreadPool
{
	public static void QueueUserWorkItem(WaitCallback callBack, object state, int timeout)
	{
		Task.Run(delegate
		{
			try
			{
				callBack(state);
			}
			catch (Exception ex)
			{
				new Logger("ThreadPool").warn(ex, null);
			}
		});
	}
}
