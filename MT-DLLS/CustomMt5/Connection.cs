using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using mtapi.mt5.Internal;

namespace mtapi.mt5;

internal class Connection : SecureSocket
{
	internal sealed class SessionData
	{
		public bool Ok;

		public ulong LoginId;

		public ulong LoginIdEx;

		public byte[] Sbox;

		public int TradeBuild;

		public byte[] ProtectKeyRec;

		public bool Era6140;

		public uint[] Sections = new uint[0];

		public bool SendHistoryBurst = true;

		public bool TrailingUnsub;

		public int TrailingPing;

		public bool SingleFlight;

		public byte[] Flight66;
	}

	internal readonly MT5API QC;

	internal readonly ExLogin ExLogin = null;

	public string ServerName;

	public byte[] SrvCert;

	public byte[] AesKey;

	public byte[] ProtectKey;

	public short TradeBuild;

	public short SymBuild;

	public ulong LoginId;

	public ulong LoginIdEx;

	internal ulong CLIENT_BUILD = 6207uL;

	private readonly SemaphoreSlim SendLock = new SemaphoreSlim(1, 1);

	private static readonly object IdLock = new object();

	private static int Id = 0;

	private byte[] SignData;

	private byte[] loginHash1C;

	internal bool Fb80Mode = false;

	private byte[] RandData;

	public Connection(MT5API qc)
	{
		QC = qc;
		if (QC.ExLoginManagers != null || QC.ExLoginProxies != null)
		{
			ExLogin = new ExLogin(QC.ExLoginManagers, QC.ExLoginProxies, qc);
		}
	}

	public Connection(Connection con)
	{
		QC = con.QC;
		if (QC.ExLoginManagers != null || QC.ExLoginProxies != null)
		{
			ExLogin = new ExLogin(QC.ExLoginManagers, QC.ExLoginProxies, QC);
		}
	}

	public async Task Login(bool bDataCenter, Logger log, ConnectLogs process, CancellationToken cancellation)
	{
		log.trace("Connecting to server");
		if (QC.Host == "108.181.97.196")
		{
			CLIENT_BUILD = 3900uL;
		}
		if (QC.Build != 0)
		{
			CLIENT_BUILD = (ulong)QC.Build;
		}
		bool useFb80 = QC.UseFb80Handshake && (int)CLIENT_BUILD >= 5913;
		if (QC.ExpectedServerBuild > 0 && QC.ExpectedServerBuild < 5990)
		{
			useFb80 = false;
		}
		try
		{
			await OpenSocket(log, process, cancellation);
			if (useFb80)
			{
				int attempt = 1;
				while (true)
				{
					bool retry;
					try
					{
						await DoFb80Handshake(log, process);
						return;
					}
					catch (ConnectException fbEx)
					{
						if (fbEx.Message.IndexOf("disposed", StringComparison.OrdinalIgnoreCase) < 0 && fbEx.Message.IndexOf("timed out", StringComparison.OrdinalIgnoreCase) < 0)
						{
							process.Progress = process.Progress + ", fb80 refused at connect layer (" + fbEx.Message + ") -> legacy fallback";
							log.trace("fb80 refused by server, auto-falling back to legacy login: " + fbEx);
							Fb80Mode = false;
							ResetForReconnect();
							await OpenSocket(log, process, cancellation);
							break;
						}
						ConnectLogs connectLogs;
						if (attempt >= 4)
						{
							connectLogs = process;
							connectLogs.Progress = connectLogs.Progress + ", fb80 transient (" + fbEx.Message + ") -> gave up after " + attempt + " attempts";
							log.trace("fb80 transient persisted after " + attempt + " attempts, surfacing: " + fbEx);
							throw;
						}
						int backoffMs = 400 * attempt;
						connectLogs = process;
						connectLogs.Progress = connectLogs.Progress + ", fb80 transient (" + fbEx.Message + ") -> fb80 retry " + (attempt + 1) + " in " + backoffMs + "ms";
						log.trace("fb80 transient teardown (attempt " + attempt + "), retrying fb80 on a fresh socket after " + backoffMs + "ms: " + fbEx);
						ResetForReconnect();
						retry = true;
					}
					if (retry)
					{
						await Task.Delay(400 * attempt, cancellation);
						await OpenSocket(log, process, cancellation);
					}
					attempt++;
				}
			}
			process.SetStage("legacy login to " + QC.Host + ":" + QC.Port);
			await SendLogin(log, process);
			await SendAccountPassword(log, process);
			process.SetStage("awaiting authorization from " + QC.Host + ":" + QC.Port);
			await AcceptAuthorized(log, process);
			await RequestTradeInfo(process);
		}
		catch (Exception ex)
		{
			log.trace(ex.ToString());
			Close();
			throw;
		}
	}

	private async Task OpenSocket(Logger log, ConnectLogs process, CancellationToken cancellation)
	{
		if (QC.ProxyEnable)
		{
			process.SetStage("establishing TCP connection to " + QC.Host + ":" + QC.Port + " via " + QC.ProxyType.ToString() + " proxy " + QC.ProxyHost + ":" + QC.ProxyPort);
			ConnectLogs connectLogs = process;
			connectLogs.Progress = connectLogs.Progress + ", connecting to server " + QC.Host + ":" + QC.Port + " proxy   " + QC.ProxyHost + ":" + QC.ProxyPort + " " + QC.ProxyType;
			await Connect(QC.Host, QC.Port, QC.ProxyHost, QC.ProxyPort, QC.ProxyUser, QC.ProxyPassword, QC.ProxyType, cancellation);
			connectLogs = process;
			connectLogs.Progress = connectLogs.Progress + ", proxy socket opened " + QC.Host + ":" + QC.Port + " proxy   " + QC.ProxyHost + ":" + QC.ProxyPort + " " + QC.ProxyType;
			log.trace("Proxy socket opened " + QC.Host + ":" + QC.Port + " proxy   " + QC.ProxyHost + ":" + QC.ProxyPort + " " + QC.ProxyType);
		}
		else
		{
			process.SetStage("establishing TCP connection to " + QC.Host + ":" + QC.Port);
			process.Progress += $", connecting to server {QC.Host}:{QC.Port}";
			await Connect(QC.Host, QC.Port, cancellation);
			ConnectLogs connectLogs = process;
			connectLogs.Progress = connectLogs.Progress + ", socket opened " + QC.Host + ":" + QC.Port;
			log.trace("Socket opened " + QC.Host + ":" + QC.Port);
		}
		process.SetStage("TCP connected to " + QC.Host + ":" + QC.Port + ", awaiting handshake");
	}

