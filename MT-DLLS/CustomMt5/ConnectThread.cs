using System;
using System.Threading;

namespace mtapi.mt5;

internal class ConnectThread
{
	private Thread Thread;

	public Exception Exception = null;

	public bool Timeout = false;

	public ConnectLogs Process = new ConnectLogs();

	private MT5API QC;

	internal Connection Connection;

	internal CmdHandler CmdHandler;

	private volatile bool Established;

	public bool IsAlive => Thread.IsAlive;

	public ConnectThread(MT5API api, int connectTimeout)
	{
		ConnectThread connectThread = this;
		QC = api;
		Thread = new Thread((ThreadStart)delegate
		{
			try
			{
				connectThread.ConnectToAccount(connectTimeout);
			}
			catch (Exception exception)
			{
				connectThread.Exception = exception;
				connectThread.Abandon();
			}
		});
	}

	public void Start()
	{
		Thread.Start();
	}

	public void Join()
	{
		Thread.Join();
	}

	public bool Join(int timeout)
	{
		if (Thread.Join(timeout))
		{
			return true;
		}
		Timeout = true;
		Abandon();
		Process.Progress += ", timeout";
		return false;
	}

	internal void Abandon()
	{
		QC.Log.trace($"[ConnectThread] Abandon() CALLED! Established={Established}, STACK: {new System.Diagnostics.StackTrace(true)}");
		if (!Established)
		{
			Connection?.Close();
			CmdHandler?.StopCmdHandler();
		}
	}

	private void ConnectToAccount(int connectTimeout)
	{
		Process.Progress += "ConnectThread started";
		Connection = new Connection(QC);
		CancellationToken token = new CancellationTokenSource(TimeSpan.FromMilliseconds(connectTimeout)).Token;
		Connection.Login(bDataCenter: false, QC.Log, Process, token).Wait();
		Process.Progress += ", login done";
		CmdHandler = new CmdHandler(QC, Connection);
		Process.Progress += ", cmd handler started";
		Process.Progress += ", waiting account info";
		DateTime dateTime = DateTime.UtcNow.AddMilliseconds(connectTimeout);
		while (!CmdHandler.GotAccountInfo)
		{
			if (CmdHandler.AccountLoaderException != null)
			{
				throw CmdHandler.AccountLoaderException;
			}
			if (DateTime.UtcNow > dateTime)
			{
				throw new TimeoutException($"No account info received in {connectTimeout} ms");
			}
			Thread.Sleep(100);
		}
		Symbols.AddInstance(QC?.ClusterSummary?.ServerName, QC?.Symbols);
		QC.RequestIds.Clear();
		// Connection.SendPacket(10, new OutBuf()).Wait();
		Process.Progress += ", got account info";
		QC.SetConnection(Connection, CmdHandler);
		QC.ConnectTime = DateTime.Now;
		Established = true;
	}
}
