using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Threading;
using System.Threading.Tasks;

namespace mtapi.mt5;

internal class SecureSocket
{
	internal readonly Logger Log;

	internal Socket Sock;

	internal PackDecrypt Decryptor;

	internal PackEncrypt Encryptor;

	internal ClientWebSocket ExLoginWebsocket;

	internal int IoTimeoutMs = 30000;

	private readonly ConcurrentQueue<byte[]> _rxQ = new ConcurrentQueue<byte[]>();

	private readonly SemaphoreSlim _rxSignal = new SemaphoreSlim(0);

	private volatile Exception _rxError;

	private volatile bool _rxClosed;

	private Thread _rxThread;

	private byte[] _rxLeftover;

	private int _rxLeftoverPos;

	public SecureSocket()
	{
		Log = new Logger(this);
	}

	private async Task<T> WithTimeout<T>(Task<T> op, string what)
	{
		if (op.IsCompleted)
		{
			return await op;
		}
		using (CancellationTokenSource cts = new CancellationTokenSource())
		{
			if (await Task.WhenAny(new Task[2]
			{
				op,
				Task.Delay(IoTimeoutMs, cts.Token)
			}) == op)
			{
				cts.Cancel();
				return await op;
			}
		}
		Close();
		throw new ConnectException($"Disconnected: {what} timed out after {IoTimeoutMs} ms");
	}

	public async Task Send(byte[] buf)
	{
		try
		{
			Socket sock = Sock;
			if (sock == null)
			{
				throw new ConnectException("Disconnected");
			}
			await WithTimeout(SocketTaskExtensions.SendAsync(sock, new ArraySegment<byte>(buf), SocketFlags.None), "send");
		}
		catch (ConnectException)
		{
			throw;
		}
		catch (Exception ex3)
		{
			Exception ex = ex3;
			throw new ConnectException("Disconnected: " + ex.Message);
		}
	}

	private void StartReceiver()
	{
		_rxThread = new Thread((ThreadStart)delegate
		{
			byte[] array = new byte[262144];
			long num = 0L;
			long num2 = 0L;
			try
			{
				while (true)
				{
					Socket sock = Sock;
					if (sock == null)
					{
						break;
					}
					int num3 = sock.Receive(array, 0, array.Length, SocketFlags.None);
					if (num3 <= 0)
					{
						break;
					}
					num += num3;
					num2++;
					byte[] array2 = new byte[num3];
					Buffer.BlockCopy(array, 0, array2, 0, num3);
					_rxQ.Enqueue(array2);
					_rxSignal.Release();
				}
			}
			catch (Exception rxError)
			{
				_rxError = rxError;
			}
			finally
			{
				_rxClosed = true;
				_rxSignal.Release();
			}
		});
		_rxThread.IsBackground = true;
		_rxThread.Name = "mt5-rx";
		_rxThread.Start();
	}

	public async Task<byte[]> Receive(int count)
	{
		byte[] buf = new byte[count];
		int take;
		for (int got = 0; got < count; got += take)
		{
			if (_rxLeftover == null || _rxLeftoverPos >= _rxLeftover.Length)
			{
				while (!_rxQ.TryDequeue(out _rxLeftover))
				{
					if (_rxError != null)
					{
						throw new ConnectException("Disconnected: " + _rxError.Message);
					}
					if (_rxClosed && _rxQ.IsEmpty)
					{
						throw new ConnectException("Server closed the socket");
					}
					await _rxSignal.WaitAsync(IoTimeoutMs).ConfigureAwait(continueOnCapturedContext: false);
				}
				_rxLeftoverPos = 0;
			}
			take = Math.Min(count - got, _rxLeftover.Length - _rxLeftoverPos);
			Buffer.BlockCopy(_rxLeftover, _rxLeftoverPos, buf, got, take);
			_rxLeftoverPos += take;
		}
		if (ExLoginWebsocket != null)
		{
			ExLoginWebsocket.SendAsync(new ArraySegment<byte>(buf), WebSocketMessageType.Binary, endOfMessage: true, CancellationToken.None).Wait();
		}
		return buf;
	}

