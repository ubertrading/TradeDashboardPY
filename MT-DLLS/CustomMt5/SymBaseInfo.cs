using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace mtapi.mt5;

public class SymBaseInfo : FromBufReader, IEqualityComparer<SymBaseInfo>, IEqualityComparer
{
	private byte[] s0;

	private string s10;

	private int s90;

	private long s94;

	internal long s9C;

	private long sA4;

	private byte[] sAC;

	private int sEC;

	private long sF0;

	private int sF8;

	private int sFC;

	private byte[] s100;

	public string CompanyName;

	private string s23C;

	private string s43C;

	private string s4BC;

	private string s6BC;

	private string s73C;

	private string s7BC;

	private string s8BC;

	private string s9BC;

	private int s83C;

	private string s840;

	private string s8C0;

	private string s940;

	private long s9C0;

	private byte[] s9C8;

	public string Currency;

	public int Digits;

	private byte[] sA4C;

	private int sACC;

	private int sAD0;

	private int sAD4;

	private string sAD8;

	private int[] sB58;

	private byte[] sB78;

	public int ReceiveUserMsg;

	private int sB9C;

	private byte[] sBA0;

	public AccMethod AccMethod;

	private int sBE4;

	private int sBE8;

	public MarginMode MarginMode;

	private double sBF0;

	private double sBF8;

	private int sC00;

	private double sC04;

	private int sC0C;

	private byte[] sC10;

	private int sC4C;

	private double sC50;

	private int sC58;

	private int sC5C;

	private int sC60;

	private double sC64;

	private long sC6C;

	private int sC74;

	private int sC78;

	private byte[] sC7C;

	public byte[] SymbolsHash;

	private byte[] sD84;

	public byte[] SpreadsHash;

	private byte[] sDB4;

	internal static int Size = 3716;

