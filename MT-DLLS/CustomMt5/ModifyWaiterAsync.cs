using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;

namespace mtapi.mt5;

public sealed class ModifyWaiterAsync : IDisposable
{
	private readonly MT5API _client;

	private readonly int _requestId;

	private readonly CancellationTokenSource _cts;

	private readonly TaskCompletionSource<bool> _tcs;

	private volatile bool _disposed;

	private readonly ConcurrentBag<OrderProgress> _progressList = new ConcurrentBag<OrderProgress>();

	public ModifyWaiterAsync(MT5API client, int requestId, int timeoutMs)
	{
		_client = client ?? throw new ArgumentNullException("client");
		_requestId = requestId;
		_cts = new CancellationTokenSource(timeoutMs);
		_tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
		_client.ProgressWaiters.TryAdd(OnProgress, 0);
		_cts.Token.Register(delegate
		{
			if (!_tcs.Task.IsCompleted)
			{
				_tcs.TrySetException(new TradeTimeoutException("Trade timeout"));
			}
		});
	}

	private void OnProgress(MT5API sender, OrderProgress progress)
	{
		if (progress.TradeRequest.RequestId == _requestId)
		{
			_progressList.Add(progress);
			Msg status = progress.TradeResult.Status;
			if (status != Msg.REQUEST_ACCEPTED && status != Msg.REQUEST_ON_WAY && status != Msg.REQUEST_EXECUTED && status != 0 && status != Msg.ORDER_PLACED)
			{
				_tcs.TrySetException(new ServerException(status));
			}
			else if (status == Msg.REQUEST_EXECUTED)
			{
				_tcs.TrySetResult(result: true);
			}
		}
	}

	public async Task WaitAsync()
	{
		try
		{
			await _tcs.Task.ConfigureAwait(continueOnCapturedContext: false);
		}
		finally
		{
			Dispose();
		}
	}

	public void Dispose()
	{
		if (!_disposed)
		{
			_disposed = true;
			_client.ProgressWaiters.TryRemove(OnProgress, out var _);
			_cts.Dispose();
		}
	}
}