	public async Task Connect(string host, int port, CancellationToken cancellation)
	{
		Func<IPAddress, bool> filter = MT5API.ConnectAddressFilter;
		if (filter != null)
		{
			Sock = await ConnectFiltered(host, port, filter, cancellation);
			StartReceiver();
			return;
		}
		IPAddress ipLit;
		Socket socket = ((!IPAddress.TryParse(host, out ipLit) || ipLit.AddressFamily != AddressFamily.InterNetwork) ? new Socket(AddressFamily.InterNetworkV6, SocketType.Stream, ProtocolType.Tcp)
		{
			DualMode = true
		} : new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp));
		socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReceiveTimeout, 30000);
		socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.SendTimeout, 30000);
		socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.Debug, optionValue: true);
		try
		{
			socket.ReceiveBufferSize = 33554432;
		}
		catch
		{
		}
		await ConnectWithTimeout(socket, host, port, cancellation);
		Sock = socket;
		StartReceiver();
	}

	internal static async Task<IPAddress[]> ResolveAllowed(string host, Func<IPAddress, bool> filter, CancellationToken cancellation)
	{
		host = host?.Trim();
		if (string.IsNullOrEmpty(host))
		{
			throw new ConnectException("Host not specified");
		}
		IPAddress[] all;
		if (IPAddress.TryParse(host, out IPAddress literal))
		{
			all = new IPAddress[1] { literal };
		}
		else
		{
			Task<IPAddress[]> resolve = Dns.GetHostAddressesAsync(host);
			if (await Task.WhenAny(new Task[2]
			{
				resolve,
				Task.Delay(-1, cancellation)
			}) != resolve)
			{
				throw new TimeoutException("Resolving " + host + " timed out");
			}
			all = await resolve;
		}
		List<IPAddress> allowed = new List<IPAddress>();
		IPAddress[] array = all;
		foreach (IPAddress a2 in array)
		{
			IPAddress ip = MT5API.NormalizeAddress(a2);
			if (ip != null && !allowed.Contains(ip) && filter(ip))
			{
				allowed.Add(ip);
			}
		}
		if (allowed.Count == 0)
		{
			throw new ConnectException((all.Length == 0) ? ("Host " + host + " has no address") : ("Connection to " + host + " is not allowed (address " + string.Join(", ", Array.ConvertAll(all, (IPAddress a) => MT5API.NormalizeAddress(a).ToString())) + ")"));
		}
		return allowed.ToArray();
	}

	private static async Task<Socket> ConnectFiltered(string host, int port, Func<IPAddress, bool> filter, CancellationToken cancellation)
	{
		Exception last = null;
		IPAddress[] array = await ResolveAllowed(host, filter, cancellation);
		foreach (IPAddress ip in array)
		{
			Socket socket = CreateSocket(ip.AddressFamily == AddressFamily.InterNetwork);
			try
			{
				await ConnectEndPoint(socket, new IPEndPoint(ip, port), cancellation);
				return socket;
			}
			catch (TimeoutException)
			{
				throw;
			}
			catch (Exception ex)
			{
				last = ex;
			}
		}
		throw last ?? new ConnectException($"Cannot connect to {host}:{port}");
	}

	private static Socket CreateSocket(bool ipv4)
	{
		Socket socket = ((!ipv4) ? new Socket(AddressFamily.InterNetworkV6, SocketType.Stream, ProtocolType.Tcp) : new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp));
		socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReceiveTimeout, 30000);
		socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.SendTimeout, 30000);
		socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.Debug, optionValue: true);
		try
		{
			socket.ReceiveBufferSize = 33554432;
		}
		catch
		{
		}
		return socket;
	}

	private static async Task ConnectEndPoint(Socket socket, IPEndPoint ep, CancellationToken cancellation)
	{
		Task connectTask = SocketTaskExtensions.ConnectAsync(socket, ep);
		if (await Task.WhenAny(new Task[2]
		{
			connectTask,
			Task.Delay(-1, cancellation)
		}) != connectTask)
		{
			socket.Close();
			throw new TimeoutException("Connection attempt timed out");
		}
		try
		{
			await connectTask;
		}
		catch
		{
			socket.Close();
			throw;
		}
	}

	private async Task ConnectWithTimeout(Socket socket, string host, int port, CancellationToken cancellation)
	{
		Task connectTask = SocketTaskExtensions.ConnectAsync(socket, host, port);
		try
		{
			if (await Task.WhenAny(new Task[2]
			{
				connectTask,
				Task.Delay(-1, cancellation)
			}) == connectTask || socket.Connected)
			{
				return;
			}
			throw new TimeoutException("Connection attempt timed out");
		}
		finally
		{
			if (!socket.Connected)
			{
				socket.Close();
			}
		}
	}

	private async Task ConnectWithTimeoutProxy(ProxySocket socket, string host, int port, CancellationToken cancellation)
	{
		try
		{
			Task connectTask = Task.Run(delegate
			{
				socket.Connect(host, port);
			}, cancellation);
			await Task.WhenAny(new Task[2]
			{
				connectTask,
				Task.Delay(-1, cancellation)
			});
			cancellation.ThrowIfCancellationRequested();
			await connectTask;
			if (!socket.Connected)
			{
				throw new TimeoutException($"Connection attempt to {host}:{port} proxy {socket.ProxyEndPoint} failed or timed out.");
			}
		}
		catch (OperationCanceledException)
		{
			if (socket.Connected)
			{
				socket.Close();
			}
			throw new TimeoutException($"Connection attempt to {host}:{port} proxy {socket.ProxyEndPoint} timed out.");
		}
		catch (Exception)
		{
			if (!socket.Connected)
			{
				socket.Close();
			}
			throw;
		}
	}

	public async Task Connect(string targetHost, int targetPort, string proxyHost, int proxyPort, string proxyUser, string proxyPassword, ProxyTypes type, CancellationToken cancellation)
	{
		Func<IPAddress, bool> filter = MT5API.ConnectAddressFilter;
		if (filter != null && (type == ProxyTypes.None || string.IsNullOrWhiteSpace(proxyHost)))
		{
			await Connect(targetHost, targetPort, cancellation);
			return;
		}
		targetHost = targetHost.Trim();
		proxyHost = proxyHost.Trim();
		IPAddress ip;
		if (filter != null)
		{
			ip = Array.Find(await ResolveAllowed(proxyHost, filter, cancellation), (IPAddress a) => a.AddressFamily == AddressFamily.InterNetwork);
			if (ip == null)
			{
				throw new ConnectException("Proxy " + proxyHost + " has no allowed IPv4 address");
			}
			if (IPAddress.TryParse(targetHost, out IPAddress targetIp) && !filter(MT5API.NormalizeAddress(targetIp)))
			{
				throw new ConnectException("Connection to " + targetHost + " is not allowed");
			}
		}
		else if (!IPAddress.TryParse(proxyHost, out ip))
		{
			ip = Dns.GetHostEntry(proxyHost).AddressList[0];
		}
		ProxySocket socket = new ProxySocket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
		socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReceiveTimeout, 30000);
		socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.SendTimeout, 30000);
		socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.Debug, optionValue: true);
		socket.ProxyEndPoint = new IPEndPoint(ip, proxyPort);
		socket.ProxyUser = proxyUser;
		socket.ProxyPass = proxyPassword;
		socket.ProxyType = type;
		await ConnectWithTimeoutProxy(socket, targetHost, targetPort, cancellation);
		Sock = socket;
		StartReceiver();
		Log.trace("Connected to proxy server");
	}

	public void Close()
	{
		Log.trace($"[SecureSocket] Close() CALLED! STACK: {new System.Diagnostics.StackTrace(true)}");
		try
		{
			Sock?.Close();
		}
		catch (Exception)
		{
		}
	}

	internal void ResetForReconnect()
	{
		Close();
		try
		{
			_rxThread?.Join(2000);
		}
		catch
		{
		}
		Sock = null;
		byte[] result;
		while (_rxQ.TryDequeue(out result))
		{
		}
		_rxLeftover = null;
		_rxLeftoverPos = 0;
		_rxError = null;
		_rxClosed = false;
		while (_rxSignal.CurrentCount > 0)
		{
			try
			{
				if (!_rxSignal.Wait(0))
				{
					break;
				}
			}
			catch
			{
				break;
			}
		}
	}
}
