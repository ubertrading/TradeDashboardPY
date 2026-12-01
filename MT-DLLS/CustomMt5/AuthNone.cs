using System.Net.Sockets;

namespace mtapi.mt5;

internal sealed class AuthNone : AuthMethod
{
	public AuthNone(Socket server)
		: base(server)
	{
	}

	public override void Authenticate()
	{
	}

	public override void BeginAuthenticate(HandShakeComplete callback)
	{
		callback(null);
	}
}
