using System;
using System.Net;
using System.Net.Sockets;

namespace mtapi.mt5;

internal abstract class SocksHandler
{
	private Socket m_Server;

	private string m_Username;

	private IAsyncProxyResult m_AsyncResult;

	private byte[] m_Buffer;

	private int m_Received;

	protected HandShakeComplete ProtocolComplete;

	protected Socket Server
	{
		get
		{
			return m_Server;
		}
		set
		{
			if (value == null)
			{
				throw new ArgumentNullException();
			}
			m_Server = value;
		}
	}

	protected string Username
	{
		get
		{
			return m_Username;
		}
		set
		{
			if (value == null)
			{
				throw new ArgumentNullException();
			}
			m_Username = value;
		}
	}

	protected IAsyncProxyResult AsyncResult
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

	protected byte[] Buffer
	{
		get
		{
			return m_Buffer;
		}
		set
		{
			m_Buffer = value;
		}
	}

	protected int Received
	{
		get
		{
			return m_Received;
		}
		set
		{
			m_Received = value;
		}
	}

	public SocksHandler(Socket server, string user)
	{
		Server = server;
		Username = user;
	}

	protected byte[] PortToBytes(int port)
	{
		return new byte[2]
		{
			(byte)(port / 256),
			(byte)(port % 256)
		};
	}

	protected byte[] AddressToBytes(long address)
	{
		return new byte[4]
		{
			(byte)(address % 256),
			(byte)(address / 256 % 256),
			(byte)(address / 65536 % 256),
			(byte)(address / 16777216)
		};
	}

	protected byte[] ReadBytes(int count)
	{
		if (count <= 0)
		{
			throw new ArgumentException();
		}
		byte[] array = new byte[count];
		int num;
		for (int i = 0; i != count; i += num)
		{
			num = Server.Receive(array, i, count - i, SocketFlags.None);
			if (num == 0)
			{
				throw new SocketException(10054);
			}
		}
		return array;
	}

	protected void HandleEndReceive(IAsyncResult ar)
	{
		int num = Server.EndReceive(ar);
		if (num <= 0)
		{
			throw new SocketException(10054);
		}
		Received += num;
	}

	protected void HandleEndSend(IAsyncResult ar, int expectedLength)
	{
		if (Server.EndSend(ar) < expectedLength)
		{
			throw new SocketException(10054);
		}
	}

	public abstract void Negotiate(string host, int port);

	public abstract void Negotiate(IPEndPoint remoteEP);

	public abstract IAsyncProxyResult BeginNegotiate(IPEndPoint remoteEP, HandShakeComplete callback, IPEndPoint proxyEndPoint);

	public abstract IAsyncProxyResult BeginNegotiate(string host, int port, HandShakeComplete callback, IPEndPoint proxyEndPoint);
}
