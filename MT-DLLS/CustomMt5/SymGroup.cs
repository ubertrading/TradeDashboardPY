using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace mtapi.mt5;

public class SymGroup : FromBufReader, IEqualityComparer<SymGroup>, IEqualityComparer
{
	private byte[] s0;

	public string GroupName;

	public int DeviationRate;

	public int RoundRate;

	private byte[] s110;

	public TradeMode TradeMode;

	public int SL;

	public int TP;

	public ExecutionType TradeType;

	public FillingFlags FillPolicy;

	public ExpirationFlags Expiration;

	public int OrderFlags;

	private byte[] s14C;

	private int s180;

	public int PriceTimeout;

	private byte[] s188;

	private int s1A8;

	public int RequoteTimeout;

	private int s1B0;

	private int s1B4;

	private int s1B8;

	public uint RequestLots;

	private int s1C4;

	private byte[] s1C8;

	private int s1E0;

	private byte[] s1E4;

	private int s264;

	private byte[] s268;

	public int tmp1;

	public ulong MinVolume;

	public ulong MaxVolume;

	public long VolumeStep;

	private long s300;

	private byte[] s308;

	internal int s340;

	public double InitialMargin;

	public double MaintenanceMargin;

	public double[] InitMarginRate;

	public double[] MntnMarginRate;

	internal double s3D4;

	public double HedgedMargin;

	internal double s3E4;

	private byte[] s3EC;

	public SwapType SwapType;

	public double SwapLong;

	public double SwapShort;

	public V3DaysSwap ThreeDaysSwap;

	private byte[] s42C;

	private int s44C;

	private int s450;

	private byte[] s454;

	public double[] SwapRates = new double[7] { 0.0, 1.0, 1.0, 3.0, 1.0, 1.0, 0.0 };

	internal static int Size = 1228;

	public double MinLots => (double)MinVolume / 100000000.0;

	public double MaxLots => (double)MaxVolume / 100000000.0;

	public double LotsStep => (double)VolumeStep / 100000000.0;

