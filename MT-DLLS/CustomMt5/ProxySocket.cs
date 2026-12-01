using System;
using System.Net;
using System.Net.Sockets;

namespace mtapi.mt5;

public class ProxySocket : Socket
{
	private object m_State;

	private IPEndPoint m_ProxyEndPoint = null;

	private ProxyTypes m_ProxyType = ProxyTypes.None;

	private string m_ProxyUser = null;

	private string m_ProxyPass = null;

	private AsyncCallback CallBack = null;

	private IAsyncProxyResult m_AsyncResult;

	private Exception m_ToThrow = null;

	private int m_RemotePort;

	public IPEndPoint ProxyEndPoint
	{
		get
		{
			return m_ProxyEndPoint;
		}
		set
		{
			m_ProxyEndPoint = value;
		}
	}

	public ProxyTypes ProxyType
	{
		get
		{
			return m_ProxyType;
		}
		set
		{
			m_ProxyType = value;
		}
	}

	private object State
	{
		get
		{
			return m_State;
		}
		set
		{
			m_State = value;
		}
	}

	public string ProxyUser
	{
		get
		{
			return m_ProxyUser;
		}
		set
		{
			if (value == null)
			{
				throw new ArgumentNullException();
			}
			m_ProxyUser = value;
		}
	}

	public string ProxyPass
	{
		get
		{
			return m_ProxyPass;
		}
		set
		{
			if (value == null)
			{
				throw new ArgumentNullException();
			}
			m_ProxyPass = value;
		}
	}

	private IAsyncProxyResult AsyncResult
	{
		get
		{
			return m_AsyncResult;
		}
		set
		{
			m_AsyncResult = value;
		}
	}

	private Exception ToThrow
	{
		get
		{
			return m_ToThrow;
		}
		set
		{
			m_ToThrow = value;
		}
	}

	private int RemotePort
	{
		get
		{
			return m_RemotePort;
		}
		set
		{
			m_RemotePort = value;
		}
	}

	public ProxySocket(AddressFamily addressFamily, SocketType socketType, ProtocolType protocolType)
		: this(addressFamily, socketType, protocolType, "")
	{
	}

	public ProxySocket(AddressFamily addressFamily, SocketType socketType, ProtocolType protocolType, string proxyUsername)
		: this(addressFamily, socketType, protocolType, proxyUsername, "")
	{
	}

	public ProxySocket(AddressFamily addressFamily, SocketType socketType, ProtocolType protocolType, string proxyUsername, string proxyPassword)
		: base(addressFamily, socketType, protocolType)
	{
		ProxyUser = proxyUsername;
		ProxyPass = proxyPassword;
		ToThrow = new InvalidOperationException();
	}

	public new void Connect(EndPoint remoteEP)
	{
		if (remoteEP == null)
		{
			throw new ArgumentNullException("<remoteEP> cannot be null.");
		}
		if (base.ProtocolType != ProtocolType.Tcp || ProxyType == ProxyTypes.None || ProxyEndPoint == null)
		{
			base.Connect(remoteEP);
			return;
		}
		base.Connect((EndPoint)ProxyEndPoint);
		if (ProxyType == ProxyTypes.Https)
		{
			new HttpsHandler(this, ProxyUser, ProxyPass).Negotiate((IPEndPoint)remoteEP);
		}
		else if (ProxyType == ProxyTypes.Socks4)
		{
			new Socks4Handler(this, ProxyUser).Negotiate((IPEndPoint)remoteEP);
		}
		else if (ProxyType == ProxyTypes.Socks5)
		{
			new Socks5Handler(this, ProxyUser, ProxyPass).Negotiate((IPEndPoint)remoteEP);
		}
	}

	public new void Connect(string host, int port)
	{
		if (host == null)
		{
			throw new ArgumentNullException("<host> cannot be null.");
		}
		if (port <= 0 || port > 65535)
		{
			throw new ArgumentException("Invalid port " + port + " for " + host);
		}
		if (base.ProtocolType != ProtocolType.Tcp || ProxyType == ProxyTypes.None || ProxyEndPoint == null)
		{
			base.Connect((EndPoint)new IPEndPoint(Dns.GetHostEntry(host).AddressList[0], port));
			return;
		}
		base.Connect((EndPoint)ProxyEndPoint);
		if (ProxyType == ProxyTypes.Https)
		{
			new HttpsHandler(this, ProxyUser, ProxyPass).Negotiate(host, port);
		}
		else if (ProxyType == ProxyTypes.Socks4)
		{
			new Socks4Handler(this, ProxyUser).Negotiate(host, port);
		}
		else if (ProxyType == ProxyTypes.Socks5)
		{
			new Socks5Handler(this, ProxyUser, ProxyPass).Negotiate(host, port);
		}
	}

