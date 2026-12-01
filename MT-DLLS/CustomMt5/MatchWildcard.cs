namespace mtapi.mt5;

internal static class MatchWildcard
{
	internal static bool IsMatch(string wildcard, string str)
	{
		if (wildcard == null || str == null)
		{
			return false;
		}
		bool result = false;
		int i = 0;
		while (i < wildcard.Length)
		{
			if (wildcard[i] == ' ' || wildcard[i] == ',')
			{
				i++;
				continue;
			}
			int num;
			for (num = i; i < wildcard.Length && wildcard[i] != ',' && i - num < 255; i++)
			{
			}
			string text = wildcard.Substring(num, i - num).TrimEnd(' ', ',');
			if (text.Length != 0 && text[0] == '!' && Match(text, str))
			{
				return false;
			}
			if (Match(text, str))
			{
				result = true;
			}
			i++;
		}
		return result;
	}

	private static char At(string s, int i)
	{
		return (i >= 0 && i < s.Length) ? s[i] : '\0';
	}

	private static bool Match(string w, string s)
	{
		int i;
		for (i = 0; At(w, i) == '!'; i++)
		{
		}
		bool flag = false;
		int num = -1;
		if (At(w, i) == '*')
		{
			for (; At(w, i) == '*'; i++)
			{
			}
			flag = true;
			num = i - 1;
		}
		int num2 = 0;
		while (At(s, num2) != 0 && At(w, i) != 0)
		{
			if (At(s, num2) != At(w, i))
			{
				if (!flag)
				{
					break;
				}
				num2++;
				continue;
			}
			int num3 = -1;
			bool flag2 = false;
			for (; At(w, i) != 0 && At(w, i) != '*'; i++)
			{
				if (At(s, num2) == '\0')
				{
					break;
				}
				if (At(s, num2) != At(w, i))
				{
					flag2 = true;
					break;
				}
				if (num3 < 0)
				{
					num3 = num2;
				}
				num2++;
			}
			if (flag2)
			{
				if (!flag)
				{
					break;
				}
				i = num;
			}
			if (At(w, i) == '\0')
			{
				if (At(s, num2) == '\0')
				{
					break;
				}
				i = num;
				if (!flag)
				{
					break;
				}
			}
			else if (At(s, num2) == '\0')
			{
				for (; At(w, i) == '*'; i++)
				{
				}
				break;
			}
			while (At(w, i) == '*')
			{
				num = i++;
			}
			if (At(w, i) == '\0')
			{
				break;
			}
			flag = true;
			num2 = ((num3 >= 0) ? (num3 + 1) : (num2 + 1));
		}
		return i >= 0 && At(w, i) == '\0';
	}
}