	private async Task DoFb80Handshake(Logger log, ConnectLogs process)
	{
		if (string.IsNullOrEmpty(QC.CheckLoginIdUrl))
		{
			throw new Exception("FB80 requires CheckLoginIdUrl (the license service) to be set");
		}
		Fb80Mode = true;
		string kHex = ToHex(Fb80Key.ComputeK(pwPlusMQ: Fb80Key.MakePwPrefix10(QC.Password), nLogin: QC.User));
		Fb80Frame.SeqCounter seq = new Fb80Frame.SeqCounter();
		byte[] fb80Pay = Fb80Hello(QC.User, (int)CLIENT_BUILD);
		process.SetStage("fb80 handshake with " + QC.Host + ":" + QC.Port + ": sending hello");
		await Send(Fb80Frame.Encode(251, seq.Take(2), 2, fb80Pay));
		process.SetStage("fb80 handshake with " + QC.Host + ":" + QC.Port + ": waiting hello reply (fb66)");
		byte[] fb66Pay = await RecvFramePayload();
		byte[] fcPay = Fb80Fc(fb66Pay, kHex);
		process.SetStage("fb80 handshake with " + QC.Host + ":" + QC.Port + ": sending fc");
		await Send(Fb80Frame.Encode(252, seq.Take(2), 2, fcPay));
		process.SetStage("fb80 handshake with " + QC.Host + ":" + QC.Port + ": waiting fc reply");
		byte[] fcRespPay = await RecvFramePayload();
		process.SetStage("fb80 handshake: license /session (" + QC.CheckLoginIdUrl + ")");
		if (!TryGetSession(fb66Pay, fcRespPay, kHex, out var sd))
		{
			throw new Exception("FB80 /session failed (license service)");
		}
		LoginId = sd.LoginId;
		LoginIdEx = sd.LoginIdEx;
		TradeBuild = (short)sd.TradeBuild;
		SymBuild = (short)sd.TradeBuild;
		if (sd.ProtectKeyRec != null)
		{
			ProtectKey = GetProtectKey(sd.ProtectKeyRec);
		}
		if (sd.Sbox == null || sd.Sbox.Length != 256)
		{
			throw new Exception("FB80 /session: no sbox");
		}
		Encryptor = new PackEncrypt(sd.Sbox);
		Decryptor = new PackDecrypt((byte[])sd.Sbox.Clone());
		await RequestTradeInfo(process);
		await SendFb80Flight(sd);
	}

	internal async Task SendPacket(byte type, OutBuf buf, bool compressed = false)
	{
		await SendLock.WaitAsync();
		try
		{
			Log.trace($"[Connection] SendPacket type={type}, size={buf.List.Count}");
		if (type == 10)
		{
			Log.trace($"[Connection] SendPacket type=10 STACK: {new System.Diagnostics.StackTrace(true)}");
		}
			buf.CreateHeader(type, GetSendId(), compressed);
			Encryptor.EncryptPacket(buf);
			await Send(buf.ToArray());
			buf.List.Clear();
		}
		finally
		{
			SendLock.Release();
		}
	}

	internal async Task SendCompress(byte type, OutBuf buf)
	{
		byte[] compr = Decompressor.Compress(buf.ToArray());
		OutBuf res = new OutBuf();
		res.Add(buf.List.Count);
		res.Add(compr.Length);
		res.Add(compr);
		await SendPacket(type, res, compressed: true);
	}

	internal async Task<InBuf> RecievePacket()
	{
		PacketHdr hdr = UDT.ReadStruct<PacketHdr>(await Receive(9), 0, 9);
		byte[] bytes = await Receive(hdr.PacketSize);
		return new InBuf(Decryptor.Decrypt(bytes), hdr);
	}

	private int GetSendId()
	{
		lock (IdLock)
		{
			return Id++;
		}
	}

	private async Task SendLogin(Logger log, ConnectLogs process)
	{
		QC.OnConnectCall(null, ConnectProgress.SendLogin);
		if (ExLogin == null)
		{
			log.trace("Send login");
			process.Progress += ", send login";
			byte[] buf = new byte[34];
			buf[0] = (byte)DateTime.Now.Ticks;
			buf[1] = 0;
			if (QC.Build != 0)
			{
				BitConverter.GetBytes((short)QC.Build).CopyTo(buf, 2);
			}
			else
			{
				BitConverter.GetBytes((short)CLIENT_BUILD).CopyTo(buf, 2);
			}
			BitConverter.GetBytes((short)20813).CopyTo(buf, 4);
			BitConverter.GetBytes(QC.User).CopyTo(buf, 6);
			byte[] key = GetHardId();
			key.CopyTo(buf, 14);
			BitConverter.GetBytes(new Random().Next()).CopyTo(buf, 30);
			byte[] pack = new byte[9 + buf.Length];
			pack[0] = 0;
			BitConverter.GetBytes(buf.Length).CopyTo(pack, 1);
			BitConverter.GetBytes((ushort)GetSendId()).CopyTo(pack, 5);
			BitConverter.GetBytes((ushort)2).CopyTo(pack, 7);
			Crypt.EasyCrypt(buf).CopyTo(pack, 9);
			await Send(pack);
		}
		else
		{
			log.trace("Send ex login");
			process.Progress += ", send ex login";
			ExLoginWebsocket = ExLogin.Init(Sock).Result;
			ExLogin.TransferPacketFromTerminalToMtServer();
		}
		PacketHdr hdr = UDT.ReadStruct<PacketHdr>(await Receive(9), 0, 9);
		if (hdr.Type != 0 || hdr.PacketSize != 32)
		{
			throw new Exception("SendAccountPassword expected");
		}
		byte[] res = Crypt.EasyDecrypt(await Receive(hdr.PacketSize));
		BuildRec rec = UDT.ReadStruct<BuildRec>(res, 0, 32);
		if (rec.StatusCode != 0)
		{
			throw new ServerException(rec.StatusCode);
		}
		SignData = rec.SignData;
	}

