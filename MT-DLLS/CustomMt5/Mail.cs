using System.Collections.Generic;
using System.Text;

namespace mtapi.mt5;

internal class Mail
{
	internal readonly MT5API QC;

	internal List<MailMessage> Messages = new List<MailMessage>();

	public Mail(MT5API qc)
	{
		QC = qc;
	}

	internal void Parse(InBuf buf)
	{
		long num = buf.Long();
		int num2 = buf.Int();
		ushort num3 = buf.UShort();
		MailMessage mailMessage = new MailMessage();
		while (buf.Left > 0)
		{
			num2 = buf.Int();
			switch (buf.UShort())
			{
			case 1:
			{
				mailMessage.Id = buf.Long();
				long num4 = buf.Long();
				mailMessage.Time = ConvertTo.DateTime(buf.Long());
				ulong num5 = buf.ULong();
				ulong num6 = buf.ULong();
				byte b = buf.Byte();
				break;
			}
			case 3:
				mailMessage.Subject = ConvertTo.String(buf.Bytes(num2));
				break;
			case 4:
				mailMessage.From = ConvertTo.String(buf.Bytes(num2));
				break;
			case 5:
				mailMessage.To = ConvertTo.String(buf.Bytes(num2));
				break;
			}
		}
		Messages.Add(mailMessage);
		QC.OnMailCall(mailMessage);
	}

	internal void ParseBody(InBuf buf)
	{
		int num = buf.Int();
		if (num != 0)
		{
			throw new ServerException((Msg)num);
		}
		byte b = buf.Byte();
		int num2 = buf.Int();
		MailMessage mailMessage = new MailMessage();
		for (int i = 0; i < num2; i++)
		{
			int count = buf.Int();
			switch (buf.UShort())
			{
			case 1:
			{
				mailMessage.Id = buf.Long();
				long num3 = buf.Long();
				mailMessage.Time = ConvertTo.DateTime(buf.Long());
				ulong num4 = buf.ULong();
				ulong num5 = buf.ULong();
				byte b2 = buf.Byte();
				break;
			}
			case 3:
				mailMessage.Subject = ConvertTo.String(buf.Bytes(count));
				break;
			case 4:
				mailMessage.From = ConvertTo.String(buf.Bytes(count));
				break;
			case 5:
				mailMessage.To = ConvertTo.String(buf.Bytes(count));
				break;
			case 24:
			{
				byte[] bytes = buf.Bytes(count);
				mailMessage.Body = Encoding.Unicode.GetString(bytes);
				break;
			}
			}
		}
		Messages.Add(mailMessage);
		QC.OnMailCall(mailMessage);
	}

	public void SendMailRequest(long id)
	{
		OutBuf outBuf = new OutBuf();
		outBuf.ByteToBuffer(8);
		outBuf.LongLongToBuffer(id);
		QC.Connection.SendPacket(104, outBuf).Wait();
	}
}
