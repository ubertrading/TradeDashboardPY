using System;
using System.Security.Cryptography;
using System.Text;

namespace mtapi.mt5;

internal static class LicenseEnvelope
{
	internal const string DefaultKid = "enc-2026-11b";

	private const string DefaultModulus = "+uZm797XK0LWPs46amSsuTaXVKwePuKQnUM2kbd6JfhK56540yX1J1V38z9GmjtQDo5ulZv+hLRbzox/vCRvJelJhdlqJxRU+sURjGTfR2IZiIsggWQ6+Ubw44EPgZtDRcuOSQYjtuPYZjQWpUHsUNuwVlVO5s9c9KvGLgfoSQMYRFyO9WiYvxONv1anKeiZ0A8bxOXRvRDR4jmDJ6P73OKuvaAzOh5ZYt/9UPZQRVMmeZZaeuoV3WAIEEayQnd4SdA2AEq4RRv7GKIT22Rk3Jbfi4Du4VK5e12vdn38byItWiwe5c/tsVXzK7kZWZphRe+/yjW1CTXZdr/jRyGJVQ==";

	private const string DefaultExponent = "AQAB";

	internal static bool Available(MT5API qc)
	{
		try
		{
			ModExp(qc, out var _, out var _, out var _);
			return true;
		}
		catch
		{
			return false;
		}
	}

	private static void ModExp(MT5API qc, out byte[] mod, out byte[] exp, out string kid)
	{
		string s = (string.IsNullOrWhiteSpace(qc?.LicenseEncPublicKeyModulus) ? "+uZm797XK0LWPs46amSsuTaXVKwePuKQnUM2kbd6JfhK56540yX1J1V38z9GmjtQDo5ulZv+hLRbzox/vCRvJelJhdlqJxRU+sURjGTfR2IZiIsggWQ6+Ubw44EPgZtDRcuOSQYjtuPYZjQWpUHsUNuwVlVO5s9c9KvGLgfoSQMYRFyO9WiYvxONv1anKeiZ0A8bxOXRvRDR4jmDJ6P73OKuvaAzOh5ZYt/9UPZQRVMmeZZaeuoV3WAIEEayQnd4SdA2AEq4RRv7GKIT22Rk3Jbfi4Du4VK5e12vdn38byItWiwe5c/tsVXzK7kZWZphRe+/yjW1CTXZdr/jRyGJVQ==" : qc.LicenseEncPublicKeyModulus.Trim());
		string s2 = (string.IsNullOrWhiteSpace(qc?.LicenseEncPublicKeyExponent) ? "AQAB" : qc.LicenseEncPublicKeyExponent.Trim());
		kid = (string.IsNullOrWhiteSpace(qc?.LicenseEncKid) ? "enc-2026-11b" : qc.LicenseEncKid.Trim());
		mod = Convert.FromBase64String(s);
		exp = Convert.FromBase64String(s2);
	}

	internal static string Encrypt(string json, MT5API qc)
	{
		ModExp(qc, out var mod, out var exp, out var kid);
		byte[] array = new byte[64];
		byte[] array2 = new byte[16];
		using (RandomNumberGenerator randomNumberGenerator = RandomNumberGenerator.Create())
		{
			randomNumberGenerator.GetBytes(array);
			randomNumberGenerator.GetBytes(array2);
		}
		byte[] array3 = new byte[32];
		byte[] array4 = new byte[32];
		Buffer.BlockCopy(array, 0, array3, 0, 32);
		Buffer.BlockCopy(array, 32, array4, 0, 32);
		byte[] array5;
		using (Aes aes = Aes.Create())
		{
			aes.KeySize = 256;
			aes.Key = array3;
			aes.IV = array2;
			aes.Mode = CipherMode.CBC;
			aes.Padding = PaddingMode.PKCS7;
			byte[] bytes = Encoding.UTF8.GetBytes(json);
			using ICryptoTransform cryptoTransform = aes.CreateEncryptor();
			array5 = cryptoTransform.TransformFinalBlock(bytes, 0, bytes.Length);
		}
		byte[] inArray;
		using (HMACSHA256 hMACSHA = new HMACSHA256(array4))
		{
			byte[] array6 = new byte[array2.Length + array5.Length];
			Buffer.BlockCopy(array2, 0, array6, 0, array2.Length);
			Buffer.BlockCopy(array5, 0, array6, array2.Length, array5.Length);
			inArray = hMACSHA.ComputeHash(array6);
		}
		byte[] inArray2;
		using (RSA rSA = RSA.Create())
		{
			rSA.ImportParameters(new RSAParameters
			{
				Modulus = mod,
				Exponent = exp
			});
			inArray2 = rSA.Encrypt(array, RSAEncryptionPadding.OaepSHA1);
		}
		StringBuilder stringBuilder = new StringBuilder(256);
		stringBuilder.Append("{\"kid\":\"").Append(kid).Append("\",")
			.Append("\"key\":\"")
			.Append(Convert.ToBase64String(inArray2))
			.Append("\",")
			.Append("\"iv\":\"")
			.Append(Convert.ToBase64String(array2))
			.Append("\",")
			.Append("\"ct\":\"")
			.Append(Convert.ToBase64String(array5))
			.Append("\",")
			.Append("\"tag\":\"")
			.Append(Convert.ToBase64String(inArray))
			.Append("\"}");
		return stringBuilder.ToString();
	}
}