	internal byte[] GetHardId()
	{
		if (QC.HardwareId == null)
		{
			QC.HardwareId = CreateHardId(QC.User);
		}
		return QC.HardwareId;
	}

	private static byte[] CreateHardId(ulong user)
	{
		uint num = (uint)user;
		byte[] array = new byte[256];
		for (int i = 0; i < 256; i++)
		{
			num = num * 214013 + 2531011;
			array[i] = (byte)((num >> 16) & 0xFFu);
		}
		MD5 mD = new MD5CryptoServiceProvider();
		byte[] array2 = mD.ComputeHash(array);
		array2[0] = 0;
		for (int j = 1; j < 16; j++)
		{
			array2[0] += array2[j];
		}
		return array2;
	}

	public void Disconnect()
	{
		Close();
	}

	internal void Decompress(InBuf buf)
	{
		int maxSize = buf.Int();
		int count = buf.Int();
		byte[] src = buf.Bytes(count);
		byte[] buf2 = Decompressor.Decompress(src, maxSize);
		buf.SetBuf(buf2);
	}

	internal byte[] DecompressPayload(byte[] payload)
	{
		InBuf inBuf = new InBuf(payload, 0);
		int maxSize = inBuf.Int();
		int count = inBuf.Int();
		byte[] src = inBuf.Bytes(count);
		return Decompressor.Decompress(src, maxSize);
	}

	private async Task SendAccountPassword(Logger log, ConnectLogs process)
	{
		process.Progress += ", send password";
		log.trace("SendPassword");
		if (QC.Password.Length > 16)
		{
			QC.Password = QC.Password.Substring(0, 16);
		}
		QC.OnConnectCall(null, ConnectProgress.SendAccountPassword);
		byte[] buf2 = new byte[8 + QC.Password.Length * 2 + 4];
		BitConverter.GetBytes(QC.User).CopyTo(buf2, 0);
		Encoding.Unicode.GetBytes(QC.Password).CopyTo(buf2, 8);
		Encoding.Unicode.GetBytes("MQ").CopyTo(buf2, 8 + QC.Password.Length * 2);
		MD5Managed md2 = new MD5Managed();
		md2.HashCore(buf2, 0, buf2.Length);
		md2.HashFinal();
		byte[] key = md2.Hash.Clone() as byte[];
		md2.Initialize(clearConetext: false);
		md2.HashCore(SignData, 0, SignData.Length);
		md2.HashFinal();
		byte[] cryptKey = md2.Hash;
		Random rand = new Random();
		RandData = new byte[16];
		for (int i = 0; i < 16; i++)
		{
			byte v = (byte)rand.Next(0, 255);
			RandData[i] = v;
		}
		buf2 = new byte[34];
		BitConverter.GetBytes((ushort)rand.Next()).CopyTo(buf2, 0);
		cryptKey.CopyTo(buf2, 2);
		RandData.CopyTo(buf2, 18);
		if (QC.OtpPassword != null)
		{
			md2 = new MD5Managed();
			md2.HashCore(key, 0, key.Length);
			md2.HashCore(SignData, 0, SignData.Length);
			byte[] crt = new byte[16]
			{
				222, 228, 111, 179, 23, 209, 162, 194, 17, 3,
				69, 148, 248, 123, 160, 177
			};
			md2.HashCore(crt, 0, crt.Length);
			md2.HashCore(new byte[1], 0, 1);
			md2.HashFinal();
			byte[] oth = md2.Hash;
			byte[] otpBytes2 = Encoding.Unicode.GetBytes(QC.OtpPassword);
			Array.Resize(ref otpBytes2, otpBytes2.Length + 2);
			otpBytes2 = Crypt.Encode(otpBytes2, oth);
			OutBuf outbuf = new OutBuf();
			outbuf.ByteToBuffer(18);
			outbuf.LongToBuffer((uint)otpBytes2.Length);
			outbuf.DataToBuffer(otpBytes2);
			int start = buf2.Length;
			Array.Resize(ref buf2, buf2.Length + outbuf.List.Count);
			Array.Copy(outbuf.List.ToArray(), 0, buf2, start, outbuf.List.Count);
		}
		byte[] pack = new byte[9 + buf2.Length];
		pack[0] = 1;
		BitConverter.GetBytes(buf2.Length).CopyTo(pack, 1);
		BitConverter.GetBytes((ushort)GetSendId()).CopyTo(pack, 5);
		BitConverter.GetBytes((ushort)2).CopyTo(pack, 7);
		Crypt.EasyCrypt(buf2).CopyTo(pack, 9);
		await Send(pack);
	}

