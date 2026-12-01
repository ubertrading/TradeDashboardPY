using System;
using System.Net.Sockets;

namespace mtapi.mt5;

internal abstract class AuthMethod
{
	private byte[] m_Buffer;

	private Socket m_Server;

	protected HandShakeComplete CallBack;

	private int m_Received;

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

	public AuthMethod(Socket server)
	{
		Server = server;
	}

	public abstract void Authenticate();

	public abstract void BeginAuthenticate(HandShakeComplete callback);
}
