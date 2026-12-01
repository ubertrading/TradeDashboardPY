using System;

namespace mtapi.mt5;

public class InvalidSymbolException : Exception
{
	public InvalidSymbolException(string message)
		: base(message)
	{
	}
}
