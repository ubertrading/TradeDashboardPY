using System.Text;

namespace mtapi.mt5.Internal;

internal class TickHistory
{
	private readonly MT5API QuoteClient;

	internal TickHistory(MT5API qc)
	{
		QuoteClient = qc;
	}

	public void RequestTickHistory(string symbol, int year, int month, int day, uint count, Container[] exist = null)
	{
		OutBuf outBuf = new OutBuf();
		outBuf.ByteToBuffer(14);
		byte[] bytes = Encoding.Unicode.GetBytes(symbol);
		outBuf.Add(bytes);
		outBuf.Add(new byte[64 - bytes.Length]);
		outBuf.Add(Date.Convert(day, month, year - 1970));
		outBuf.LongToBuffer(count);
		if (exist == null)
		{
			outBuf.LongToBuffer(0u);
		}
		else
		{
			outBuf.LongToBuffer((uint)exist.Length);
			foreach (Container cont in exist)
			{
				outBuf.DataToBuffer(GetTicksBase(cont));
			}
		}
		OutBuf outBuf2 = new OutBuf();
		outBuf2.WordToBuffer(499);
		outBuf2.Add(bytes);
		outBuf2.Add(new byte[64 - bytes.Length]);
		outBuf2.Add(Date.Convert(day, month, year - 1970));
		outBuf2.Add(Date.Convert(day, month, year - 1970));
		outBuf2.IntToBuffer(0);
		outBuf2.IntToBuffer(0);
		outBuf2.IntToBuffer(0);
		outBuf2.IntToBuffer(0);
		outBuf2.ByteToBuffer(2);
		outBuf2.IntToBuffer(0);
		outBuf2.WordToBuffer(5);
		outBuf2.WordToBuffer(6);
		outBuf2.LongToBuffer(1u);
		outBuf.Add(outBuf2.ToArray());
		outBuf.Add(new byte[499 - outBuf2.List.Count]);
		QuoteClient.Connection.SendPacket(105, outBuf).Wait();
	}

	private byte[] GetTicksBase(Container cont)
	{
		OutBuf outBuf = new OutBuf();
		outBuf.WordToBuffer(cont.Header.Date);
		outBuf.WordToBuffer(0);
		outBuf.IntToBuffer(cont.Header.Time);
		outBuf.IntToBuffer(cont.Header.DataSize);
		outBuf.IntToBuffer(0);
		outBuf.WordToBuffer((ushort)cont.Header.Flags);
		outBuf.WordToBuffer(0);
		outBuf.LongToBuffer(cont.Header.Crc32);
		return outBuf.ToArray();
	}
}
