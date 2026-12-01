using System;

namespace mtapi.mt5;

public class ConnectionException : ApplicationException
{
	public ConnectionException(string message)
		: base(message)
	{
	}
}
