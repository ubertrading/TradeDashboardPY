using System;
using System.Collections.Generic;
using System.Threading;

namespace mtapi.mt5;

internal class Connector
{
	private MT5API QC;

	private ConnectThread ConnectThread;

	private Logger Log;

	private SemaphoreSlim ConnectLock = new SemaphoreSlim(1);

	public Connector(MT5API qc)
	{
		QC = qc;
		Log = qc.Log;
	}

	public void run(int msTimeout, string host, int port, int msTotalTimeout)
	{
		host = host.Trim();
		if (QC.DisallowLocalConnections && (host.StartsWith("192.168.") || host.StartsWith("10.")))
		{
			throw new ConnectException("Local network connections not allowed");
		}
		while (true)
		{
			if (QC.Connected)
			{
				return;
			}
			ConnectThread connectThread = ConnectThread;
			if (connectThread != null && connectThread.IsAlive && !connectThread.Timeout && connectThread.Join(msTimeout))
			{
				if (connectThread.Exception != null)
				{
					throw connectThread.Exception;
				}
				return;
			}
			if (!ConnectLock.Wait(msTimeout))
			{
				Exception ex = new TimeoutException("Not connected in " + msTotalTimeout + " ms. Process: " + ConnectThread.Process.Progress);
				QC.OnConnectCall(ex, ConnectProgress.Exception);
				throw ex;
			}
			try
			{
				if (QC.Connected)
				{
					return;
				}
				connectThread = ConnectThread;
				if (connectThread != null && connectThread.IsAlive && !connectThread.Timeout)
				{
					continue;
				}
				QC.Host = host;
				QC.Port = port;
				ConnectThread = new ConnectThread(QC, msTimeout);
				QC.CmdHandler?.StopCmdHandler();
				QC.Connection?.Close();
				ConnectThread.Start();
				break;
			}
			finally
			{
				ConnectLock.Release();
			}
		}
		if (ConnectThread.Join(msTimeout))
		{
			if (ConnectThread.Exception == null)
			{
				List<string> list = new List<string>(QC.Subscriptions());
				Order[] openedOrders = QC.GetOpenedOrders();
				foreach (Order order in openedOrders)
				{
					if ((order.OrderType == OrderType.Buy || order.OrderType == OrderType.Sell) && !list.Contains(order.Symbol))
					{
						list.Add(order.Symbol);
					}
				}
				if (list.Count > 0)
				{
					QC.SubscribeForceIgnoreNotExist(list.ToArray());
				}
				QC.UpdateProfitsAsync();
				QC.OnConnectCall(null, ConnectProgress.Connected);
				return;
			}
			Exception ex2 = ((ConnectThread.Exception.InnerException == null) ? ConnectThread.Exception : ConnectThread.Exception.InnerException);
			if (!(ex2 is ServerException))
			{
				ex2.SetMessage(ex2.Message + ". Process: " + ConnectThread.Process.Progress);
			}
			QC.OnConnectCall(ex2, ConnectProgress.Exception);
			throw ex2;
		}
		Exception ex3 = new TimeoutException("Not connected in " + msTotalTimeout + " ms. Process: " + ConnectThread.Process.Progress);
		QC.OnConnectCall(ex3, ConnectProgress.Exception);
		throw ex3;
	}
}
