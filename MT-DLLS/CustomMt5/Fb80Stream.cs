namespace mtapi.mt5.Internal;

internal static class Fb80Stream
{
	public sealed class Cipher
	{
		private readonly byte[] _sbox;

		private uint _counter;

		private byte _acc;

		public Cipher(byte[] sbox)
		{
			_sbox = sbox;
			_counter = 0u;
			_acc = 0;
		}

		public void Encrypt(byte[] buf, int off, int len)
		{
			byte b = _acc;
			uint num = _counter;
			for (int i = 0; i < len; i++)
			{
				byte b2 = buf[off + i];
				buf[off + i] = (byte)(b2 ^ (byte)(b + _sbox[num & 0xFF]));
				b = b2;
				num++;
			}
			_acc = b;
			_counter = num;
		}

		public void Decrypt(byte[] buf, int off, int len)
		{
			byte b = _acc;
			uint num = _counter;
			for (int i = 0; i < len; i++)
			{
				byte b2 = buf[off + i];
				b = (buf[off + i] = (byte)(b2 ^ (byte)(b + _sbox[num & 0xFF])));
				num++;
			}
			_acc = b;
			_counter = num;
		}
	}
}
