using System;

namespace mtapi.mt5;

public struct OrderProgressEventArgs
{
	public int TempID;

	public ProgressType Type;

	public Exception Exception;

	public override string ToString()
	{
		string text = TempID + " " + Type.ToString() + " " + Exception;
		if (Exception != null)
		{
			text = text + " " + Exception.Message;
		}
		return text;
	}
}
