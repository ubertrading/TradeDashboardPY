using System;
using System.Reflection;

namespace mtapi.mt5;

internal static class ExceptionExtensions
{
	internal static void SetMessage(this Exception exception, string message)
	{
		if (exception == null)
		{
			throw new ArgumentNullException("exception");
		}
		Type typeFromHandle = typeof(Exception);
		BindingFlags bindingAttr = BindingFlags.Instance | BindingFlags.NonPublic;
		FieldInfo field = typeFromHandle.GetField("_message", bindingAttr);
		field.SetValue(exception, message);
	}
}
