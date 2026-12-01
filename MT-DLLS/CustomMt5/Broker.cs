using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace mtapi.mt5;

public class Broker
{
	public class Result
	{
		public string name { get; set; }

		public string logo_url { get; set; }

		public string site { get; set; }

		public IList<string> access { get; set; }
	}

	public class Company
	{
		public string company { get; set; }

		public IList<Result> results { get; set; }
	}

	public class Companies
	{
		public IList<Company> result { get; set; }
	}

	internal static ConcurrentDictionary<string, KeyValuePair<IList<Company>, DateTime>> SearchHistory = new ConcurrentDictionary<string, KeyValuePair<IList<Company>, DateTime>>(StringComparer.OrdinalIgnoreCase);

	internal static ConcurrentDictionary<string, DateTime> NotFoundHistory = new ConcurrentDictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);

	public static int NotFoundCacheMinutes = 10;

	public static int SearchTimeoutMs = 10000;

	internal static bool IsRecentlyNotFound(string name)
	{
		if (!NotFoundHistory.TryGetValue(name, out var value))
		{
			return false;
		}
		DateTime value2 = DateTime.Now;
		if (value2.Subtract(value).TotalMinutes < (double)NotFoundCacheMinutes)
		{
			return true;
		}
		NotFoundHistory.TryRemove(name, out value2);
		return false;
	}

	internal static void MarkNotFound(string name)
	{
		NotFoundHistory[name] = DateTime.Now;
	}

	private static bool TryGetFresh(string company, out IList<Company> result)
	{
		result = null;
		if (!SearchHistory.TryGetValue(company, out var value))
		{
			return false;
		}
		if (DateTime.Now.Subtract(value.Value).TotalHours >= 4.0)
		{
			return false;
		}
		result = value.Key;
		return true;
	}

	private static async Task<T> WithDeadline<T>(Task<T> op, HttpWebRequest request, DateTime deadlineUtc, string what)
	{
		int remaining = (int)(deadlineUtc - DateTime.UtcNow).TotalMilliseconds;
		if (remaining > 0)
		{
			using CancellationTokenSource cts = new CancellationTokenSource();
			if (await Task.WhenAny(new Task[2]
			{
				op,
				Task.Delay(remaining, cts.Token)
			}).ConfigureAwait(continueOnCapturedContext: false) == op)
			{
				cts.Cancel();
				return await op.ConfigureAwait(continueOnCapturedContext: false);
			}
		}
		request.Abort();
		throw new TimeoutException($"Broker directory {what} timed out after {SearchTimeoutMs} ms");
	}

	public static IList<Company> Search(string company)
	{
		return SearchAsync(company).GetAwaiter().GetResult();
	}

	public static async Task<IList<Company>> SearchAsync(string company)
	{
		if (company == null)
		{
			throw new ArgumentNullException("company patameter is null");
		}
		if (company.Length < 2)
		{
			throw new Exception("Specify at least 2 symbols");
		}
		if (TryGetFresh(company, out var fresh))
		{
			return fresh;
		}
		try
		{
			DateTime deadline = DateTime.UtcNow.AddMilliseconds(SearchTimeoutMs);
			HttpWebRequest request = (HttpWebRequest)WebRequest.Create("http://search.mtapi.io/Search?company=" + Uri.EscapeDataString(company) + "&mt5=true");
			request.Method = "GET";
			string response2;
			using (HttpWebResponse resp = (HttpWebResponse)(await WithDeadline(request.GetResponseAsync(), request, deadline, "/Search response").ConfigureAwait(continueOnCapturedContext: false)))
			{
				using Stream stream = resp.GetResponseStream();
				using StreamReader reader = new StreamReader(stream);
				response2 = await WithDeadline(reader.ReadToEndAsync(), request, deadline, "/Search body").ConfigureAwait(continueOnCapturedContext: false);
			}
			response2 = response2.Substring(response2.IndexOf("{"));
			IList<Company> result = ReadToObject(response2).result;
			if (result != null)
			{
				SearchHistory[company] = new KeyValuePair<IList<Company>, DateTime>(result, DateTime.Now);
			}
			return result;
		}
		catch (Exception)
		{
			if (SearchHistory.TryGetValue(company, out var cached))
			{
				return cached.Key;
			}
			throw;
		}
	}

	public static IList<Company> SearchMQ(string company)
	{
		return SearchMQAsync(company).GetAwaiter().GetResult();
	}

	public static async Task<IList<Company>> SearchMQAsync(string company)
	{
		if (company == null)
		{
			throw new ArgumentNullException("company patameter is null");
		}
		if (company.Length < 4)
		{
			throw new Exception("Specify at least 4 symbols");
		}
		if (TryGetFresh(company, out var fresh))
		{
			return fresh;
		}
		try
		{
			string req = "company=" + company + "&code=mt5";
			byte[] sign = GetSignature(Encoding.Default.GetBytes(req));
			req += "&signature=";
			byte[] array = sign;
			foreach (byte item in array)
			{
				string b = item.ToString("X").ToLower();
				if (b.Length == 1)
				{
					b = "0" + b;
				}
				req += b;
			}
			req += "&ver=2";
			DateTime deadline = DateTime.UtcNow.AddMilliseconds(SearchTimeoutMs);
			HttpWebRequest request = (HttpWebRequest)WebRequest.Create("https://updates.metaquotes.net/public/mt5/network");
			byte[] data = Encoding.UTF8.GetBytes(req);
			request.Method = "POST";
			request.Accept = "*/*";
			request.Headers.Add("Accept-Encoding", "gzip, deflate");
			request.Headers.Add("Accept-Language", "en");
			request.UserAgent = $"MetaTrader 5 Terminal/5.{new Connection(new MT5API()).CLIENT_BUILD} (Windows NT 10.0.22621; x64)";
			request.Headers.Add("Cookie", GetCookies());
			request.ContentType = "application/x-www-form-urlencoded";
			request.ContentLength = data.Length;
			using (Stream stream = await WithDeadline(request.GetRequestStreamAsync(), request, deadline, "/SearchMQ request").ConfigureAwait(continueOnCapturedContext: false))
			{
				await stream.WriteAsync(data, 0, data.Length).ConfigureAwait(continueOnCapturedContext: false);
			}
			string responseText2;
			using (HttpWebResponse response = (HttpWebResponse)(await WithDeadline(request.GetResponseAsync(), request, deadline, "/SearchMQ response").ConfigureAwait(continueOnCapturedContext: false)))
			{
				using Stream responseStream = response.GetResponseStream();
				Stream decompressedStream = responseStream;
				if (response.ContentEncoding.ToLower().Contains("gzip"))
				{
					decompressedStream = new GZipStream(responseStream, CompressionMode.Decompress);
				}
				using StreamReader reader = new StreamReader(decompressedStream, Encoding.UTF8);
				responseText2 = await WithDeadline(reader.ReadToEndAsync(), request, deadline, "/SearchMQ body").ConfigureAwait(continueOnCapturedContext: false);
			}
			responseText2 = responseText2.Substring(responseText2.IndexOf("{"));
			IList<Company> result = ReadToObject(responseText2).result;
			if (result != null)
			{
				SearchHistory[company] = new KeyValuePair<IList<Company>, DateTime>(result, DateTime.Now);
			}
			return result;
		}
		catch (Exception)
		{
			if (SearchHistory.TryGetValue(company, out var cached))
			{
				return cached.Key;
			}
			throw;
		}
	}

	private static string GetCookies()
	{
		long timestamp = Stopwatch.GetTimestamp();
		double value = (double)timestamp / (double)Stopwatch.Frequency;
		ulong num = (ulong)TimeSpan.FromSeconds(value).TotalMilliseconds;
		ulong num2 = (ulong)DateTime.Now.Subtract(new DateTime(1970, 1, 1)).TotalSeconds - 1420070400;
		ulong num3 = num2 | ((num & 0x1FFFFFF) << 32) | 0x4200000000000000uL;
		byte[] array = CreateHardId();
		string text = BitConverter.ToString(array).Replace("-", "");
		text = text.Substring(0, 17);
		ulong num4 = (ulong)DateTime.Now.Subtract(new DateTime(1970, 1, 1)).TotalSeconds - 86400;
		return $"_fz_uniq={num3};uniq={num3};age={num4};tid={text};";
	}

	private static byte[] CreateHardId()
	{
		uint num = (uint)DateTime.Now.Ticks;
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

	public static Companies ReadToObject(string json)
	{
		Companies companies = new Companies();
		MemoryStream memoryStream = new MemoryStream(Encoding.UTF8.GetBytes(json));
		DataContractJsonSerializer dataContractJsonSerializer = new DataContractJsonSerializer(companies.GetType());
		companies = dataContractJsonSerializer.ReadObject(memoryStream) as Companies;
		memoryStream.Close();
		return companies;
	}

	private static byte[] GetSignature(byte[] data)
	{
		MD5Managed mD5Managed = new MD5Managed();
		mD5Managed.HashCore(data, 0, data.Length);
		byte[] array = mD5Managed.HashFinal();
		mD5Managed.Initialize(clearConetext: true);
		mD5Managed.HashCore(array, 0, 16);
		byte[] array2 = new byte[32]
		{
			61, 123, 21, 22, 214, 234, 187, 52, 217, 214,
			99, 227, 98, 62, 27, 215, 251, 220, 174, 244,
			87, 59, 223, 53, 127, 168, 207, 11, 190, 173,
			146, 127
		};
		mD5Managed.HashCore(array2, 0, 32);
		return mD5Managed.HashFinal();
	}
}
