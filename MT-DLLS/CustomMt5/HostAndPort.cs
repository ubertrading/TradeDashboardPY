using System;
using System.Collections.Generic;

namespace mtapi.mt5;

public class HostAndPort
{
	public static KeyValuePair<string, int> Parse(string ip)
	{
		int value = 443;
		string text;
		if (ip.StartsWith("["))
		{
			int num = ip.IndexOf(']');
			if (num == -1)
			{
				throw new FormatException("Invalid IPv6 format");
			}
			text = ip.Substring(1, num - 1);
			if (num + 1 < ip.Length && ip[num + 1] == ':')
			{
				string s = ip.Substring(num + 2);
				value = int.Parse(s);
			}
		}
		else
		{
			int num2 = ip.LastIndexOf(':');
			if (num2 != -1 && ip.IndexOf(':') == num2)
			{
				text = ip.Substring(0, num2);
				value = int.Parse(ip.Substring(num2 + 1));
			}
			else
			{
				text = ip;
			}
		}
		return new KeyValuePair<string, int>(text.Trim(), value);
	}
}
