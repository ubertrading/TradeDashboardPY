using System;
using System.Text;

namespace mtapi.mt5;

public class ConvertTo
{
	public static DateTime StartTime = new DateTime(1970, 1, 1, 0, 0, 0, 0);

	private static double[] DegreeP = new double[16]
	{
		1.0, 10.0, 100.0, 1000.0, 10000.0, 100000.0, 1000000.0, 10000000.0, 100000000.0, 1000000000.0,
		10000000000.0, 100000000000.0, 1000000000000.0, 10000000000000.0, 100000000000000.0, 1000000000000000.0
	};

	public static DateTime DateTime(long time)
	{
		return StartTime.AddSeconds(time);
	}

	public static DateTime DateTimeMs(long time)
	{
		return StartTime.AddMilliseconds(time);
	}

	public static long Long(DateTime time)
	{
		if (time <= StartTime)
		{
			return 0L;
		}
		return (long)time.Subtract(StartTime).TotalSeconds;
	}

	public static long LongMs(DateTime time)
	{
		if (time <= StartTime)
		{
			return 0L;
		}
		return (long)time.Subtract(StartTime).TotalMilliseconds;
	}

	internal static double LongLongToDouble(int digits, long value)
	{
		digits = Math.Min(digits, 11);
		return Math.Round((double)value / DegreeP[digits], digits);
	}

	internal static string String(byte[] buf)
	{
		int num = 0;
		for (int i = 0; i < buf.Length && (buf[i] != 0 || buf[i + 1] != 0); i += 2)
		{
			num++;
		}
		byte[] array = new byte[num * 2];
		for (int j = 0; j < num * 2; j++)
		{
			array[j] = buf[j];
		}
		return Encoding.Unicode.GetString(array);
	}
}
