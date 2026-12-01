using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace mtapi.mt5;

public class SymbolInfo : FromBufReader, IEqualityComparer<SymbolInfo>, IEqualityComparer
{
	public long UpdateTime;

	public string Currency;

	public string ISIN;

	public string Description;

	private string sE8;

	public string Basis;

	private string s1A8;

	public string RefToSite;

	public int Custom;

	private byte[] s3EC;

	internal string BaseCurrency;

	public string ProfitCurrency;

	public string MarginCurrency;

	internal int s468;

	public int Precision;

	private int s470;

	private int s474;

	private int s478;

	public int BkgndColor;

	private int s480;

	private int s484;

	private int s488;

	private int s48C;

	public int Digits;

	public double Points;

	public double LimitPoints;

	public int Id;

	private byte[] s4A8;

	private long s4C8;

	public int DepthOfMarket;

	private int s4D4;

	private byte[] s4D8;

	private int s4FC;

	private int s500;

	private int s504;

	private int s508;

	private int s50C;

	private byte[] s510;

	internal long s550;

	public int Spread;

	private int s55C;

	public double TickValue;

	public double TickSize;

	public double ContractSize;

	public GTCMode GTCMode;

	public CalculationMode CalcMode;

	private int s580;

	private int s584;

	public double SettlementPrice;

	public double LowerLimit;

	public double UpperLimit;

	private double s5A0;

	private int s5A8;

	public double FaceValue;

	public double AccruedInterest;

	private byte[] s5BC;

	private long s5C8;

	public long FirstTradeTime;

	public long LastTradeTime;

	private byte[] s5E0;

	private int s620;

	private int s624;

	private byte[] s628;

	[Obsolete("Not filled any more (account specific, symbol infos are shared between sessions); use QuoteClient.GetBidTickValue")]
	public double bid_tickvalue;

	[Obsolete("Not filled any more (account specific, symbol infos are shared between sessions); use QuoteClient.GetAskTickValue")]
	public double ask_tickvalue;

	private string s68;

	private string _sE8;

	internal static int Size = 1696;

	internal override object ReadFromBuf(InBuf buf)
	{
		int num = buf.CurrentIndex + 1696;
		if (buf.SymBuild > 2097)
		{
			num += 256;
		}
		SymbolInfo symbolInfo = new SymbolInfo();
		symbolInfo.UpdateTime = BitConverter.ToInt64(buf.Bytes(8), 0);
		symbolInfo.Currency = FromBufReader.GetString(buf.Bytes(64));
		symbolInfo.ISIN = FromBufReader.GetString(buf.Bytes(32));
		if (buf.SymBuild > 2097)
		{
			FromBufReader.GetString(buf.Bytes(128));
			FromBufReader.GetString(buf.Bytes(128));
		}
		symbolInfo.Description = FromBufReader.GetString(buf.Bytes(128));
		FromBufReader.GetString(buf.Bytes(128));
		symbolInfo.Basis = FromBufReader.GetString(buf.Bytes(64));
		symbolInfo.s1A8 = FromBufReader.GetString(buf.Bytes(64));
		symbolInfo.RefToSite = FromBufReader.GetString(buf.Bytes(512));
		symbolInfo.Custom = BitConverter.ToInt32(buf.Bytes(4), 0);
		buf.Bytes(28);
		symbolInfo.BaseCurrency = FromBufReader.GetString(buf.Bytes(32));
		symbolInfo.ProfitCurrency = FromBufReader.GetString(buf.Bytes(32));
		symbolInfo.MarginCurrency = FromBufReader.GetString(buf.Bytes(32));
		symbolInfo.s468 = BitConverter.ToInt32(buf.Bytes(4), 0);
		symbolInfo.Precision = BitConverter.ToInt32(buf.Bytes(4), 0);
		symbolInfo.s470 = BitConverter.ToInt32(buf.Bytes(4), 0);
		symbolInfo.s474 = BitConverter.ToInt32(buf.Bytes(4), 0);
		symbolInfo.s478 = BitConverter.ToInt32(buf.Bytes(4), 0);
		symbolInfo.BkgndColor = BitConverter.ToInt32(buf.Bytes(4), 0);
		symbolInfo.s480 = BitConverter.ToInt32(buf.Bytes(4), 0);
		symbolInfo.s484 = BitConverter.ToInt32(buf.Bytes(4), 0);
		symbolInfo.s488 = BitConverter.ToInt32(buf.Bytes(4), 0);
		symbolInfo.s48C = BitConverter.ToInt32(buf.Bytes(4), 0);
		symbolInfo.Digits = BitConverter.ToInt32(buf.Bytes(4), 0);
		symbolInfo.Points = BitConverter.ToDouble(buf.Bytes(8), 0);
		symbolInfo.LimitPoints = BitConverter.ToDouble(buf.Bytes(8), 0);
		symbolInfo.Id = BitConverter.ToInt32(buf.Bytes(4), 0);
		buf.Bytes(32);
		symbolInfo.s4C8 = BitConverter.ToInt64(buf.Bytes(8), 0);
		symbolInfo.DepthOfMarket = BitConverter.ToInt32(buf.Bytes(4), 0);
		symbolInfo.s4D4 = BitConverter.ToInt32(buf.Bytes(4), 0);
		buf.Bytes(36);
		symbolInfo.s4FC = BitConverter.ToInt32(buf.Bytes(4), 0);
		symbolInfo.s500 = BitConverter.ToInt32(buf.Bytes(4), 0);
		symbolInfo.s504 = BitConverter.ToInt32(buf.Bytes(4), 0);
		symbolInfo.s508 = BitConverter.ToInt32(buf.Bytes(4), 0);
		symbolInfo.s50C = BitConverter.ToInt32(buf.Bytes(4), 0);
		buf.Bytes(64);
		symbolInfo.s550 = BitConverter.ToInt64(buf.Bytes(8), 0);
		symbolInfo.Spread = BitConverter.ToInt32(buf.Bytes(4), 0);
		symbolInfo.s55C = BitConverter.ToInt32(buf.Bytes(4), 0);
		symbolInfo.TickValue = BitConverter.ToDouble(buf.Bytes(8), 0);
		symbolInfo.TickSize = BitConverter.ToDouble(buf.Bytes(8), 0);
		symbolInfo.ContractSize = BitConverter.ToDouble(buf.Bytes(8), 0);
		symbolInfo.GTCMode = (GTCMode)BitConverter.ToInt32(buf.Bytes(4), 0);
		symbolInfo.CalcMode = (CalculationMode)BitConverter.ToInt32(buf.Bytes(4), 0);
		symbolInfo.s580 = BitConverter.ToInt32(buf.Bytes(4), 0);
		symbolInfo.s584 = BitConverter.ToInt32(buf.Bytes(4), 0);
		symbolInfo.SettlementPrice = BitConverter.ToDouble(buf.Bytes(8), 0);
		symbolInfo.LowerLimit = BitConverter.ToDouble(buf.Bytes(8), 0);
		symbolInfo.UpperLimit = BitConverter.ToDouble(buf.Bytes(8), 0);
		symbolInfo.s5A0 = BitConverter.ToDouble(buf.Bytes(8), 0);
		symbolInfo.s5A8 = BitConverter.ToInt32(buf.Bytes(4), 0);
		symbolInfo.FaceValue = BitConverter.ToDouble(buf.Bytes(8), 0);
		symbolInfo.AccruedInterest = BitConverter.ToDouble(buf.Bytes(8), 0);
		buf.Bytes(12);
		symbolInfo.s5C8 = BitConverter.ToInt64(buf.Bytes(8), 0);
		symbolInfo.FirstTradeTime = BitConverter.ToInt64(buf.Bytes(8), 0);
		symbolInfo.LastTradeTime = BitConverter.ToInt64(buf.Bytes(8), 0);
		buf.Bytes(64);
		symbolInfo.s620 = BitConverter.ToInt32(buf.Bytes(4), 0);
		symbolInfo.s624 = BitConverter.ToInt32(buf.Bytes(4), 0);
		buf.Bytes(120);
		if (buf.CurrentIndex != num)
		{
			throw new Exception("Wrong reading from buffer(buf.CurrentIndex != endInd): " + buf.CurrentIndex + " != " + num);
		}
		return symbolInfo;
	}