	public new IAsyncResult BeginConnect(EndPoint remoteEP, AsyncCallback callback, object state)
	{
		if (remoteEP == null)
		{
			throw new ArgumentNullException();
		}
		if (base.ProtocolType != ProtocolType.Tcp || ProxyType == ProxyTypes.None || ProxyEndPoint == null)
		{
			return base.BeginConnect(remoteEP, callback, state);
		}
		CallBack = callback;
		if (ProxyType == ProxyTypes.Https)
		{
			AsyncResult = new HttpsHandler(this, ProxyUser, ProxyPass).BeginNegotiate((IPEndPoint)remoteEP, OnHandShakeComplete, ProxyEndPoint);
			return AsyncResult;
		}
		if (ProxyType == ProxyTypes.Socks4)
		{
			AsyncResult = new Socks4Handler(this, ProxyUser).BeginNegotiate((IPEndPoint)remoteEP, OnHandShakeComplete, ProxyEndPoint);
			return AsyncResult;
		}
		if (ProxyType == ProxyTypes.Socks5)
		{
			AsyncResult = new Socks5Handler(this, ProxyUser, ProxyPass).BeginNegotiate((IPEndPoint)remoteEP, OnHandShakeComplete, ProxyEndPoint);
			return AsyncResult;
		}
		return null;
	}

	public new IAsyncResult BeginConnect(string host, int port, AsyncCallback callback, object state)
	{
		if (host == null)
		{
			throw new ArgumentNullException();
		}
		if (port <= 0 || port > 65535)
		{
			throw new ArgumentException();
		}
		CallBack = callback;
		if (base.ProtocolType != ProtocolType.Tcp || ProxyType == ProxyTypes.None || ProxyEndPoint == null)
		{
			RemotePort = port;
			AsyncResult = BeginDns(host, OnHandShakeComplete);
			return AsyncResult;
		}
		if (ProxyType == ProxyTypes.Https)
		{
			AsyncResult = new HttpsHandler(this, ProxyUser, ProxyPass).BeginNegotiate(host, port, OnHandShakeComplete, ProxyEndPoint);
			return AsyncResult;
		}
		if (ProxyType == ProxyTypes.Socks4)
		{
			AsyncResult = new Socks4Handler(this, ProxyUser).BeginNegotiate(host, port, OnHandShakeComplete, ProxyEndPoint);
			return AsyncResult;
		}
		if (ProxyType == ProxyTypes.Socks5)
		{
			AsyncResult = new Socks5Handler(this, ProxyUser, ProxyPass).BeginNegotiate(host, port, OnHandShakeComplete, ProxyEndPoint);
			return AsyncResult;
		}
		return null;
	}

	public new void EndConnect(IAsyncResult asyncResult)
	{
		if (asyncResult == null)
		{
			throw new ArgumentNullException();
		}
		if (!(asyncResult is IAsyncProxyResult))
		{
			base.EndConnect(asyncResult);
			return;
		}
		if (!asyncResult.IsCompleted)
		{
			asyncResult.AsyncWaitHandle.WaitOne();
		}
		if (ToThrow == null)
		{
			return;
		}
		throw ToThrow;
	}

	internal IAsyncProxyResult BeginDns(string host, HandShakeComplete callback)
	{
		try
		{
			Dns.BeginGetHostEntry(host, OnResolved, this);
			return new IAsyncProxyResult();
		}
		catch
		{
			throw new SocketException();
		}
	}

	private void OnResolved(IAsyncResult asyncResult)
	{
		try
		{
			IPHostEntry iPHostEntry = Dns.EndGetHostEntry(asyncResult);
			base.BeginConnect((EndPoint)new IPEndPoint(iPHostEntry.AddressList[0], RemotePort), (AsyncCallback?)OnConnect, State);
		}
		catch (Exception error)
		{
			OnHandShakeComplete(error);
		}
	}

	private void OnConnect(IAsyncResult asyncResult)
	{
		try
		{
			base.EndConnect(asyncResult);
			OnHandShakeComplete(null);
		}
		catch (Exception error)
		{
			OnHandShakeComplete(error);
		}
	}

	private void OnHandShakeComplete(Exception error)
	{
		if (error != null)
		{
			Close();
		}
		ToThrow = error;
		AsyncResult.Reset();
		if (CallBack != null)
		{
			CallBack(AsyncResult);
		}
	}
}
