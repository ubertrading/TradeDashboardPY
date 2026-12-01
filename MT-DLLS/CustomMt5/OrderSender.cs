using System;
using System.IO;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace mtapi.mt5;

internal class OrderSender
{
	private Connection Connection;

	internal OrderSender(Connection connection)
	{
		Connection = connection;
	}

	public void Send(TradeRequest req)
	{
		OutBuf outBuf = new OutBuf();
		outBuf.Add((byte)0);
		WriteRequest(outBuf, req, 96, Connection.TradeBuild);
		if (Connection.TradeBuild <= 1891)
		{
			req.Volume /= 10000uL;
			req.s174 /= 10000L;
		}
		ProtectTradeRequest(req, outBuf);
		Connection.SendCompress(108, outBuf).Wait();
	}

	public static void check(byte[] src)
	{
		try
		{
			string[] array = File.ReadAllLines("C:\\YandexDisk\\Tim\\java\\mt5api\\ar.txt");
			int num = 0;
			string[] array2 = array;
			foreach (string text in array2)
			{
				if (text.Trim().StartsWith("["))
				{
					num = Convert.ToInt32(text.Substring(text.IndexOf("[") + 1, text.IndexOf("]") - text.IndexOf("[") - 1), 16);
					byte b = hexToByte(text.Substring(text.IndexOf("0x", 5) + 2, text.IndexOf("'") - text.IndexOf("0x", 5) - 3));
					if (num > src.Length - 1)
					{
						throw new Exception(num + " big " + (src.Length - 1));
					}
					if (src[num] != b)
					{
						throw new Exception(num + " " + src[num] + " not " + b);
					}
				}
			}
			if (num != src.Length - 1)
			{
				throw new Exception(num + "!=" + (src.Length - 1));
			}
		}
		catch (IOException ex)
		{
			throw ex;
		}
	}

	public static byte hexToByte(string hexString)
	{
		return Convert.ToByte(hexString, 16);
	}

	private void equal(byte[] ar1, byte[] ar2)
	{
		if (ar1.Length != ar2.Length)
		{
			throw new Exception("len not equal");
		}
		for (int i = 0; i < ar1.Length; i++)
		{
			if (ar1[i] != ar2[i])
			{
				throw new Exception("not equal " + i);
			}
		}
	}

	private void ProtectTradeRequest(TradeRequest req, OutBuf buf)
	{
		if (Connection.ProtectKey != null || Connection.QC.PfxFile != null)
		{
			CryptRequestProtectKey(req, buf);
		}
		else
		{
			CryptRequestAccountLogon(req, buf);
		}
	}

	private void CryptRequestProtectKey(TradeRequest req, OutBuf buf)
	{
		if (Connection.ProtectKey == null)
		{
			if (((uint)Connection.QC.Account.TradeFlags & 8u) != 0 || Connection.QC.PfxFile == null)
			{
				throw new InvestorModeException("Investor mode");
			}
			X509Certificate2Collection x509Certificate2Collection = new X509Certificate2Collection();
			x509Certificate2Collection.Import(Connection.QC.PfxFile, Connection.QC.PfxFilePassword, X509KeyStorageFlags.Exportable);
			byte[] array = null;
			X509Certificate2 x509Certificate = null;
			X509Certificate2Enumerator enumerator = x509Certificate2Collection.GetEnumerator();
			while (enumerator.MoveNext())
			{
				X509Certificate2 current = enumerator.Current;
				if (current.GetRSAPrivateKey() != null)
				{
					x509Certificate = current;
				}
			}
			if (x509Certificate == null)
			{
				throw new ConnectionException("RSA private key not found");
			}
			using (RSA rSA = x509Certificate.GetRSAPrivateKey())
			{
				if (rSA != null)
				{
					array = rSA.SignData(UDT.GetBytes(req), HashAlgorithmName.SHA1, RSASignaturePadding.Pkcs1);
				}
			}
			Array.Reverse((Array)array, 0, array.Length);
			buf.ByteToBuffer(44);
			buf.LongToBuffer((uint)array.Length);
			buf.DataToBuffer(array);
		}
		else
		{
			byte[] array2 = Connection.ProtectKey;
			Array.Resize(ref array2, 32);
			byte[] array3 = new byte[64];
			array2.CopyTo(array3, 0);
			byte[] array4 = new byte[64];
			array2.CopyTo(array4, 0);
			for (int i = 0; i < 64; i++)
			{
				array3[i] ^= 54;
				array4[i] ^= 92;
			}
			byte[] bytes = UDT.GetBytes(req);
			byte[] array5 = new byte[32];
			Sha256 sha = new Sha256();
			sha.AddData(array3, 0u, (uint)array3.Length);
			sha.AddData(bytes, 0u, (uint)bytes.Length);
			sha.GetHash().CopyTo(array5, 0);
			sha = new Sha256();
			sha.AddData(array4, 0u, (uint)array4.Length);
			sha.AddData(array5, 0u, (uint)array5.Length);
			byte[] array6 = new byte[32];
			sha.GetHash().CopyTo(array6, 0);
			buf.Add((byte)85);
			buf.Add(32);
			buf.Add(array6);
		}
	}

	private void CryptRequestAccountLogon(TradeRequest req, OutBuf buf)
	{
		string text = Connection.QC.Password ?? "";
		if (text.Length > 16)
		{
			text = text.Substring(0, 16);
		}
		byte[] array = new byte[8 + text.Length * 2 + 4];
		BitConverter.GetBytes(Connection.QC.User).CopyTo(array, 0);
		Encoding.Unicode.GetBytes(text).CopyTo(array, 8);
		Encoding.Unicode.GetBytes("MQ").CopyTo(array, 8 + text.Length * 2);
		MD5Managed mD5Managed = new MD5Managed();
		mD5Managed.HashCore(array, 0, array.Length);
		mD5Managed.HashFinal();
		byte[] hash = mD5Managed.Hash;
		byte[] bytes = UDT.GetBytes(req);
		byte[] v = MD5Managed.KeyedHash(hash, bytes);
		buf.ByteToBuffer(45);
		buf.LongToBuffer(16u);
		buf.DataToBuffer(v);
	}

	private void WriteRequest(OutBuf buf, TradeRequest req, int mode, int tradeBuild)
	{
		switch (mode)
		{
		case 0:
		case 4:
		case 5:
		case 7:
		case 8:
		case 9:
		case 32:
		case 33:
		case 34:
		case 35:
		case 36:
		case 66:
		case 67:
		case 69:
		case 73:
		case 96:
		case 97:
		case 98:
		case 99:
		case 100:
		case 101:
			if (tradeBuild > 1891)
			{
				break;
			}
			throw new NotImplementedException();
		}
		buf.Add(UDT.GetBytes(req));
	}
}