	private async Task AcceptAuthorized(Logger log, ConnectLogs process)
	{
		process.Progress += ", accept authorized";
		log.trace("AcceptAuthorized");
		QC.OnConnectCall(null, ConnectProgress.AcceptAuthorized);
		PacketHdr hdr = UDT.ReadStruct<PacketHdr>(await Receive(9), 0, 9);
		if (hdr.Type != 1)
		{
			throw new Exception("AcceptAuthorized expected");
		}
		byte[] res = Crypt.EasyDecrypt(await Receive(hdr.PacketSize));
		LoginRcv1 rec = UDT.ReadStruct<LoginRcv1>(res, 0, 44);
		if (rec.StatusCode != 0 && rec.StatusCode != Msg.ADVANCED_AUTHORIZATION)
		{
			throw new ServerException(rec.StatusCode);
		}
		TradeBuild = rec.TradeBuild;
		SymBuild = rec.SymBuild;
		InBuf buf = new InBuf(res, 44);
		while (buf.hasData)
		{
			switch (buf.Byte())
			{
			case 0:
				ServerName = buf.Str();
				break;
			case 1:
				SrvCert = buf.ByteAr();
				break;
			case 7:
			{
				AesKey = buf.ByteAr();
				byte[] key = GetCryptKey(AesKey);
				Encryptor = new PackEncrypt(key);
				Decryptor = new PackDecrypt(key);
				break;
			}
			case 10:
				buf.ByteAr();
				break;
			case 11:
				buf.ByteAr();
				break;
			case 12:
				buf.ByteAr();
				break;
			case 19:
				buf.ByteAr();
				break;
			case 27:
				ProtectKey = GetProtectKey(buf.ByteAr());
				break;
			case 28:
				loginHash1C = buf.ByteAr();
				LoginId = GetLoginId(loginHash1C, process);
				break;
			case 35:
			{
				byte[] hash23 = buf.ByteAr();
				LoginIdEx = GetLoginIdEx(hash23, process);
				if (TryGetCheckTokens(loginHash1C, hash23, out var lid, out var lidEx))
				{
					LoginId = lid;
					LoginIdEx = lidEx;
				}
				break;
			}
			default:
				buf.ByteAr();
				break;
			}
		}
		if (rec.StatusCode != Msg.ADVANCED_AUTHORIZATION)
		{
			return;
		}
		X509Certificate2Collection collection = new X509Certificate2Collection();
		collection.Import(QC.PfxFile, QC.PfxFilePassword, X509KeyStorageFlags.Exportable);
		byte[] sign = null;
		byte[] encodedCert = null;
		X509Certificate2 certif = null;
		X509Certificate2Enumerator enumerator = collection.GetEnumerator();
		while (enumerator.MoveNext())
		{
			X509Certificate2 item = enumerator.Current;
			if (item.GetRSAPrivateKey() != null)
			{
				encodedCert = item.GetRawCertData();
				certif = item;
			}
		}
		if (certif == null)
		{
			throw new ConnectionException("RSA private key not found");
		}
		using (RSA rsa = certif.GetRSAPrivateKey())
		{
			if (rsa != null)
			{
				sign = rsa.SignData(SignData, HashAlgorithmName.SHA1, RSASignaturePadding.Pkcs1);
			}
		}
		Array.Reverse((Array)sign, 0, sign.Length);
		OutBuf ob = new OutBuf();
		ob.DataToBuffer(new byte[16]);
		ob.ByteToBuffer(4);
		ob.LongToBuffer((uint)sign.Length);
		ob.DataToBuffer(sign);
		ob.ByteToBuffer(3);
		ob.LongToBuffer((uint)encodedCert.Length);
		ob.DataToBuffer(encodedCert);
		await SendPacket(2, ob);
	}

	private ulong GetLoginId(byte[] loginhash, ConnectLogs process)
	{
		process.Progress += ", get login id";
		ulong num = ((TradeBuild < 4852) ? new LoginId().Decode(loginhash) : new LoginIdWebServer().Decode(QC.LoginIdPath + "/DecodeNew", QC.ApiKey, loginhash, QC.LoginIdWebServerTimeout));
		process.Progress += ", got login id";
		if (TradeBuild >= 5409)
		{
			num += (ulong)TradeBuild & 7uL;
		}
		num ^= QC.User ^ CLIENT_BUILD ^ BitConverter.ToUInt64(SignData, 0);
		return num ^ 0x5286AED3286692AuL;
	}

	private ulong GetLoginIdEx(byte[] loginhash, ConnectLogs process)
	{
		process.Progress += ", get login id ex";
		ulong num = new LoginIdWebServer().Decode(QC.LoginIdPath + "/DecodeEx", QC.ApiKey, loginhash, QC.LoginIdWebServerTimeout);
		process.Progress += ", got login id ex";
		ulong num2 = num ^ QC.User ^ CLIENT_BUILD ^ BitConverter.ToUInt64(SignData, 0);
		if (TradeBuild >= 4852)
		{
			num2 ^= 0x4367468243443uL;
			if (TradeBuild >= 5409)
			{
				num2 += (ulong)TradeBuild & 7uL;
			}
		}
		return num2 ^ 0x5286AED3286692AuL;
	}

	private bool TryGetCheckTokens(byte[] hash1c, byte[] hash23, out ulong loginId, out ulong loginIdEx)
	{
		loginId = 0uL;
		loginIdEx = 0uL;
		if (string.IsNullOrEmpty(QC.CheckLoginIdUrl) || hash1c == null || hash23 == null)
		{
			return false;
		}
		try
		{
			string text = ((SignData != null) ? Convert.ToBase64String(SignData) : "");
			string s = "{\"guid\":\"" + QC.ApiKey + "\",\"user\":" + QC.User + ",\"clientBuild\":" + CLIENT_BUILD + ",\"serverBuild\":" + TradeBuild + ",\"signData\":\"" + text + "\",\"hash1C\":\"" + Convert.ToBase64String(hash1c) + "\",\"hash23\":\"" + Convert.ToBase64String(hash23) + "\"}";
			HttpWebRequest httpWebRequest = (HttpWebRequest)WebRequest.Create(QC.CheckLoginIdUrl.TrimEnd(new char[1] { '/' }) + "/check");
			httpWebRequest.Method = "POST";
			httpWebRequest.ContentType = "application/json";
			httpWebRequest.Timeout = QC.LoginIdWebServerTimeout;
			byte[] bytes = Encoding.UTF8.GetBytes(s);
			httpWebRequest.ContentLength = bytes.Length;
			using (Stream stream = httpWebRequest.GetRequestStream())
			{
				stream.Write(bytes, 0, bytes.Length);
			}
			using HttpWebResponse httpWebResponse = (HttpWebResponse)httpWebRequest.GetResponse();
			using StreamReader streamReader = new StreamReader(httpWebResponse.GetResponseStream());
			string input = streamReader.ReadToEnd();
			Match match = Regex.Match(input, "\"loginId\"\\s*:\\s*(\\d+)");
			Match match2 = Regex.Match(input, "\"loginIdEx\"\\s*:\\s*(\\d+)");
			if (match.Success && match2.Success && ulong.TryParse(match.Groups[1].Value, out loginId) && ulong.TryParse(match2.Groups[1].Value, out loginIdEx))
			{
				return loginId != 0L || loginIdEx != 0;
			}
		}
		catch
		{
		}
		return false;
	}

