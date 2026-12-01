using System;

namespace mtapi.mt5;

[Serializable]
public class ConnectException : Exception
{
	public ConnectException()
		: base("Not connected")
	{
	}

	public ConnectException(string message)
		: base(message)
	{
	}
}
