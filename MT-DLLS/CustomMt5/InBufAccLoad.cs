using System;
using System.Collections.Concurrent;
using System.Threading;

namespace mtapi.mt5;

internal class InBufAccLoad : InBuf
{
	private class QFrame
	{
		public byte[] Data;

		public bool Compressed;
	}

	private readonly ConcurrentQueue<QFrame> BufferQueue = new ConcurrentQueue<QFrame>();

	internal Func<byte[], byte[]> DecompressFn;

	internal readonly AutoResetEvent AbbBufEvent = new AutoResetEvent(initialState: false);

	private readonly int Timeout;

	public bool LoadFinish = false;

	private int IndexForAllBufferrs = 0;

	internal long TotalFrames;

	internal long TotalBytes;

	public override int CurrentIndex => IndexForAllBufferrs;

	public override bool hasData
	{
		get
		{
			if (!LoadFinish)
			{
				return true;
			}
			if (Ind >= Buf.Length && BufferQueue.Count == 0)
			{
				return false;
			}
			return true;
		}
	}

	public override int Left => int.MaxValue;

	public InBufAccLoad(byte[] buf, int start, int timeout)
		: base(buf, start)
	{
		Timeout = timeout;
	}

	public InBufAccLoad(byte[] buf, PacketHdr hdr, int timeout)
		: base(buf, hdr)
	{
		Timeout = timeout;
	}

	public void AddBuffer(byte[] buf, bool compressed = false)
	{
		Interlocked.Increment(ref TotalFrames);
		Interlocked.Add(ref TotalBytes, (buf != null) ? buf.Length : 0);
		BufferQueue.Enqueue(new QFrame
		{
			Data = buf,
			Compressed = compressed
		});
		AbbBufEvent.Set();
	}

	private byte[] Materialize(QFrame f)
	{
		return (f.Compressed && DecompressFn != null) ? DecompressFn(f.Data) : f.Data;
	}

	public override byte Byte()
	{
		if (Ind == Buf.Length)
		{
			if (BufferQueue.TryDequeue(out var result))
			{
				Buf = Materialize(result);
				Ind = 0;
			}
			else
			{
				QFrame result2;
				while (true)
				{
					if (AbbBufEvent.WaitOne(Timeout))
					{
						if (BufferQueue.TryDequeue(out result2))
						{
							break;
						}
						if (LoadFinish)
						{
							return 0;
						}
						continue;
					}
					int timeout = Timeout;
					throw new TimeoutException("Cannot get InBufAccLoad data in " + timeout + "ms");
				}
				Buf = Materialize(result2);
				Ind = 0;
			}
		}
		IndexForAllBufferrs++;
		return base.Byte();
	}
}