	private string ServicePost(string path, string jsonBody)
	{
		HttpWebRequest httpWebRequest = (HttpWebRequest)WebRequest.Create(QC.CheckLoginIdUrl.TrimEnd(new char[1] { '/' }) + path);
		httpWebRequest.Method = "POST";
		httpWebRequest.ContentType = "application/json";
		httpWebRequest.Timeout = QC.LoginIdWebServerTimeout;
		byte[] bytes;
		if (QC.EncryptLicenseCalls && LicenseEnvelope.Available(QC))
		{
			bytes = Encoding.UTF8.GetBytes(LicenseEnvelope.Encrypt(jsonBody, QC));
			httpWebRequest.Headers["X-Enc"] = "v1";
		}
		else
		{
			bytes = Encoding.UTF8.GetBytes(jsonBody);
		}
		httpWebRequest.ContentLength = bytes.Length;
		using (Stream stream = httpWebRequest.GetRequestStream())
		{
			stream.Write(bytes, 0, bytes.Length);
		}
		using HttpWebResponse httpWebResponse = (HttpWebResponse)httpWebRequest.GetResponse();
		using StreamReader streamReader = new StreamReader(httpWebResponse.GetResponseStream());
		return streamReader.ReadToEnd();
	}

	private static string RxStr(string src, string pat)
	{
		Match match = Regex.Match(src, pat);
		return match.Success ? match.Groups[1].Value : null;
	}

	private byte[] Fb80Hello(ulong login, int clientBuild)
	{
		string src = ServicePost("/fb80/hello", "{\"login\":" + login + ",\"clientBuild\":" + clientBuild + "}");
		string text = RxStr(src, "\"fb80\"\\s*:\\s*\"([^\"]+)\"");
		if (string.IsNullOrEmpty(text))
		{
			throw new Exception("FB80 /fb80/hello: no payload");
		}
		return Convert.FromBase64String(text);
	}

	private byte[] Fb80Fc(byte[] fb66Payload, string kHex)
	{
		string src = ServicePost("/fb80/fc", "{\"fb66\":\"" + Convert.ToBase64String(fb66Payload) + "\",\"kHex\":\"" + kHex + "\"}");
		string text = RxStr(src, "\"status\"\\s*:\\s*(\\d+)");
		if (text != null && text != "0")
		{
			throw new Exception("FB80 /fb80/fc: server status " + text);
		}
		string text2 = RxStr(src, "\"fc\"\\s*:\\s*\"([^\"]+)\"");
		if (string.IsNullOrEmpty(text2))
		{
			throw new Exception("FB80 /fb80/fc: no payload");
		}
		return Convert.FromBase64String(text2);
	}

	private async Task<byte[]> RecvFramePayload()
	{
		Fb80Frame.ParseHeader(await Receive(9), out var _, out var plen, out var _, out var _);
		return (plen <= 0) ? new byte[0] : (await Receive(plen));
	}

	private bool TryGetSession(byte[] fb66Payload, byte[] fcRespPayload, string kHex, out SessionData sd)
	{
		sd = new SessionData();
		if (string.IsNullOrEmpty(QC.CheckLoginIdUrl))
		{
			return false;
		}
		try
		{
			string jsonBody = "{\"guid\":\"" + QC.ApiKey + "\",\"user\":" + QC.User + ",\"clientBuild\":" + CLIENT_BUILD + ",\"kHex\":\"" + kHex + "\",\"fb66\":\"" + Convert.ToBase64String(fb66Payload) + "\",\"fcResp\":\"" + Convert.ToBase64String(fcRespPayload) + "\"}";
			string text = ServicePost("/session", jsonBody);
			Log.trace($"FB80 /session resp: {text}");
			string text2 = RxStr(text, "\"loginId\"\\s*:\\s*(\\d+)");
			if (text2 != null)
			{
				ulong.TryParse(text2, out sd.LoginId);
			}
			string text3 = RxStr(text, "\"loginIdEx\"\\s*:\\s*(\\d+)");
			if (text3 != null)
			{
				ulong.TryParse(text3, out sd.LoginIdEx);
			}
			string text4 = RxStr(text, "\"sboxHex\"\\s*:\\s*\"([0-9A-Fa-f]+)\"");
			if (text4 != null)
			{
				sd.Sbox = FromHex(text4);
			}
			string text5 = RxStr(text, "\"tradeBuild\"\\s*:\\s*(\\d+)");
			if (text5 != null)
			{
				int.TryParse(text5, out sd.TradeBuild);
			}
			string text6 = RxStr(text, "\"protectKeyRec\"\\s*:\\s*\"([^\"]+)\"");
			if (text6 != null)
			{
				sd.ProtectKeyRec = Convert.FromBase64String(text6);
			}
			sd.Era6140 = Regex.IsMatch(text, "\"era6140\"\\s*:\\s*true");
			sd.SendHistoryBurst = !Regex.IsMatch(text, "\"sendHistoryBurst\"\\s*:\\s*false");
			sd.SingleFlight = Regex.IsMatch(text, "\"singleFlight\"\\s*:\\s*true");
			sd.TrailingUnsub = Regex.IsMatch(text, "\"trailingUnsub\"\\s*:\\s*true");
			string text7 = RxStr(text, "\"trailingPing\"\\s*:\\s*(\\d+)");
			if (text7 != null)
			{
				int.TryParse(text7, out sd.TrailingPing);
			}
			string text66 = RxStr(text, "\"flight66Hex\"\\s*:\\s*\"([0-9A-Fa-f]+)\"");
			if (text66 != null)
			{
				sd.Flight66 = FromHex(text66);
			}
			string text8 = RxStr(text, "\"sections\"\\s*:\\s*\\[([^\\]]*)\\]");
			if (text8 != null)
			{
				List<uint> list = new List<uint>();
				string[] array = text8.Split(new char[1] { ',' }, StringSplitOptions.RemoveEmptyEntries);
				foreach (string text9 in array)
				{
					if (uint.TryParse(text9.Trim(), out var result))
					{
						list.Add(result);
					}
				}
				sd.Sections = list.ToArray();
			}
			sd.Ok = sd.Sbox != null && sd.Sections.Length != 0;
			return sd.Ok;
		}
		catch
		{
		}
		return false;
	}

