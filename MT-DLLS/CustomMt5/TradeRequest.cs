using System;

namespace mtapi.mt5;

public class TradeRequest : FromBufReader
{
	public int RequestId;

	private byte[] s4;

	public TradeType TradeType;

	public ulong Login;

	private byte[] s50;

	public ulong TransferLogin;

	private string sA0;

	public string Currency;

	internal ulong Volume;

	private long s168;

	public int Digits;

	internal long s174;

	private byte[] s17C;

	public long OrderTicket;

	private byte[] s198;

	private long s1D8;

	public long ExpirationTime;

	public OrderType OrderType;

	public FillPolicy FillPolicy;

	public ExpirationType ExpirationType;

	public long Flags;

	public PlacedType PlacedType;

	private byte[] s200;

	public double Price;

	public double OrderPrice;

	public double StopLoss;

	public double TakeProfit;

	public ulong Deviation;

	private byte[] s238;

	public long ExpertId;

	public string Comment;

	public long DealTicket;

	public long ByCloseTicket;

	private byte[] s2B0;

	public double Lots => (double)Volume / 100000000.0;

	internal override object ReadFromBuf(InBuf buf)
	{
		int num = buf.CurrentIndex + 800;
		TradeRequest tradeRequest = new TradeRequest();
		tradeRequest.RequestId = BitConverter.ToInt32(buf.Bytes(4), 0);
		tradeRequest.s4 = new byte[64];
		for (int i = 0; i < 64; i++)
		{
			tradeRequest.s4[i] = buf.Byte();
		}
		tradeRequest.TradeType = (TradeType)BitConverter.ToInt32(buf.Bytes(4), 0);
		tradeRequest.Login = BitConverter.ToUInt64(buf.Bytes(8), 0);
		tradeRequest.s50 = new byte[72];
		for (int j = 0; j < 72; j++)
		{
			tradeRequest.s50[j] = buf.Byte();
		}
		tradeRequest.TransferLogin = BitConverter.ToUInt64(buf.Bytes(8), 0);
		tradeRequest.sA0 = FromBufReader.GetString(buf.Bytes(128));
		tradeRequest.Currency = FromBufReader.GetString(buf.Bytes(64));
		tradeRequest.Volume = BitConverter.ToUInt64(buf.Bytes(8), 0);
		tradeRequest.s168 = BitConverter.ToInt64(buf.Bytes(8), 0);
		tradeRequest.Digits = BitConverter.ToInt32(buf.Bytes(4), 0);
		tradeRequest.s174 = BitConverter.ToInt64(buf.Bytes(8), 0);
		tradeRequest.s17C = new byte[20];
		for (int k = 0; k < 20; k++)
		{
			tradeRequest.s17C[k] = buf.Byte();
		}
		tradeRequest.OrderTicket = BitConverter.ToInt64(buf.Bytes(8), 0);
		tradeRequest.s198 = new byte[64];
		for (int l = 0; l < 64; l++)
		{
			tradeRequest.s198[l] = buf.Byte();
		}
		tradeRequest.s1D8 = BitConverter.ToInt64(buf.Bytes(8), 0);
		tradeRequest.ExpirationTime = BitConverter.ToInt64(buf.Bytes(8), 0);
		tradeRequest.OrderType = (OrderType)BitConverter.ToInt32(buf.Bytes(4), 0);
		tradeRequest.FillPolicy = (FillPolicy)BitConverter.ToInt32(buf.Bytes(4), 0);
		tradeRequest.ExpirationType = (ExpirationType)BitConverter.ToInt32(buf.Bytes(4), 0);
		tradeRequest.Flags = BitConverter.ToInt64(buf.Bytes(8), 0);
		tradeRequest.PlacedType = (PlacedType)BitConverter.ToInt32(buf.Bytes(4), 0);
		tradeRequest.s200 = new byte[16];
		for (int m = 0; m < 16; m++)
		{
			tradeRequest.s200[m] = buf.Byte();
		}
		tradeRequest.Price = BitConverter.ToDouble(buf.Bytes(8), 0);
		tradeRequest.OrderPrice = BitConverter.ToDouble(buf.Bytes(8), 0);
		tradeRequest.StopLoss = BitConverter.ToDouble(buf.Bytes(8), 0);
		tradeRequest.TakeProfit = BitConverter.ToDouble(buf.Bytes(8), 0);
		tradeRequest.Deviation = BitConverter.ToUInt64(buf.Bytes(8), 0);
		tradeRequest.s238 = new byte[32];
		for (int n = 0; n < 32; n++)
		{
			tradeRequest.s238[n] = buf.Byte();
		}
		tradeRequest.ExpertId = BitConverter.ToInt64(buf.Bytes(8), 0);
		tradeRequest.Comment = FromBufReader.GetString(buf.Bytes(64));
		tradeRequest.DealTicket = BitConverter.ToInt64(buf.Bytes(8), 0);
		tradeRequest.ByCloseTicket = BitConverter.ToInt64(buf.Bytes(8), 0);
		tradeRequest.s2B0 = new byte[112];
		for (int num2 = 0; num2 < 112; num2++)
		{
			tradeRequest.s2B0[num2] = buf.Byte();
		}
		if (buf.CurrentIndex != num)
		{
			throw new Exception("Wrong reading from buffer(buf.CurrentIndex != endInd): " + buf.CurrentIndex + " != " + num);
		}
		return tradeRequest;
	}

	internal void WriteToBuf(OutBuf buf)
	{
		buf.Add(RequestId);
		buf.Add(s4, 64);
		buf.Add((int)TradeType);
		buf.Add(Login);
		buf.Add(s50, 72);
		buf.Add(TransferLogin);
		buf.Add(sA0, 32);
		buf.Add(Currency, 16);
		buf.Add(Volume);
		buf.Add(s168);
		buf.Add(Digits);
		buf.Add(s174);
		buf.Add(s17C, 20);
		buf.Add(OrderTicket);
		buf.Add(s198, 64);
		buf.Add(s1D8);
		buf.Add(ExpirationTime);
		buf.Add((int)OrderType);
		buf.Add((int)FillPolicy);
		buf.Add((int)ExpirationType);
		buf.Add(Flags);
		buf.Add((int)PlacedType);
		buf.Add(s200, 16);
		buf.Add(Price);
		buf.Add(OrderPrice);
		buf.Add(StopLoss);
		buf.Add(TakeProfit);
		buf.Add(Deviation);
		buf.Add(s238, 32);
		buf.Add(ExpertId);
		buf.Add(Comment, 16);
		buf.Add(DealTicket);
		buf.Add(ByCloseTicket);
		buf.Add(s2B0, 112);
	}
}