	public static bool AreEqual(SymbolInfo si1, SymbolInfo si2)
	{
		return si1.UpdateTime == si2.UpdateTime && si1.Currency == si2.Currency && si1.ISIN == si2.ISIN && si1.Description == si2.Description && si1.Basis == si2.Basis && si1.RefToSite == si2.RefToSite && si1.Custom == si2.Custom && si1.ProfitCurrency == si2.ProfitCurrency && si1.MarginCurrency == si2.MarginCurrency && si1.Precision == si2.Precision && si1.BkgndColor == si2.BkgndColor && si1.Digits == si2.Digits && Math.Abs(si1.Points - si2.Points) < 1E-08 && Math.Abs(si1.LimitPoints - si2.LimitPoints) < 1E-08 && si1.Id == si2.Id && si1.DepthOfMarket == si2.DepthOfMarket && si1.Spread == si2.Spread && Math.Abs(si1.TickValue - si2.TickValue) < 1E-08 && Math.Abs(si1.TickSize - si2.TickSize) < 1E-08 && Math.Abs(si1.ContractSize - si2.ContractSize) < 1E-08 && si1.GTCMode == si2.GTCMode && si1.CalcMode == si2.CalcMode && Math.Abs(si1.SettlementPrice - si2.SettlementPrice) < 1E-08 && Math.Abs(si1.LowerLimit - si2.LowerLimit) < 1E-08 && Math.Abs(si1.UpperLimit - si2.UpperLimit) < 1E-08 && Math.Abs(si1.FaceValue - si2.FaceValue) < 1E-08 && Math.Abs(si1.AccruedInterest - si2.AccruedInterest) < 1E-08 && si1.FirstTradeTime == si2.FirstTradeTime && si1.LastTradeTime == si2.LastTradeTime && AreByteArraysEqual(si1.s3EC, si2.s3EC) && AreByteArraysEqual(si1.s4A8, si2.s4A8) && AreByteArraysEqual(si1.s4D8, si2.s4D8) && AreByteArraysEqual(si1.s510, si2.s510) && AreByteArraysEqual(si1.s5BC, si2.s5BC) && AreByteArraysEqual(si1.s5E0, si2.s5E0) && AreByteArraysEqual(si1.s628, si2.s628);
	}

	private static bool AreByteArraysEqual(byte[] arr1, byte[] arr2)
	{
		if (arr1 == null || arr2 == null)
		{
			return arr1 == arr2;
		}
		return arr1.SequenceEqual(arr2);
	}

	public new bool Equals(object x, object y)
	{
		return AreEqual((SymbolInfo)x, (SymbolInfo)y);
	}

	public int GetHashCode(object obj)
	{
		return obj.GetHashCode();
	}

	public bool Equals(SymbolInfo x, SymbolInfo y)
	{
		return AreEqual(x, y);
	}

	public int GetHashCode(SymbolInfo obj)
	{
		return obj.GetHashCode();
	}
}
