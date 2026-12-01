namespace mtapi.mt5;

internal class PackEncrypt
{
	private byte EncryptByte = 0;

	private int EncryptIndex = 0;

	internal byte[] CryptKey;

	internal PackEncrypt(byte[] cryptKey)
	{
		CryptKey = cryptKey;
	}

	internal void EncryptPacket(OutBuf buf)
	{
		for (int i = 9; i < buf.List.Count; i++)
		{
			byte encryptByte = buf.List[i];
			buf.List[i] ^= (byte)(EncryptByte + CryptKey[EncryptIndex % CryptKey.Length]);
			EncryptIndex++;
			EncryptByte = encryptByte;
		}
	}
}
