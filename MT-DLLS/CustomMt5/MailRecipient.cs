using System;

namespace mtapi.mt5;

internal class MailRecipient : FromBufReader
{
	public long Id;

	public string Name;

	internal override object ReadFromBuf(InBuf buf)
	{
		int num = buf.CurrentIndex + 136;
		MailRecipient mailRecipient = new MailRecipient();
		mailRecipient.Id = BitConverter.ToInt64(buf.Bytes(8), 0);
		mailRecipient.Name = FromBufReader.GetString(buf.Bytes(128));
		if (buf.CurrentIndex != num)
		{
			throw new Exception("Wrong reading from buffer(buf.CurrentIndex != endInd): " + buf.CurrentIndex + " != " + num);
		}
		return mailRecipient;
	}
}
