using System.Collections.Concurrent;
using System.Threading.Tasks;

namespace mtapi.mt5;

internal class AsyncBroadcastEvent
{
	private readonly ConcurrentBag<TaskCompletionSource<bool>> Waiters = new ConcurrentBag<TaskCompletionSource<bool>>();

	public Task WaitAsync()
	{
		TaskCompletionSource<bool> taskCompletionSource = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
		Waiters.Add(taskCompletionSource);
		return taskCompletionSource.Task;
	}

	public void Pulse()
	{
		TaskCompletionSource<bool> result;
		while (Waiters.TryTake(out result))
		{
			result.TrySetResult(result: true);
		}
	}
}
