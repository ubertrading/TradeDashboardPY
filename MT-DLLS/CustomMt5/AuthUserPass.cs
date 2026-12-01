using System;
using System.Net.Sockets;
using System.Text;

namespace mtapi.mt5;

internal sealed class AuthUserPass : AuthMethod
{
	private string m_Username;

	private string m_Password;

	private string Username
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

	public AuthUserPass(Socket server, string user, string pass)
		: base(server)
	{
		Username = user;
		Password = pass;
	}

	private byte[] GetAuthenticationBytes()
	{
		byte[] array = new byte[3 + Username.Length + Password.Length];
		array[0] = 1;
		array[1] = (byte)Username.Length;
		Array.Copy(Encoding.ASCII.GetBytes(Username), 0, array, 2, Username.Length);
		array[Username.Length + 2] = (byte)Password.Length;
		Array.Copy(Encoding.ASCII.GetBytes(Password), 0, array, Username.Length + 3, Password.Length);
		return array;
	}

	private int GetAuthenticationLength()
	{
		return 3 + Username.Length + Password.Length;
	}

	public override void Authenticate()
	{
		if (base.Server.Send(GetAuthenticationBytes()) < GetAuthenticationLength())
		{
			throw new SocketException(10054);
		}
		byte[] array = new byte[2];
		int num;
		for (int i = 0; i != 2; i += num)
		{
			num = base.Server.Receive(array, i, 2 - i, SocketFlags.None);
			if (num == 0)
			{
				throw new SocketException(10054);
			}
		}
		if (array[1] != 0)
		{
			base.Server.Close();
			throw new ProxyException("Username/password combination rejected.");
		}
	}

	public override void BeginAuthenticate(HandShakeComplete callback)
	{
		CallBack = callback;
		base.Server.BeginSend(GetAuthenticationBytes(), 0, GetAuthenticationLength(), SocketFlags.None, OnSent, base.Server);
	}

	private void OnSent(IAsyncResult ar)
	{
		try
		{
			if (base.Server.EndSend(ar) < GetAuthenticationLength())
			{
				throw new SocketException(10054);
			}
			base.Buffer = new byte[2];
			base.Server.BeginReceive(base.Buffer, 0, 2, SocketFlags.None, OnReceive, base.Server);
		}
		catch (Exception error)
		{
			CallBack(error);
		}
	}

	private void OnReceive(IAsyncResult ar)
	{
		try
		{
			int num = base.Server.EndReceive(ar);
			if (num <= 0)
			{
				throw new SocketException(10054);
			}
			base.Received += num;
			if (base.Received == base.Buffer.Length)
			{
				if (base.Buffer[1] != 0)
				{
					throw new ProxyException("Username/password combination not accepted.");
				}
				CallBack(null);
			}
			else
			{
				base.Server.BeginReceive(base.Buffer, base.Received, base.Buffer.Length - base.Received, SocketFlags.None, OnReceive, base.Server);
			}
		}
		catch (Exception error)
		{
			CallBack(error);
		}
	}
}
