namespace mtapi.mt5;

internal class PackDecrypt
{
	private byte DecryptByte = 0;

	private int DecryptIndex = 0;

	private byte[] CryptKey;

	internal PackDecrypt(byte[] cryptKey)
	{
		CryptKey = cryptKey;
	}

	internal byte[] Decrypt(byte[] bytes)
	{
		byte[] cryptKey = CryptKey;
		int num = cryptKey.Length - 1;
		bool flag = (cryptKey.Length & num) == 0;
		byte b = DecryptByte;
		int num2 = DecryptIndex;
		for (int i = 0; i < bytes.Length; i++)
		{
			byte b2 = bytes[i];
			b2 = (bytes[i] = (byte)(b2 ^ (byte)(b + cryptKey[flag ? (num2 & num) : (num2 % cryptKey.Length)])));
			num2++;
			b = b2;
		}
		DecryptByte = b;
		DecryptIndex = num2;
		return bytes;
	}
}
