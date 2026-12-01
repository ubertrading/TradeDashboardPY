using System;
using System.IO;
using System.Net;
using System.Threading;

namespace mtapi.mt5;

internal class Http
{
	private class DownloadStringResult
	{
		public string Res = null;

		public Exception Ex = null;
	}

	private string Url;

	public string DownloadString(string url, int timeout)
	{
		Url = url;
		Thread thread = new Thread(ThreadStart);
		DownloadStringResult downloadStringResult = new DownloadStringResult();
		thread.Start(downloadStringResult);
		if (!thread.Join(timeout))
		{
			throw new TimeoutException("DownloadString timeout(" + url + ") in " + timeout + "ms");
		}
		if (downloadStringResult.Ex != null)
		{
			throw downloadStringResult.Ex;
		}
		return downloadStringResult.Res;
	}

	private void ThreadStart(object param)
	{
		DownloadStringResult downloadStringResult = (DownloadStringResult)param;
		try
		{
			HttpWebRequest httpWebRequest = (HttpWebRequest)WebRequest.Create(Url);
			httpWebRequest.Method = "GET";
			httpWebRequest.ContentType = "application/text";
			HttpWebResponse httpWebResponse = (HttpWebResponse)httpWebRequest.GetResponse();
			downloadStringResult.Res = new StreamReader(httpWebResponse.GetResponseStream()).ReadToEnd();
		}
		catch (Exception ex)
		{
			downloadStringResult.Ex = new Exception("DownloadString(" + Url + "): " + ex.Message);
		}
	}
}