	internal override object ReadFromBuf(InBuf buf)
	{
		int currentIndex = buf.CurrentIndex;
		int num = buf.CurrentIndex + 1228;
		SymGroup symGroup = new SymGroup();
		buf.Bytes(8);
		symGroup.GroupName = FromBufReader.GetString(buf.Bytes(256));
		symGroup.DeviationRate = BitConverter.ToInt32(buf.Bytes(4), 0);
		symGroup.RoundRate = BitConverter.ToInt32(buf.Bytes(4), 0);
		buf.Bytes(32);
		symGroup.TradeMode = (TradeMode)BitConverter.ToInt32(buf.Bytes(4), 0);
		symGroup.SL = BitConverter.ToInt32(buf.Bytes(4), 0);
		symGroup.TP = BitConverter.ToInt32(buf.Bytes(4), 0);
		symGroup.TradeType = (ExecutionType)BitConverter.ToInt32(buf.Bytes(4), 0);
		symGroup.FillPolicy = (FillingFlags)BitConverter.ToInt32(buf.Bytes(4), 0);
		symGroup.Expiration = (ExpirationFlags)BitConverter.ToInt32(buf.Bytes(4), 0);
		symGroup.OrderFlags = BitConverter.ToInt32(buf.Bytes(4), 0);
		buf.Bytes(52);
		symGroup.s180 = BitConverter.ToInt32(buf.Bytes(4), 0);
		symGroup.PriceTimeout = BitConverter.ToInt32(buf.Bytes(4), 0);
		buf.Bytes(32);
		symGroup.s1A8 = BitConverter.ToInt32(buf.Bytes(4), 0);
		symGroup.RequoteTimeout = BitConverter.ToInt32(buf.Bytes(4), 0);
		symGroup.s1B0 = BitConverter.ToInt32(buf.Bytes(4), 0);
		symGroup.s1B4 = BitConverter.ToInt32(buf.Bytes(4), 0);
		symGroup.s1B8 = BitConverter.ToInt32(buf.Bytes(4), 0);
		symGroup.RequestLots = BitConverter.ToUInt32(buf.Bytes(4), 0);
		symGroup.s1C4 = BitConverter.ToInt32(buf.Bytes(4), 0);
		buf.Bytes(24);
		symGroup.s1E0 = BitConverter.ToInt32(buf.Bytes(4), 0);
		buf.Bytes(128);
		symGroup.s264 = BitConverter.ToInt32(buf.Bytes(4), 0);
		buf.Bytes(128);
		symGroup.tmp1 = BitConverter.ToInt32(buf.Bytes(4), 0);
		symGroup.MinVolume = BitConverter.ToUInt64(buf.Bytes(8), 0);
		symGroup.MaxVolume = BitConverter.ToUInt64(buf.Bytes(8), 0);
		symGroup.VolumeStep = BitConverter.ToInt64(buf.Bytes(8), 0);
		symGroup.s300 = BitConverter.ToInt64(buf.Bytes(8), 0);
		buf.Bytes(56);
		symGroup.s340 = BitConverter.ToInt32(buf.Bytes(4), 0);
		symGroup.InitialMargin = BitConverter.ToDouble(buf.Bytes(8), 0);
		symGroup.MaintenanceMargin = BitConverter.ToDouble(buf.Bytes(8), 0);
		symGroup.InitMarginRate = new double[8];
		for (int i = 0; i < 8; i++)
		{
			symGroup.InitMarginRate[i] = BitConverter.ToDouble(buf.Bytes(8), 0);
		}
		symGroup.MntnMarginRate = new double[8];
		for (int j = 0; j < 8; j++)
		{
			symGroup.MntnMarginRate[j] = BitConverter.ToDouble(buf.Bytes(8), 0);
		}
		symGroup.s3D4 = BitConverter.ToDouble(buf.Bytes(8), 0);
		symGroup.HedgedMargin = BitConverter.ToDouble(buf.Bytes(8), 0);
		symGroup.s3E4 = BitConverter.ToDouble(buf.Bytes(8), 0);
		buf.Bytes(40);
		symGroup.SwapType = (SwapType)BitConverter.ToInt32(buf.Bytes(4), 0);
		symGroup.SwapLong = BitConverter.ToDouble(buf.Bytes(8), 0);
		symGroup.SwapShort = BitConverter.ToDouble(buf.Bytes(8), 0);
		symGroup.ThreeDaysSwap = (V3DaysSwap)BitConverter.ToInt32(buf.Bytes(4), 0);
		buf.Bytes(32);
		symGroup.s44C = BitConverter.ToInt32(buf.Bytes(4), 0);
		symGroup.s450 = BitConverter.ToInt32(buf.Bytes(4), 0);
		for (int k = 0; k < 7; k++)
		{
			symGroup.SwapRates[k] = BitConverter.ToDouble(buf.Bytes(8), 0);
		}
		buf.Bytes(64);
		if (buf.CurrentIndex != num)
		{
			throw new Exception("Wrong reading from buffer(buf.CurrentIndex != endInd): " + buf.CurrentIndex + " != " + num);
		}
		return symGroup;
	}

	internal SymGroup Clone()
	{
		SymGroup symGroup = (SymGroup)MemberwiseClone();
		symGroup.InitMarginRate = (double[])InitMarginRate?.Clone();
		symGroup.MntnMarginRate = (double[])MntnMarginRate?.Clone();
		symGroup.SwapRates = (double[])SwapRates?.Clone();
		return symGroup;
	}

