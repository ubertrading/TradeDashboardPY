using System;

namespace mtapi.mt5;

public class DoubleRequestException : Exception
{
	public DoubleRequestException(string message)
		: base(message)
	{
	}
}