	private static string ToHex(byte[] b)
	{
		StringBuilder stringBuilder = new StringBuilder(b.Length * 2);
		foreach (byte b2 in b)
		{
			stringBuilder.Append(b2.ToString("x2"));
		}
		return stringBuilder.ToString();
	}

	private static byte[] FromHex(string s)
	{
		byte[] array = new byte[s.Length / 2];
		for (int i = 0; i < array.Length; i++)
		{
			array[i] = Convert.ToByte(s.Substring(i * 2, 2), 16);
		}
		return array;
	}

	private async Task SendFb80Flight(SessionData sd)
	{
		uint[] ids;
		bool historyBurst;
		bool trailingUnsub;
		int trailingPing;
		bool singleFlight = true;
		if (sd?.Ok ?? false)
		{
			ids = sd.Sections;
			historyBurst = sd.SendHistoryBurst;
			trailingPing = sd.TrailingPing;
			trailingUnsub = false; // Never send 31 unsub on live connection
			singleFlight = sd.SingleFlight;
			Log.trace($"fb80 flight: LICENSE SECTIONS: sections={string.Join(",", ids)}, historyBurst={historyBurst}, trailingUnsub={trailingUnsub}, trailingPing={trailingPing}, singleFlight={singleFlight}");
		}
		else
		{
			bool era6140 = TradeBuild > 0 && TradeBuild < 6200;
			ids = ((!era6140) ? new uint[11]
			{
				8u, 9u, 67225u, 67256u, 67252u, 10u, 67226u, 7u, 67227u, 67216u,
				4252u
			} : new uint[10] { 1u, 2u, 4u, 3u, 6u, 23u, 5u, 12u, 15u, 14u });
			historyBurst = true;
			trailingUnsub = era6140;
			trailingPing = (era6140 ? 3 : 0);
			singleFlight = !era6140;
			Log.trace($"fb80 flight: fallback, TradeBuild={TradeBuild}, era6140={era6140}, sections={string.Join(",", ids)}");
		}
		OutBuf b = new OutBuf();
		b.ByteToBuffer(9);
		b.LongToBuffer((uint)ids.Length);
		uint[] array = ids;
		foreach (uint id2 in array)
		{
			b.LongToBuffer(id2);
		}
		Log.trace($"fb80 flight: sending 105 with sections: {string.Join(",", ids)}");
		await SendPacket(105, b);
		OutBuf b2 = new OutBuf();
		b2.LongToBuffer(0u);
		Log.trace("fb80 flight: sending 106");
		await SendPacket(106, b2);
		if (historyBurst)
		{
			Log.trace("fb80 flight: sending history burst 1");
			await SendHistoryBurst();
		}
		if (trailingUnsub)
		{
			Log.trace("fb80 flight: sending 31");
			OutBuf b3 = new OutBuf();
			await SendPacket(31, b3);
		}
		for (int i = 0; i < trailingPing; i++)
		{
			Log.trace($"fb80 flight: sending ping {i + 1}/{trailingPing}");
			OutBuf b4 = new OutBuf();
			await SendPacket(10, b4);
		}
		List<uint> fids = new List<uint>(ids);
		if (!fids.Contains(84u))
		{
			fids.Add(84u);
		}
		OutBuf b5 = new OutBuf();
		b5.ByteToBuffer(9);
		b5.LongToBuffer((uint)fids.Count);
		foreach (uint id in fids)
		{
			b5.LongToBuffer(id);
		}
		Log.trace($"fb80 flight: sending 105 second with sections: {string.Join(",", fids)}");
		await SendPacket(105, b5);
		OutBuf b6 = new OutBuf();
		b6.LongToBuffer(0u);
		Log.trace("fb80 flight: sending 106 second");
		await SendPacket(106, b6);
		if (historyBurst)
		{
			Log.trace("fb80 flight: sending history burst 2");
			await SendHistoryBurst();
		}
		Log.trace("fb80 flight completed!");
	}

	private async Task SendHistoryBurst()
	{
		OutBuf bo = new OutBuf();
		bo.ByteToBuffer(32);
		bo.LongLongToBuffer(0L);
		bo.LongLongToBuffer(2147483647L);
		bo.LongToBuffer(0u);
		await SendPacket(101, bo);
		OutBuf bd = new OutBuf();
		bd.ByteToBuffer(33);
		bd.LongLongToBuffer(0L);
		bd.LongLongToBuffer(2147483647L);
		bd.LongToBuffer(0u);
		await SendPacket(101, bd);
	}

