using System;
using System.Threading;
using System.Threading.Tasks;

namespace mtapi.mt5;

internal class ConnectHelper
{
	private Task _task;

	public Exception Exception = null;

	public bool Timeout = false;

	public ConnectLogs Process = new ConnectLogs();

	private MT5API QC;

	internal Connection Connection;

	internal CmdHandler CmdHandler;

	private volatile bool Established;

	public bool IsAlive => !_task.IsCompleted && !_task.IsCanceled && !_task.IsFaulted;

	public ConnectHelper(MT5API api)
	{
		QC = api;
	}

	private async Task Connect(CancellationToken cancellation)
	{
		try
		{
			await ConnectToAccount(cancellation);
		}
		catch (Exception ex2)
		{
			Exception ex = ex2;
			Exception = ex;
			Abandon();
		}
	}

	internal void Abandon()
	{
		if (!Established)
		{
			Connection?.Close();
			CmdHandler?.StopCmdHandler();
		}
	}

	public void Start(CancellationToken cancellation)
	{
		_task = Connect(cancellation);
	}

	public async Task<bool> Join(CancellationToken cancellation)
	{
		if (await Task.WhenAny(new Task[2]
		{
			_task,
			Task.Delay(-1, cancellation)
		}) == _task)
		{
			return true;
		}
		Timeout = true;
		Abandon();
		ConnectLogs process = Process;
		process.Progress = process.Progress + ", timeout at stage: " + Process.StageDetail();
		return false;
	}

	private async Task ConnectToAccount(CancellationToken cancellation)
	{
		Process.Progress += "ConnectThread started";
		using (cancellation.Register(Abandon))
		{
			Connection = new Connection(QC);
			await Connection.Login(bDataCenter: false, QC.Log, Process, cancellation);
			cancellation.ThrowIfCancellationRequested();
			Process.Progress += ", login done";
			CmdHandler = new CmdHandler(QC, Connection);
			Process.Progress += ", cmd handler started";
			Process.SetStage("waiting account info from " + QC.Host + ":" + QC.Port);
			Process.Progress += ", waiting account info";
			while (!CmdHandler.GotAccountInfo)
			{
				if (CmdHandler.AccountLoaderException != null)
				{
					throw CmdHandler.AccountLoaderException;
				}
				await Task.Delay(20, cancellation);
			}
			Symbols.AddInstance(QC?.ClusterSummary?.ServerName, QC?.Symbols);
			QC.RequestIds.Clear();
			// try
			// {
			// 	await Connection.SendPacket(10, new OutBuf());
			// }
			// catch (Exception pingEx)
			// {
			// 	ConnectLogs process = Process;
			// 	process.Progress = process.Progress + ", config-socket FINned post-config (session still established): " + pingEx.Message;
			// }
			Process.Progress += ", got account info";
			QC.SetConnection(Connection, CmdHandler);
			QC.ConnectTime = DateTime.Now;
			Established = true;
		}
	}
}
