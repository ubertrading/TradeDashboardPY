using System;
using System.Collections.Generic;

namespace mtapi.mt5.Internal;

internal static class Fb80Frame
{
	public sealed class SeqCounter
	{
		private readonly Dictionary<ushort, ushort> _next = new Dictionary<ushort, ushort>();

		public ushort Take(ushort chan)
		{
			_next.TryGetValue(chan, out var value);
			_next[chan] = (ushort)(value + 1);
			return value;
		}
	}

	public const ushort TRADE_CHAN = 2;

	public const byte TYPE_FB80 = 251;

	public static byte[] Encode(byte type, ushort seq, ushort chan, byte[] payload)
	{
		int num = ((payload != null) ? payload.Length : 0);
		byte[] array = new byte[9 + num];
		array[0] = type;
		array[1] = (byte)((uint)num & 0xFFu);
		array[2] = (byte)((uint)(num >> 8) & 0xFFu);
		array[3] = (byte)((uint)(num >> 16) & 0xFFu);
		array[4] = (byte)((uint)(num >> 24) & 0xFFu);
		array[5] = (byte)(seq & 0xFFu);
		array[6] = (byte)((uint)(seq >> 8) & 0xFFu);
		array[7] = (byte)(chan & 0xFFu);
		array[8] = (byte)((uint)(chan >> 8) & 0xFFu);
		if (num > 0)
		{
			Array.Copy(payload, 0, array, 9, num);
		}
		return array;
	}

	public static void ParseHeader(byte[] hdr, out byte type, out int payloadLen, out ushort seq, out ushort chan)
	{
		type = hdr[0];
		payloadLen = hdr[1] | (hdr[2] << 8) | (hdr[3] << 16) | (hdr[4] << 24);
		seq = (ushort)(hdr[5] | (hdr[6] << 8));
		chan = (ushort)(hdr[7] | (hdr[8] << 8));
	}
}