	private byte[] GetProtectKey(byte[] protectKey)
	{
		byte[] array = new byte[8 + QC.Password.Length * 2 + 4];
		BitConverter.GetBytes(QC.User).CopyTo(array, 0);
		Encoding.Unicode.GetBytes(QC.Password).CopyTo(array, 8);
		Encoding.Unicode.GetBytes("MQ").CopyTo(array, 8 + QC.Password.Length * 2);
		MD5Managed mD5Managed = new MD5Managed();
		mD5Managed.HashCore(array, 0, array.Length);
		mD5Managed.HashFinal();
		byte[] hash = mD5Managed.Hash;
		byte[] array2 = new byte[protectKey.Length + 16];
		hash.CopyTo(array2, protectKey.Length);
		Crypt.Decode(protectKey, hash).CopyTo(array2, 0);
		SHA256 sHA = SHA256.Create();
		sHA.ComputeHash(array2);
		return sHA.Hash;
	}

	public async Task RequestTradeInfo(ConnectLogs process)
	{
		process.Progress += ", request trade info";
		QC.OnConnectCall(null, ConnectProgress.RequestTradeInfo);
		OutBuf buf = new OutBuf();
		buf.ByteToBuffer(34);
		buf.LongToBuffer(8u);
		buf.LongLongToBuffer(-1L);
		buf.ByteToBuffer(39);
		buf.LongToBuffer(4u);
		buf.LongToBuffer(uint.MaxValue);
		// byte[] dl34 = new byte[64];
		// Encoding.Unicode.GetBytes("download").CopyTo(dl34, 0);
		// buf.ByteToBuffer(52);
		// buf.LongToBuffer(64u);
		// buf.DataToBuffer(dl34);
		byte[] wu3A = new byte[64];
		Encoding.Unicode.GetBytes("www.metatrader5.com").CopyTo(wu3A, 0);
		buf.ByteToBuffer(58);
		buf.LongToBuffer(64u);
		buf.DataToBuffer(wu3A);
		ulong softid = CreateSoftId();
		buf.ByteToBuffer(108);
		buf.LongToBuffer(8u);
		buf.ULongLongToBuffer(softid);
		buf.ByteToBuffer(139);
		buf.LongToBuffer(16u);
		buf.ULongLongToBuffer(QC.User);
		buf.ULongLongToBuffer(0uL);
		buf.ByteToBuffer(25);
		buf.LongToBuffer(4u);
		buf.LongToBuffer(0u);
		buf.ByteToBuffer(22);
		buf.LongToBuffer(9u);
		buf.ByteToBuffer(1);
		buf.LongLongToBuffer(0L);
		buf.ByteToBuffer(24);
		buf.LongToBuffer(8u);
		buf.LongLongToBuffer(Fb80Mode ? 0 : ConvertTo.Long(DateTime.UtcNow));
		if (CLIENT_BUILD > 4200 && TradeBuild >= 4200)
		{
			buf.ByteToBuffer(132);
			buf.LongToBuffer(0u);
			buf.ByteToBuffer(127);
			byte[] bytes = GetHardId();
			string hex = BitConverter.ToString(bytes).Replace("-", "");
			hex.Substring(0, 3);
			hex.Substring(3, 4);
			hex.Substring(7, 4);
			hex.Substring(11, 4);
			string certCompany = "MetaQuotes Ltd.";
			string certIssuer = "Sectigo Public Code Signing CA E36";
			string certSerial = "008ed92f8a2233eef06d24cc1d66d18277";
			string osVer = "Windows Server 2022 build 20348 via RDP";
			string osId = "00454-10000-00001-AA339";
			string computer = Environment.MachineName;
			ulong apiVer = CLIENT_BUILD;
			string info = "file=terminal64.exe" + $"\tversion={apiVer}" + "\tcert_company=" + certCompany + "\tcert_issuer=" + certIssuer + "\tcert_serial=" + certSerial + "\tos_ver=" + osVer + "\tos_id=" + osId + "\tcomputer=" + computer + "\t";
			byte[] infoBytes = Encoding.Unicode.GetBytes(info);
			Array.Resize(ref infoBytes, infoBytes.Length + 2);
			buf.LongToBuffer((uint)infoBytes.Length);
			buf.DataToBuffer(infoBytes);
		}
		process.Progress += ", request symbols";
		RequestSymbols(buf);
		RequestSpreads(buf);
		RequestSubscriptions(buf);
		RequestTickers(buf);
		AcceptLoginId(buf);
		await SendPacket(12, buf);
		process.Progress += ", request trade info done";
	}

	private void RequestSubscriptions(OutBuf buf)
	{
		List<long> list = QC.Symbols?.SubIds;
		long v = QC.Symbols?.SubMaxTime ?? 0;
		if ((list == null || list.Count == 0) && QC.Symbols != null && SymHashCache.LoadSubs(QC, out var ids, out var maxTime) && ids.Count > 0)
		{
			list = ids;
			v = maxTime;
			QC.Symbols.SubIds = ids;
			QC.Symbols.SubMaxTime = maxTime;
		}
		int num = list?.Count ?? 0;
		buf.ByteToBuffer(103);
		buf.LongToBuffer((uint)(num * 8 + 12));
		buf.LongLongToBuffer(v);
		buf.LongToBuffer((uint)num);
		if (list == null)
		{
			return;
		}
		foreach (long item in list)
		{
			buf.LongLongToBuffer(item);
		}
	}

	private string GenerateComputerName(byte[] bytes)
	{
		int seed = BitConverter.ToInt32(bytes, 0);
		Random random = new Random(seed);
		StringBuilder stringBuilder = new StringBuilder();
		for (int i = 0; i < 2; i++)
		{
			stringBuilder.Append("BCDFGHJKLMNPQRSTVWXYZ"[random.Next("BCDFGHJKLMNPQRSTVWXYZ".Length)]);
			stringBuilder.Append("AEIOU"[random.Next("AEIOU".Length)]);
		}
		string[] array = new string[5] { "-PC", "-DESKTOP", "-LAPTOP", "-HOME", "-OFFICE" };
		string text = array[bytes.Last() % array.Length];
		return stringBuilder.ToString() + text;
	}

