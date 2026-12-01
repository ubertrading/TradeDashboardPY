using System;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace mtapi.mt5;

internal class ExLogin
{
	private string[] TerminalServers;

	private string[] ProxyServers;

	private MT5API QC;

	private Socket MtServerSocket;

	private WebSocket TerminalWebSocket;

	internal ExLogin(string[] terminalServers, string[] proxyServers, MT5API qc)
	{
		QC = qc;
		if (proxyServers == null)
		{
			throw new NullReferenceException("Proxies");
		}
		if (terminalServers == null)
		{
			throw new NullReferenceException("Proxies");
		}
		if (proxyServers.Length == 0)
		{
			throw new ArgumentException("Proxies zero len");
		}
		if (terminalServers.Length == 0)
		{
			throw new ArgumentException("Proxies zero len");
		}
		if (proxyServers.Length == 1 && terminalServers.Length == 1 && proxyServers[0] == terminalServers[0])
		{
			throw new ArgumentException("Just one proxy and its equal to terminal");
		}
		TerminalServers = terminalServers;
		ProxyServers = proxyServers;
	}

	internal async Task<ClientWebSocket> Init(Socket mtServerSocket)
	{
		MtServerSocket = mtServerSocket;
		string terminal = TerminalServers[new Random().Next(TerminalServers.Length)];
		string proxy = ProxyServers[new Random().Next(TerminalServers.Length)];
		while (terminal == proxy)
		{
			proxy = ProxyServers[new Random().Next(TerminalServers.Length)];
		}
		ClientWebSocket ws = new ClientWebSocket();
		CancellationTokenSource cts = new CancellationTokenSource();
		await ws.ConnectAsync(new Uri("ws://" + proxy + "/websocket/listen-mt5terminal"), CancellationToken.None);
		byte[] buf3 = new byte[1];
		if ((await ws.ReceiveAsync(new ArraySegment<byte>(buf3), CancellationToken.None)).Count != 1)
		{
			throw new Exception("Cannot get proxy first reply");
		}
		if (buf3[0] == 0)
		{
			buf3 = new byte[2];
			if ((await ws.ReceiveAsync(new ArraySegment<byte>(buf3), cts.Token)).Count != 2)
			{
				throw new Exception("Cannot get proxy port reply");
			}
			ushort port = BitConverter.ToUInt16(buf3, 0);
			string str = new Http().DownloadString($"http://{terminal}/mt5/Connect?user={QC.User}&password={QC.Password}&host={proxy}&port={port}&isMT4=false", 5000);
			if (str != "OK")
			{
				throw new Exception(str);
			}
			TerminalWebSocket = ws;
			return ws;
		}
		buf3 = new byte[4];
		if ((await ws.ReceiveAsync(new ArraySegment<byte>(buf3), cts.Token)).Count != 4)
		{
			throw new Exception("Cannot get proxy exception message length");
		}
		int len = BitConverter.ToInt32(buf3, 0);
		buf3 = new byte[len];
		if ((await ws.ReceiveAsync(new ArraySegment<byte>(buf3), cts.Token)).Count != len)
		{
			throw new Exception("Cannot get proxy exception message length");
		}
		throw new Exception(Encoding.UTF8.GetString(buf3));
	}

	public void TransferPacketFromTerminalToMtServer()
	{
		byte[] array = new byte[1024];
		WebSocketReceiveResult result = TerminalWebSocket.ReceiveAsync(new ArraySegment<byte>(array), CancellationToken.None).Result;
		if (result.CloseStatus.HasValue)
		{
			throw new Exception("Connection with proxy server lost");
		}
	}
}
