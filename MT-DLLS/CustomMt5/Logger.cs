using System;

namespace mtapi.mt5;

public class Logger
{
	public delegate void OnMsgHandler(object sender, string msg, MsgType type);

	public delegate void OnMsgHandlerEx(object sender, string msg, MsgType type, Exception ex);

	public enum MsgType
	{
		Trace,
		Debug,
		Info,
		Warn,
		Error,
		Exception
	}

	private readonly object Parent;

	public static event OnMsgHandler OnMsg;

	public static event OnMsgHandlerEx OnMsgEx;

	public Logger(object parent)
	{
		Parent = parent;
	}

	public void trace(string msg)
	{
		onMsg(msg, MsgType.Trace);
	}

	private void onMsg(string msg, MsgType type, Exception ex = null)
	{
		try
		{
			if (Logger.OnMsg != null)
			{
				Logger.OnMsg(Parent, msg, type);
			}
			if (Logger.OnMsgEx != null)
			{
				Logger.OnMsgEx(Parent, msg, type, ex);
			}
		}
		catch (Exception)
		{
		}
	}

	public void debug(string msg)
	{
		onMsg(msg, MsgType.Debug);
	}

	public void info(string msg)
	{
		onMsg(msg, MsgType.Info);
	}

	public void warn(string msg)
	{
		onMsg(msg, MsgType.Warn);
	}

	public void error(string msg)
	{
		onMsg(msg, MsgType.Error);
	}

	public void error(Exception ex)
	{
		onMsg(ex?.Message + " " + ex?.InnerException?.Message, MsgType.Error, ex);
	}

	public void warn(Exception ex, MT5API qc)
	{
		string text = ex?.Message + " " + ex?.InnerException?.Message;
		if (qc != null)
		{
			text += $" ({qc.User} *** {qc.Host} {qc.Port} {qc.Server}  {qc.Id}) ";
		}
		onMsg(text, MsgType.Warn, ex);
	}

	public void exception(Exception ex, MT5API qc)
	{
		string text = ex?.Message + " " + ex?.InnerException?.Message;
		if (qc != null)
		{
			text += $" ({qc.User} *** {qc.Host} {qc.Port} {qc.Server}  {qc.Id}) ";
		}
		onMsg(ex?.Message + " " + ex?.InnerException?.Message, MsgType.Warn, ex);
	}
}