	public void CopyValues(SymGroup grp)
	{
		if (grp.DeviationRate != int.MaxValue)
		{
			DeviationRate = grp.DeviationRate;
		}
		if (grp.RoundRate != int.MaxValue)
		{
			RoundRate = grp.RoundRate;
		}
		if (grp.TradeMode != (TradeMode)(-1))
		{
			TradeMode = grp.TradeMode;
		}
		if (grp.SL != int.MaxValue)
		{
			SL = grp.SL;
		}
		if (grp.TP != int.MaxValue)
		{
			TP = grp.TP;
		}
		if (grp.TradeType != (ExecutionType)(-1))
		{
			TradeType = grp.TradeType;
		}
		if (grp.FillPolicy != (FillingFlags)(-1))
		{
			FillPolicy = grp.FillPolicy;
		}
		if (grp.Expiration != (ExpirationFlags)(-1))
		{
			Expiration = grp.Expiration;
		}
		if (grp.OrderFlags != -1)
		{
			OrderFlags = grp.OrderFlags;
		}
		if (grp.s180 != -1)
		{
			s180 = grp.s180;
		}
		if (grp.PriceTimeout != -1)
		{
			PriceTimeout = grp.PriceTimeout;
		}
		if (grp.s1A8 != -1)
		{
			s1A8 = grp.s1A8;
		}
		if (grp.RequoteTimeout != -1)
		{
			RequoteTimeout = grp.RequoteTimeout;
		}
		if (grp.s1B0 != -1)
		{
			s1B0 = grp.s1B0;
		}
		if (grp.s1B4 != -1)
		{
			s1B4 = grp.s1B4;
		}
		if (grp.RequestLots != uint.MaxValue)
		{
			RequestLots = grp.RequestLots;
		}
		if (grp.s1C4 != -1)
		{
			s1C4 = grp.s1C4;
		}
		if (grp.MinVolume != ulong.MaxValue)
		{
			MinVolume = grp.MinVolume;
		}
		if (grp.MaxVolume != ulong.MaxValue)
		{
			MaxVolume = grp.MaxVolume;
		}
		if (grp.VolumeStep != -1)
		{
			VolumeStep = grp.VolumeStep;
		}
		if (grp.s300 != -1)
		{
			s300 = grp.s300;
		}
		if (grp.s340 != -1)
		{
			s340 = grp.s340;
		}
		if (grp.InitialMargin != double.MaxValue)
		{
			InitialMargin = grp.InitialMargin;
		}
		if (grp.MaintenanceMargin != double.MaxValue)
		{
			MaintenanceMargin = grp.MaintenanceMargin;
		}
		if (grp.InitMarginRate[0] != double.MaxValue)
		{
			InitMarginRate[0] = grp.InitMarginRate[0];
		}
		if (grp.InitMarginRate[1] != double.MaxValue)
		{
			InitMarginRate[1] = grp.InitMarginRate[1];
		}
		if (grp.InitMarginRate[2] != double.MaxValue)
		{
			InitMarginRate[2] = grp.InitMarginRate[2];
		}
		if (grp.InitMarginRate[3] != double.MaxValue)
		{
			InitMarginRate[3] = grp.InitMarginRate[3];
		}
		if (grp.InitMarginRate[4] != double.MaxValue)
		{
			InitMarginRate[4] = grp.InitMarginRate[4];
		}
		if (grp.InitMarginRate[5] != double.MaxValue)
		{
			InitMarginRate[5] = grp.InitMarginRate[5];
		}
		if (grp.InitMarginRate[6] != double.MaxValue)
		{
			InitMarginRate[6] = grp.InitMarginRate[6];
		}
		if (grp.InitMarginRate[7] != double.MaxValue)
		{
			InitMarginRate[7] = grp.InitMarginRate[7];
		}
		if (grp.MntnMarginRate[0] != double.MaxValue)
		{
			MntnMarginRate[0] = grp.MntnMarginRate[0];
		}
		if (grp.MntnMarginRate[1] != double.MaxValue)
		{
			MntnMarginRate[1] = grp.MntnMarginRate[1];
		}
		if (grp.MntnMarginRate[2] != double.MaxValue)
		{
			MntnMarginRate[2] = grp.MntnMarginRate[2];
		}
		if (grp.MntnMarginRate[3] != double.MaxValue)
		{
			MntnMarginRate[3] = grp.MntnMarginRate[3];
		}
		if (grp.MntnMarginRate[4] != double.MaxValue)
		{
			MntnMarginRate[4] = grp.MntnMarginRate[4];
		}
		if (grp.MntnMarginRate[5] != double.MaxValue)
		{
			MntnMarginRate[5] = grp.MntnMarginRate[5];
		}
		if (grp.MntnMarginRate[6] != double.MaxValue)
		{
			MntnMarginRate[6] = grp.MntnMarginRate[6];
		}
		if (grp.MntnMarginRate[7] != double.MaxValue)
		{
			MntnMarginRate[7] = grp.MntnMarginRate[7];
		}
		if (grp.s3D4 != double.MaxValue)
		{
			s3D4 = grp.s3D4;
		}
		if (grp.HedgedMargin != double.MaxValue)
		{
			HedgedMargin = grp.HedgedMargin;
		}
		if (grp.s3E4 != double.MaxValue)
		{
			s3E4 = grp.s3E4;
		}
		if (grp.SwapType != (SwapType)(-1))
		{
			SwapType = grp.SwapType;
		}
		if (grp.SwapLong != double.MaxValue)
		{
			SwapLong = grp.SwapLong;
		}
		if (grp.SwapShort != double.MaxValue)
		{
			SwapShort = grp.SwapShort;
		}
		if (grp.ThreeDaysSwap != (V3DaysSwap)2147483647)
		{
			ThreeDaysSwap = grp.ThreeDaysSwap;
		}
		for (int i = 0; i < 7; i++)
		{
			if (grp.SwapRates[i] != double.MaxValue)
			{
				SwapRates[i] = grp.SwapRates[i];
			}
		}
		s44C = grp.s44C;
		s450 = grp.s450;
	}

