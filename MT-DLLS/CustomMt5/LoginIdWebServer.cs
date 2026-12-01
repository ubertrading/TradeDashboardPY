using System;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;

namespace mtapi.mt5;

internal class LoginIdWebServer
{
	private class Result
	{
		public ulong Id = 0uL;

		public Exception Ex = null;
	}

	public ulong Decode(string url, string guid, byte[] bytes, int timeout, bool decodeNew = false)
	{
		for (int i = 0; i < 3; i++)
		{
			Thread thread = new Thread(delegate(object param)
			{
				Result result2 = (Result)param;
				string text = null;
				ConnectException ex = null;
				try
				{
					HttpWebRequest httpWebRequest = (HttpWebRequest)WebRequest.Create(url + "?guid=" + guid);
					string text2 = Convert.ToBase64String(bytes);
					if (decodeNew)
					{
						text2 = "loginidnew5" + text2;
					}
					byte[] bytes2 = Encoding.ASCII.GetBytes(text2);
					httpWebRequest.Method = "POST";
					httpWebRequest.ContentType = "application/text";
					httpWebRequest.ContentLength = bytes2.Length;
					using (Stream stream = httpWebRequest.GetRequestStream())
					{
						stream.Write(bytes2, 0, bytes2.Length);
					}
					HttpWebResponse httpWebResponse = (HttpWebResponse)httpWebRequest.GetResponse();
					text = new StreamReader(httpWebResponse.GetResponseStream()).ReadToEnd();
					if (httpWebResponse.StatusCode == HttpStatusCode.Created)
					{
						throw new Exception(text);
					}
					if (httpWebResponse.StatusCode == HttpStatusCode.OK)
					{
						ex = null;
					}
				}
				catch (Exception ex2)
				{
					ex = new ConnectException("LoginIdWebServer(" + url + "): " + ex2.Message);
				}
				ulong result3;
				if (ex != null)
				{
					result2.Ex = ex;
				}
				else if (ulong.TryParse(text, out result3))
				{
					result2.Id = result3;
				}
				else
				{
					result2.Ex = new ConnectException("LoginIdWebServer response(" + url + "): " + text);
				}
			});
			Result result = new Result();
			thread.Start(result);
			if (!thread.Join(timeout / 2))
			{
				if (i == 2)
				{
					throw new ConnectException("No reply from login id web server(" + url + ") in " + timeout + "ms");
				}
			}
			else
			{
				if (result.Ex == null)
				{
					return result.Id;
				}
				if (i == 2)
				{
					throw result.Ex;
				}
			}
		}
		throw new ConnectException("Cannot get login id from web server(" + url + ")");
	}
}
