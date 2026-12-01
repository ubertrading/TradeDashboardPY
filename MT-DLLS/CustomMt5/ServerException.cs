using System;

namespace mtapi.mt5;

public class ServerException : Exception
{
	public readonly Msg Code;

	public ServerException(Msg code)
		: base(TradeCodes.GetMesssage(code))
	{
		Code = code;
	}

	public ServerException(Msg code, string msg)
		: base(msg + " " + code)
	{
		Code = code;
	}
}
