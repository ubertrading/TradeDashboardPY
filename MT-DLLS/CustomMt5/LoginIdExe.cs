using System;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace mtapi.mt5;

internal class LoginIdExe
{
	public static ulong Get(byte[] data, string path)
	{
		ProcessStartInfo processStartInfo = new ProcessStartInfo();
		processStartInfo.UseShellExecute = false;
		processStartInfo.RedirectStandardInput = true;
		processStartInfo.RedirectStandardOutput = true;
		processStartInfo.RedirectStandardError = true;
		processStartInfo.FileName = path;
		processStartInfo.WorkingDirectory = new FileInfo(path).DirectoryName;
		Process process = new Process();
		process.StartInfo = processStartInfo;
		process.Start();
		using (Stream stream = process.StandardInput.BaseStream)
		{
			stream.Write(BitConverter.GetBytes(data.Length), 0, 4);
			stream.Write(data, 0, data.Length);
			stream.Flush();
		}
		using Stream stream2 = process.StandardOutput.BaseStream;
		byte[] array = new byte[4];
		int num = stream2.Read(array, 0, array.Length);
		if (num < 4)
		{
			throw new Exception("Cannot read header");
		}
		int num2 = BitConverter.ToInt32(array, 0);
		array = new byte[num2];
		num = stream2.Read(array, 0, array.Length);
		if (num != array.Length)
		{
			throw new Exception("Wrong input");
		}
		if (num != 8)
		{
			throw new Exception(Encoding.UTF8.GetString(array));
		}
		return BitConverter.ToUInt64(array, 0);
	}
}
