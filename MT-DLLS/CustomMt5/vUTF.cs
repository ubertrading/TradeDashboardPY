namespace mtapi.mt5;

internal class vUTF
{
	public static byte[] toByte(string str)
	{
		byte[] array = new byte[str.Length];
		for (int i = 0; i < str.Length; i++)
		{
			array[i] = (byte)(str[i] & 0xFFu);
		}
		return array;
	}

	public static string toString(byte[] bytes, int offset)
	{
		string text = "";
		for (int i = offset; i < bytes.Length && bytes[i] != 0; i++)
		{
			string text2 = text;
			char c = (char)bytes[i];
			text = text2 + c;
		}
		return text;
	}
}
