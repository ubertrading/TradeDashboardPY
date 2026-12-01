using System.Text;

namespace mtapi.mt5;

public class ConvertBytes
{
	public static string ToHex(byte[] bytes)
	{
		string text = "";
		foreach (byte b in bytes)
		{
			text = text + b.ToString("X").PadLeft(2, '0') + " ";
		}
		return text;
	}

	public static string ToAscii(byte[] bytes)
	{
		string text = "";
		for (int i = 0; i < bytes.Length; i++)
		{
			if (bytes[i] == 0)
			{
				text += " ";
				continue;
			}
			string text2 = text;
			char c = (char)bytes[i];
			text = text2 + c;
		}
		return text;
	}

	public static string ToUnicode(byte[] bytes)
	{
		string @string = Encoding.Unicode.GetString(bytes);
		string text = "";
		string text2 = @string;
		for (int i = 0; i < text2.Length; i++)
		{
			char c = text2[i];
			if (c == '\0')
			{
				break;
			}
			text += c;
		}
		return text;
	}
}