	public static bool AreEqual(SymGroup sg1, SymGroup sg2)
	{
		return sg1.GroupName == sg2.GroupName && sg1.DeviationRate == sg2.DeviationRate && sg1.RoundRate == sg2.RoundRate && sg1.TradeMode == sg2.TradeMode && sg1.SL == sg2.SL && sg1.TP == sg2.TP && sg1.TradeType == sg2.TradeType && sg1.FillPolicy == sg2.FillPolicy && sg1.Expiration == sg2.Expiration && sg1.OrderFlags == sg2.OrderFlags && sg1.PriceTimeout == sg2.PriceTimeout && sg1.RequoteTimeout == sg2.RequoteTimeout && sg1.RequestLots == sg2.RequestLots && sg1.tmp1 == sg2.tmp1 && Math.Abs(sg1.MinLots - sg2.MinLots) < 1E-08 && Math.Abs(sg1.MaxLots - sg2.MaxLots) < 1E-08 && Math.Abs(sg1.LotsStep - sg2.LotsStep) < 1E-08 && sg1.MinVolume == sg2.MinVolume && sg1.MaxVolume == sg2.MaxVolume && sg1.VolumeStep == sg2.VolumeStep && sg1.InitialMargin == sg2.InitialMargin && sg1.MaintenanceMargin == sg2.MaintenanceMargin && Math.Abs(sg1.HedgedMargin - sg2.HedgedMargin) < 1E-08 && sg1.SwapType == sg2.SwapType && Math.Abs(sg1.SwapLong - sg2.SwapLong) < 1E-08 && Math.Abs(sg1.SwapShort - sg2.SwapShort) < 1E-08 && sg1.ThreeDaysSwap == sg2.ThreeDaysSwap && AreDoublesEqual(sg1.InitMarginRate, sg2.InitMarginRate) && AreDoublesEqual(sg1.MntnMarginRate, sg2.MntnMarginRate) && AreDoublesEqual(sg1.SwapRates, sg2.SwapRates);
	}

	private static bool AreDoublesEqual(double[] arr1, double[] arr2)
	{
		if (arr1 == null || arr2 == null)
		{
			return arr1 == arr2;
		}
		if (arr1.Length != arr2.Length)
		{
			return false;
		}
		for (int i = 0; i < arr1.Length; i++)
		{
			if (Math.Abs(arr1[i] - arr2[i]) >= 1E-08)
			{
				return false;
			}
		}
		return true;
	}

	private static bool AreBytesEqual(byte[] arr1, byte[] arr2)
	{
		if (arr1 == null || arr2 == null)
		{
			return arr1 == arr2;
		}
		return arr1.SequenceEqual(arr2);
	}

	public new bool Equals(object x, object y)
	{
		return AreEqual((SymGroup)x, (SymGroup)y);
	}

	public int GetHashCode(object obj)
	{
		return obj.GetHashCode();
	}

	public bool Equals(SymGroup x, SymGroup y)
	{
		return AreEqual(x, y);
	}

	public int GetHashCode(SymGroup obj)
	{
		return obj.GetHashCode();
	}
}
