using System;

namespace mtapi.mt5;

internal class LoginRcv1 : FromBufReader
{
	private int s0;

	public Msg StatusCode;

	public int CertType;

	private long SerialNumber;

	public int PassLength;

	public short TradeBuild;

	public short SymBuild;

	public byte[] CryptKey;

	internal override object ReadFromBuf(InBuf buf)
	{
		int num = buf.CurrentIndex + 44;
		LoginRcv1 loginRcv = new LoginRcv1();
		loginRcv.s0 = BitConverter.ToInt32(buf.Bytes(4), 0);
		loginRcv.StatusCode = (Msg)BitConverter.ToInt32(buf.Bytes(4), 0);
		loginRcv.CertType = BitConverter.ToInt32(buf.Bytes(4), 0);
		loginRcv.SerialNumber = BitConverter.ToInt64(buf.Bytes(8), 0);
		loginRcv.PassLength = BitConverter.ToInt32(buf.Bytes(4), 0);
		loginRcv.TradeBuild = BitConverter.ToInt16(buf.Bytes(2), 0);
		loginRcv.SymBuild = BitConverter.ToInt16(buf.Bytes(2), 0);
		loginRcv.CryptKey = new byte[16];
		for (int i = 0; i < 16; i++)
		{
			loginRcv.CryptKey[i] = buf.Byte();
		}
		if (buf.CurrentIndex != num)
		{
			throw new Exception("Wrong reading from buffer(buf.CurrentIndex != endInd): " + buf.CurrentIndex + " != " + num);
		}
		return loginRcv;
	}
}