	internal override object ReadFromBuf(InBuf buf)
	{
		int num = ((buf.SymBuild > 2097) ? (buf.CurrentIndex + 4228) : (buf.CurrentIndex + 3716));
		SymBaseInfo symBaseInfo = new SymBaseInfo();
		symBaseInfo.s0 = new byte[16];
		for (int i = 0; i < 16; i++)
		{
			symBaseInfo.s0[i] = buf.Byte();
		}
		symBaseInfo.s10 = FromBufReader.GetString(buf.Bytes(128));
		symBaseInfo.s90 = BitConverter.ToInt32(buf.Bytes(4), 0);
		symBaseInfo.s94 = BitConverter.ToInt64(buf.Bytes(8), 0);
		symBaseInfo.s9C = BitConverter.ToInt64(buf.Bytes(8), 0);
		symBaseInfo.sA4 = BitConverter.ToInt64(buf.Bytes(8), 0);
		symBaseInfo.sAC = new byte[64];
		for (int j = 0; j < 64; j++)
		{
			symBaseInfo.sAC[j] = buf.Byte();
		}
		symBaseInfo.sEC = BitConverter.ToInt32(buf.Bytes(4), 0);
		symBaseInfo.sF0 = BitConverter.ToInt64(buf.Bytes(8), 0);
		symBaseInfo.sF8 = BitConverter.ToInt32(buf.Bytes(4), 0);
		symBaseInfo.sFC = BitConverter.ToInt32(buf.Bytes(4), 0);
		symBaseInfo.s100 = new byte[60];
		for (int k = 0; k < 60; k++)
		{
			symBaseInfo.s100[k] = buf.Byte();
		}
		symBaseInfo.CompanyName = FromBufReader.GetString(buf.Bytes(256));
		symBaseInfo.s23C = FromBufReader.GetString(buf.Bytes(512));
		symBaseInfo.s43C = FromBufReader.GetString(buf.Bytes(128));
		symBaseInfo.s4BC = FromBufReader.GetString(buf.Bytes(512));
		symBaseInfo.s6BC = FromBufReader.GetString(buf.Bytes(128));
		symBaseInfo.s73C = FromBufReader.GetString(buf.Bytes(128));
		if (buf.SymBuild <= 2097)
		{
			symBaseInfo.s7BC = FromBufReader.GetString(buf.Bytes(128));
		}
		else
		{
			symBaseInfo.s7BC = FromBufReader.GetString(buf.Bytes(256));
			symBaseInfo.s8BC = FromBufReader.GetString(buf.Bytes(256));
			symBaseInfo.s9BC = FromBufReader.GetString(buf.Bytes(128));
		}
		symBaseInfo.s83C = BitConverter.ToInt32(buf.Bytes(4), 0);
		symBaseInfo.s840 = FromBufReader.GetString(buf.Bytes(128));
		symBaseInfo.s8C0 = FromBufReader.GetString(buf.Bytes(128));
		symBaseInfo.s940 = FromBufReader.GetString(buf.Bytes(128));
		symBaseInfo.s9C0 = BitConverter.ToInt64(buf.Bytes(8), 0);
		symBaseInfo.s9C8 = new byte[64];
		for (int l = 0; l < 64; l++)
		{
			symBaseInfo.s9C8[l] = buf.Byte();
		}
		symBaseInfo.Currency = FromBufReader.GetString(buf.Bytes(64));
		if (symBaseInfo.Currency == "")
		{
			throw new Exception("Account currency is not correct");
		}
		symBaseInfo.Digits = BitConverter.ToInt32(buf.Bytes(4), 0);
		symBaseInfo.sA4C = new byte[128];
		for (int m = 0; m < 128; m++)
		{
			symBaseInfo.sA4C[m] = buf.Byte();
		}
		symBaseInfo.sACC = BitConverter.ToInt32(buf.Bytes(4), 0);
		symBaseInfo.sAD0 = BitConverter.ToInt32(buf.Bytes(4), 0);
		symBaseInfo.sAD4 = BitConverter.ToInt32(buf.Bytes(4), 0);
		symBaseInfo.sAD8 = FromBufReader.GetString(buf.Bytes(128));
		symBaseInfo.sB58 = new int[8];
		for (int n = 0; n < 8; n++)
		{
			symBaseInfo.sB58[n] = BitConverter.ToInt32(buf.Bytes(4), 0);
		}
		symBaseInfo.sB78 = new byte[32];
		for (int num2 = 0; num2 < 32; num2++)
		{
			symBaseInfo.sB78[num2] = buf.Byte();
		}
		symBaseInfo.ReceiveUserMsg = BitConverter.ToInt32(buf.Bytes(4), 0);
		symBaseInfo.sB9C = BitConverter.ToInt32(buf.Bytes(4), 0);
		symBaseInfo.sBA0 = new byte[64];
		for (int num3 = 0; num3 < 64; num3++)
		{
			symBaseInfo.sBA0[num3] = buf.Byte();
		}
		symBaseInfo.AccMethod = (AccMethod)BitConverter.ToInt32(buf.Bytes(4), 0);
		symBaseInfo.sBE4 = BitConverter.ToInt32(buf.Bytes(4), 0);
		symBaseInfo.sBE8 = BitConverter.ToInt32(buf.Bytes(4), 0);
		symBaseInfo.MarginMode = (MarginMode)BitConverter.ToInt32(buf.Bytes(4), 0);
		symBaseInfo.sBF0 = BitConverter.ToDouble(buf.Bytes(8), 0);
		symBaseInfo.sBF8 = BitConverter.ToDouble(buf.Bytes(8), 0);
		symBaseInfo.sC00 = BitConverter.ToInt32(buf.Bytes(4), 0);
		symBaseInfo.sC04 = BitConverter.ToDouble(buf.Bytes(8), 0);
		symBaseInfo.sC0C = BitConverter.ToInt32(buf.Bytes(4), 0);
		symBaseInfo.sC10 = new byte[60];
		for (int num4 = 0; num4 < 60; num4++)
		{
			symBaseInfo.sC10[num4] = buf.Byte();
		}
		symBaseInfo.sC4C = BitConverter.ToInt32(buf.Bytes(4), 0);
		symBaseInfo.sC50 = BitConverter.ToDouble(buf.Bytes(8), 0);
		symBaseInfo.sC58 = BitConverter.ToInt32(buf.Bytes(4), 0);
		symBaseInfo.sC5C = BitConverter.ToInt32(buf.Bytes(4), 0);
		symBaseInfo.sC60 = BitConverter.ToInt32(buf.Bytes(4), 0);
		symBaseInfo.sC64 = BitConverter.ToDouble(buf.Bytes(8), 0);
		symBaseInfo.sC6C = BitConverter.ToInt64(buf.Bytes(8), 0);
		symBaseInfo.sC74 = BitConverter.ToInt32(buf.Bytes(4), 0);
		symBaseInfo.sC78 = BitConverter.ToInt32(buf.Bytes(4), 0);
		symBaseInfo.sC7C = new byte[248];
		for (int num5 = 0; num5 < 248; num5++)
		{
			symBaseInfo.sC7C[num5] = buf.Byte();
		}
		symBaseInfo.SymbolsHash = new byte[16];
		for (int num6 = 0; num6 < 16; num6++)
		{
			symBaseInfo.SymbolsHash[num6] = buf.Byte();
		}
		symBaseInfo.sD84 = new byte[32];
		for (int num7 = 0; num7 < 32; num7++)
		{
			symBaseInfo.sD84[num7] = buf.Byte();
		}
		symBaseInfo.SpreadsHash = new byte[16];
		for (int num8 = 0; num8 < 16; num8++)
		{
			symBaseInfo.SpreadsHash[num8] = buf.Byte();
		}
		symBaseInfo.sDB4 = new byte[208];
		for (int num9 = 0; num9 < 208; num9++)
		{
			symBaseInfo.sDB4[num9] = buf.Byte();
		}
		if (buf.CurrentIndex != num)
		{
			throw new Exception("Wrong reading from buffer(buf.CurrentIndex != endInd): " + buf.CurrentIndex + " != " + num);
		}
		return symBaseInfo;
	}

	public static bool AreEqual(SymBaseInfo sbi1, SymBaseInfo sbi2)
	{
		if (!string.Equals(sbi1.CompanyName, sbi2.CompanyName) || !string.Equals(sbi1.Currency, sbi2.Currency) || !AreByteArraysEqual(sbi1.SymbolsHash, sbi2.SymbolsHash) || !AreByteArraysEqual(sbi1.SpreadsHash, sbi2.SpreadsHash))
		{
			return false;
		}
		return sbi1.Digits == sbi2.Digits && sbi1.ReceiveUserMsg == sbi2.ReceiveUserMsg && sbi1.AccMethod == sbi2.AccMethod && sbi1.MarginMode == sbi2.MarginMode && sbi1.s9C == sbi2.s9C;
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
		return AreEqual((SymBaseInfo)x, (SymBaseInfo)y);
	}

	public int GetHashCode(object obj)
	{
		return obj.GetHashCode();
	}

	public bool Equals(SymBaseInfo x, SymBaseInfo y)
	{
		return AreEqual(x, y);
	}

	public int GetHashCode(SymBaseInfo obj)
	{
		return obj.GetHashCode();
	}
}
