using System;
using System.Threading;

namespace mtapi.mt5;

internal class IAsyncProxyResult : IAsyncResult
{
	private bool m_Completed;

	private object m_StateObject;

	private ManualResetEvent m_WaitHandle;

	public bool IsCompleted => m_Completed;

	public bool CompletedSynchronously => false;

	public object AsyncState => m_StateObject;

	public WaitHandle AsyncWaitHandle
	{
		get
		{
			if (m_WaitHandle == null)
			{
				m_WaitHandle = new ManualResetEvent(initialState: false);
			}
			return m_WaitHandle;
		}
	}

	internal IAsyncProxyResult(object stateObject = null)
	{
		m_StateObject = stateObject;
		m_Completed = false;
		if (m_WaitHandle != null)
		{
			m_WaitHandle.Reset();
		}
	}

	internal void Reset()
	{
		m_StateObject = null;
		m_Completed = true;
		if (m_WaitHandle != null)
		{
			m_WaitHandle.Set();
		}
	}
}
