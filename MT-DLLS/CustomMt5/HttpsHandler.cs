using System;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace mtapi.mt5;

internal sealed class HttpsHandler : SocksHandler
{
	private string m_Password;

	private int m_receivedNewlineChars;

	private string Password
	{
		get
		{
			return m_Password;
		}
		set
		{
			if (value == null)
			{
				throw new ArgumentNullException();
			}
			m_Password = value;
		}
	}

	public HttpsHandler(Socket server)
		: this(server, "")
	{
	}

	public HttpsHandler(Socket server, string user)
		: this(server, user, "")
	{
	}

	public HttpsHandler(Socket server, string user, string pass)
		: base(server, user)
	{
		Password = pass;
	}

	private byte[] GetConnectBytes(string host, int port)
	{
		StringBuilder stringBuilder = new StringBuilder();
		stringBuilder.Append($"CONNECT {host}:{port} HTTP/1.1\r\n");
		stringBuilder.Append($"Host: {host}:{port}\r\n");
		if (!string.IsNullOrEmpty(base.Username))
		{
			string arg = Convert.ToBase64String(Encoding.ASCII.GetBytes($"{base.Username}:{Password}"));
			stringBuilder.Append($"Proxy-Authorization: Basic {arg}\r\n");
		}
		stringBuilder.Append("\r\n");
		return Encoding.ASCII.GetBytes(stringBuilder.ToString());
	}

	private void VerifyConnectHeader(byte[] buffer)
	{
		string @string = Encoding.ASCII.GetString(buffer);
		if ((!@string.StartsWith("HTTP/1.1 ", StringComparison.OrdinalIgnoreCase) && !@string.StartsWith("HTTP/1.0 ", StringComparison.OrdinalIgnoreCase)) || !@string.EndsWith(" "))
		{
			throw new ProtocolViolationException();
		}
		string text = @string.Substring(9, 3);
		if (text != "200")
		{
			throw new ProxyException("Invalid HTTP status. Code: " + text);
		}
	}

	public override void Negotiate(IPEndPoint remoteEP)
	{
		if (remoteEP == null)
		{
			throw new ArgumentNullException();
		}
		Negotiate(remoteEP.Address.ToString(), remoteEP.Port);
	}

	public override void Negotiate(string host, int port)
	{
		if (host == null)
		{
			throw new ArgumentNullException();
		}
		if (port <= 0 || port > 65535 || host.Length > 255)
		{
			throw new ArgumentException();
		}
		byte[] connectBytes = GetConnectBytes(host, port);
		if (base.Server.Send(connectBytes, 0, connectBytes.Length, SocketFlags.None) < connectBytes.Length)
		{
			throw new SocketException(10054);
		}
		connectBytes = ReadBytes(13);
		VerifyConnectHeader(connectBytes);
		int num = 0;
		connectBytes = new byte[1];
		while (num < 4)
		{
			if (base.Server.Receive(connectBytes, 0, 1, SocketFlags.None) == 0)
			{
				throw new SocketException(10054);
			}
			byte b = connectBytes[0];
			num = ((b != ((num % 2 == 0) ? 13 : 10)) ? ((b == 13) ? 1 : 0) : (num + 1));
		}
	}

	public override IAsyncProxyResult BeginNegotiate(IPEndPoint remoteEP, HandShakeComplete callback, IPEndPoint proxyEndPoint)
	{
		return BeginNegotiate(remoteEP.Address.ToString(), remoteEP.Port, callback, proxyEndPoint);
	}

	public override IAsyncProxyResult BeginNegotiate(string host, int port, HandShakeComplete callback, IPEndPoint proxyEndPoint)
	{
		ProtocolComplete = callback;
		base.Buffer = GetConnectBytes(host, port);
		base.Server.BeginConnect(proxyEndPoint, OnConnect, base.Server);
		base.AsyncResult = new IAsyncProxyResult();
		return base.AsyncResult;
	}

	private void OnConnect(IAsyncResult ar)
	{
		try
		{
			base.Server.EndConnect(ar);
		}
		catch (Exception error)
		{
			ProtocolComplete(error);
			return;
		}
		try
		{
			base.Server.BeginSend(base.Buffer, 0, base.Buffer.Length, SocketFlags.None, OnConnectSent, null);
		}
		catch (Exception error2)
		{
			ProtocolComplete(error2);
		}
	}

	private void OnConnectSent(IAsyncResult ar)
	{
		try
		{
			HandleEndSend(ar, base.Buffer.Length);
			base.Buffer = new byte[13];
			base.Received = 0;
			base.Server.BeginReceive(base.Buffer, 0, 13, SocketFlags.None, OnConnectReceive, base.Server);
		}
		catch (Exception error)
		{
			ProtocolComplete(error);
		}
	}

	private void OnConnectReceive(IAsyncResult ar)
	{
		try
		{
			HandleEndReceive(ar);
		}
		catch (Exception error)
		{
			ProtocolComplete(error);
			return;
		}
		try
		{
			if (base.Received < 13)
			{
				base.Server.BeginReceive(base.Buffer, base.Received, 13 - base.Received, SocketFlags.None, OnConnectReceive, base.Server);
				return;
			}
			VerifyConnectHeader(base.Buffer);
			ReadUntilHeadersEnd(readFirstByte: true);
		}
		catch (Exception error2)
		{
			ProtocolComplete(error2);
		}
	}

	private void ReadUntilHeadersEnd(bool readFirstByte)
	{
		while (base.Server.Available > 0 && m_receivedNewlineChars < 4)
		{
			if (!readFirstByte)
			{
				readFirstByte = false;
			}
			else if (base.Server.Receive(base.Buffer, 0, 1, SocketFlags.None) == 0)
			{
				throw new SocketException(10054);
			}
			if (base.Buffer[0] == ((m_receivedNewlineChars % 2 == 0) ? 13 : 10))
			{
				m_receivedNewlineChars++;
			}
			else
			{
				m_receivedNewlineChars = ((base.Buffer[0] == 13) ? 1 : 0);
			}
		}
		if (m_receivedNewlineChars == 4)
		{
			ProtocolComplete(null);
		}
		else
		{
			base.Server.BeginReceive(base.Buffer, 0, 1, SocketFlags.None, OnEndHeadersReceive, base.Server);
		}
	}

	private void OnEndHeadersReceive(IAsyncResult ar)
	{
		try
		{
			HandleEndReceive(ar);
			ReadUntilHeadersEnd(readFirstByte: false);
		}
		catch (Exception error)
		{
			ProtocolComplete(error);
		}
	}
}