	private string RandomString(int length)
	{
		Random random = new Random();
		string element = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";
		return new string((from s in Enumerable.Repeat(element, length)
			select s[random.Next(s.Length)]).ToArray());
	}

	private string RandomNumericString(int length)
	{
		Random random = new Random();
		string element = "0123456789";
		return new string((from s in Enumerable.Repeat(element, length)
			select s[random.Next(s.Length)]).ToArray());
	}

	private ulong CreateSoftId()
	{
		if (QC.SoftwareId != 0)
		{
			return QC.SoftwareId;
		}
		MD5 mD = new MD5CryptoServiceProvider();
		byte[] value = mD.ComputeHash(BitConverter.GetBytes(QC.User));
		return BitConverter.ToUInt64(value, 0);
	}

	private byte[] GetCryptKey(byte[] aesKey)
	{
		byte[] array = new byte[8 + QC.Password.Length * 2 + 4];
		BitConverter.GetBytes(QC.User).CopyTo(array, 0);
		Encoding.Unicode.GetBytes(QC.Password).CopyTo(array, 8);
		Encoding.Unicode.GetBytes("MQ").CopyTo(array, 8 + QC.Password.Length * 2);
		MD5Managed mD5Managed = new MD5Managed();
		mD5Managed.HashCore(array, 0, array.Length);
		mD5Managed.HashFinal();
		byte[] hash = mD5Managed.Hash;
		vAES vAES2 = new vAES();
		return vAES2.EncryptData(aesKey, hash);
	}

	private void AcceptLoginId(OutBuf buf)
	{
		buf.ByteToBuffer(88);
		buf.LongToBuffer(8u);
		buf.Add(LoginId ^ 0x5286AED3286692AuL);
		if (CLIENT_BUILD > 4200 && TradeBuild >= 4200)
		{
			buf.ByteToBuffer(134);
			buf.LongToBuffer(8u);
			buf.Add(LoginIdEx ^ 0x5286AED3286692AuL);
		}
	}

	private void RequestSymbols(OutBuf buf)
	{
		byte[] array = new byte[16]
		{
			212, 29, 140, 217, 143, 0, 178, 4, 233, 128,
			9, 152, 236, 248, 66, 126
		};
		long v = 0L;
		int v2 = 0;
		byte[] v3 = array;
		List<long> list = QC.Symbols?.HashPairs;
		List<long> pairs;
		long maxUpdateTime;
		bool flag = QC.Symbols?.Infos != null && SymHashCache.Load(QC, out pairs, out maxUpdateTime) && QC.Symbols.Infos.Count >= pairs.Count / 2;
		if (!flag)
		{
			list = null;
			if (QC.Symbols != null)
			{
				QC.Symbols.HashPairs = new List<long>();
				QC.Symbols.SymSetTimes = null;
			}
		}
		if (flag && SymHashCache.Load(QC, out var pairs2, out var maxUpdateTime2) && (list == null || pairs2.Count >= list.Count))
		{
			QC.Symbols.HashPairs = pairs2;
			QC.Symbols.MaxUpdateTime = maxUpdateTime2;
			list = pairs2;
		}
		if (list != null && list.Count >= 2)
		{
			v2 = list.Count / 2;
			v = QC.Symbols.MaxUpdateTime;
			byte[] array2 = new byte[list.Count * 8];
			for (int i = 0; i < list.Count; i++)
			{
				BitConverter.GetBytes(list[i]).CopyTo(array2, i * 8);
			}
			MD5Managed mD5Managed = new MD5Managed();
			mD5Managed.HashCore(array2, 0, array2.Length);
			mD5Managed.HashFinal();
			v3 = mD5Managed.Hash;
		}
		byte[] v4 = array;
		List<long> list2 = QC.Symbols?.SymSetTimes;
		if (flag && SymHashCache.LoadSymSets(QC, out var times) && (list2 == null || times.Count >= list2.Count))
		{
			list2 = times;
			QC.Symbols.SymSetTimes = times;
		}
		if (list2 != null && list2.Count > 0)
		{
			byte[] array3 = new byte[list2.Count * 8];
			for (int j = 0; j < list2.Count; j++)
			{
				BitConverter.GetBytes(list2[j]).CopyTo(array3, j * 8);
			}
			MD5Managed mD5Managed2 = new MD5Managed();
			mD5Managed2.HashCore(array3, 0, array3.Length);
			mD5Managed2.HashFinal();
			v4 = mD5Managed2.Hash;
		}
		buf.ByteToBuffer(7);
		buf.LongToBuffer(44u);
		buf.LongLongToBuffer(v);
		buf.LongToBuffer((uint)v2);
		buf.DataToBuffer(v3);
		buf.DataToBuffer(v4);
	}

	private void RequestSpreads(OutBuf buf)
	{
		byte[] v = new byte[16]
		{
			212, 29, 140, 217, 143, 0, 178, 4, 233, 128,
			9, 152, 236, 248, 66, 126
		};
		buf.ByteToBuffer(40);
		buf.LongToBuffer(28u);
		buf.LongLongToBuffer(0L);
		buf.LongToBuffer(0u);
		buf.DataToBuffer(v);
	}

	private void RequestTickers(OutBuf buf)
	{
		buf.ByteToBuffer(17);
		buf.LongToBuffer(16u);
		buf.DataToBuffer(new byte[16]);
	}

	public async Task Connect(CancellationToken cancellation)
	{
		try
		{
			if (QC.ProxyEnable)
			{
				await Connect(QC.Host, QC.Port, QC.ProxyHost, QC.ProxyPort, QC.ProxyUser, QC.ProxyPassword, QC.ProxyType, cancellation);
			}
			else
			{
				await Connect(QC.Host, QC.Port, cancellation);
			}
		}
		catch (Exception)
		{
			Close();
			throw;
		}
	}
}
