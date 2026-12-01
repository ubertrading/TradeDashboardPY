using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace mtapi.mt5;

internal class ConnectorTask
{
	private MT5API QC;

	private ConnectHelper ConnectHelper;

	private Logger Log;

	private SemaphoreSlim ConnectLock = new SemaphoreSlim(1);

	public ConnectorTask(MT5API qc)
	{
		QC = qc;
		Log = qc.Log;
	}

	public async Task run(string host, int port, CancellationToken cancellation)
	{
		host = host.Trim();
		if (QC.DisallowLocalConnections && (host.StartsWith("192.168.") || host.StartsWith("10.")))
		{
			throw new ConnectException("Local network connections not allowed");
		}
		if (QC.Connected)
		{
			return;
		}
		ConnectHelper helper = ConnectHelper;
		if (helper != null && helper.IsAlive && !helper.Timeout && await helper.Join(cancellation))
		{
			if (helper.Exception != null)
			{
				throw helper.Exception;
			}
			return;
		}
		try
		{
			await ConnectLock.WaitAsync(cancellation);
		}
		catch (Exception)
		{
			Exception ex3 = new TimeoutException("Timeout exception ConnectLock await. Process: " + ConnectHelper.Process.Progress);
			QC.OnConnectCall(ex3, ConnectProgress.Exception);
			throw ex3;
		}
		try
		{
			if (QC.Connected)
			{
				return;
			}
			QC.Host = host;
			QC.Port = port;
			ConnectHelper = new ConnectHelper(QC);
			QC.CmdHandler?.StopCmdHandler();
			QC.Connection?.Close();
			ConnectHelper.Start(cancellation);
			if (await ConnectHelper.Join(cancellation))
			{
				if (ConnectHelper.Exception == null)
				{
					try
					{
						List<string> subscriptions = new List<string>(QC.Subscriptions());
						Order[] openedOrders = QC.GetOpenedOrders();
						foreach (Order order in openedOrders)
						{
							if ((order.OrderType == OrderType.Buy || order.OrderType == OrderType.Sell) && !subscriptions.Contains(order.Symbol))
							{
								subscriptions.Add(order.Symbol);
							}
						}
						if (subscriptions.Count > 0)
						{
							await QC.SubscribeForceIgnoreNotExistAsync(subscriptions.ToArray());
						}
						QC.UpdateProfitsAsync();
					}
					catch (Exception ex5)
					{
						Exception subEx = ex5;
						QC.Log?.warn("post-connect resubscribe skipped (socket not live): " + subEx.Message);
					}
					QC.OnConnectCall(null, ConnectProgress.Connected);
					return;
				}
				Exception ex;
				if (ConnectHelper.Exception.InnerException != null)
				{
					ex = ConnectHelper.Exception.InnerException;
					ex.Data["OriginalException"] = ConnectHelper.Exception.ToString();
				}
				else
				{
					ex = ConnectHelper.Exception;
				}
				if (!(ex is ServerException))
				{
					ex.SetMessage(ex.Message + ". Process: " + ConnectHelper.Process.Progress);
				}
				QC.OnConnectCall(ex, ConnectProgress.Exception);
				throw ex;
			}
			Exception ex2 = new TimeoutException("Not connected: the connect deadline elapsed at stage: " + ConnectHelper.Process.StageDetail() + ". Process: " + ConnectHelper.Process.Progress);
			QC.OnConnectCall(ex2, ConnectProgress.Exception);
			throw ex2;
		}
		finally
		{
			ConnectLock.Release();
		}
	}
}
