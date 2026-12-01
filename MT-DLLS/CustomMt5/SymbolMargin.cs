using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace mtapi.mt5.Internal;

internal class SymbolMargin
{
	private MT5API Api;

	private string Symbol;

	private HedStatInfo[] m_Deal = new HedStatInfo[2];

	private HedStatInfo[] m_Order = new HedStatInfo[8];

	private double[] m_dMntnMarginRate;

	private double[] m_dInitMarginRate;

	private double m_dInitialMargin;

	private double m_dMaintenanceMargin;

	private TradesInfo m_pTradesInfo = new TradesInfo();

	private double m_dContractSize;

	private double s160;

	private double s1E8;

	private double s1F0;

	private int sE8;

	private int sEC;

	private int sF0;

	private int sF4;

	private CalculationMode m_CalcMode;

	private double m_dTickSize;

	private double m_dTickValue;

	private double m_dFaceValue;

	private double m_dTradeMargin;

	private string m_sProfitCurrency;

	private SymbolInfo m_SymInfo;

	private string m_sCurrency;

	private int s148;

	private string m_sMarginCurrency;

	internal static readonly ConcurrentDictionary<string, byte> WarnedRules = new ConcurrentDictionary<string, byte>();

	internal readonly FloatingLeverageRule LeverageRule;

	internal bool LeverageFailed;

	internal readonly ulong[] LegVolume = new ulong[3];

	internal readonly double[] LegMargin = new double[3];

	internal readonly double[] LegNotional = new double[3];

	private readonly double[] LegPrice = new double[3];

	private readonly double[] LegRate = new double[3];

	private ulong m_lDealVolume;

	private ulong m_lMinDealVolume;

	private ulong m_lOrderVolume;

	private double m_dDealMargin;

	private static readonly double[] DegreeP = new double[12]
	{
		1.0, 10.0, 100.0, 1000.0, 10000.0, 100000.0, 1000000.0, 10000000.0, 100000000.0, 1000000000.0,
		10000000000.0, 100000000000.0
	};

	internal bool IsGroupLeverage => LeverageRule != null && !LeverageFailed && (LeverageRule.Mode == 0 || LeverageRule.Mode == 2);

	private string NotionalCurrency
	{
		get
		{
			string text = ((m_CalcMode == CalculationMode.Forex || m_CalcMode == CalculationMode.CalcMode5) ? m_SymInfo.BaseCurrency : m_SymInfo.ProfitCurrency);
			return string.IsNullOrEmpty(text) ? m_sMarginCurrency : text;
		}
	}

	private int ExBndDigits => (sE8 != 0 || !SpecificCurrency.Is(m_SymInfo.BaseCurrency)) ? sE8 : SpecificCurrency.Digits(m_SymInfo.BaseCurrency);

	private int ExBndProfitDigits => (sEC != 0 || !SpecificCurrency.Is(m_SymInfo.ProfitCurrency)) ? sEC : SpecificCurrency.Digits(m_SymInfo.ProfitCurrency);

	private string RateCurrency => (m_sProfitCurrency == "USC") ? "USD" : ((m_sProfitCurrency == "EUC") ? "EUR" : m_sProfitCurrency);

	public SymbolMargin(MT5API api, string symbol, int digits)
	{
		Api = api;
		Symbol = symbol;
		SymGroup group = api.Symbols.GetGroup(symbol);
		SymbolInfo info = api.Symbols.GetInfo(symbol);
		m_dContractSize = info.ContractSize;
		m_dInitMarginRate = group.InitMarginRate;
		m_dMntnMarginRate = group.MntnMarginRate;
		m_dInitialMargin = group.InitialMargin;
		m_dMaintenanceMargin = group.MaintenanceMargin;
		s160 = group.HedgedMargin;
		s1E8 = group.s3D4;
		s1F0 = group.s3E4;
		sE8 = info.s468;
		sEC = info.Precision;
		sF0 = group.DeviationRate;
		sF4 = group.RoundRate;
		m_CalcMode = info.CalcMode;
		m_dTickSize = info.TickSize;
		m_dTickValue = info.TickValue;
		m_dFaceValue = info.FaceValue;
		m_Deal[0] = new HedStatInfo();
		m_Deal[1] = new HedStatInfo();
		for (int i = 0; i < 8; i++)
		{
			m_Order[i] = new HedStatInfo();
		}
		m_pTradesInfo.m_nLeverage = api.Account.Leverage;
		m_sProfitCurrency = api.Symbols.Base.Currency;
		m_SymInfo = info;
		m_sCurrency = symbol;
		s148 = group.s340;
		m_sMarginCurrency = info.MarginCurrency;
		m_pTradesInfo.m_nDigits = digits;
		FloatingLeverageRule floatingLeverageRule = api.Symbols.FloatingLeverage?.Find(symbol, group.GroupName);
		if (floatingLeverageRule != null && floatingLeverageRule.Tiers.Length != 0)
		{
			if (floatingLeverageRule.Mode >= 0 && floatingLeverageRule.Mode <= 3)
			{
				LeverageRule = floatingLeverageRule;
			}
			else if (WarnedRules.TryAdd(floatingLeverageRule.Name + "|" + symbol, 0))
			{
				api.Log?.warn("Floating leverage rule '" + floatingLeverageRule.Name + "' has unknown mode " + floatingLeverageRule.Mode + ", plain margin used for " + symbol);
			}
		}
	}

	public bool AcceptDeal(DealInternal deal)
	{
		if (deal.Type == DealType.DealBuy)
		{
			m_Deal[0].m_lVolume += deal.Volume;
			m_Deal[0].m_dLots += ULL2DBL(deal.Volume) * deal.OpenPrice;
			m_Deal[0].m_dVolume += ULL2DBL(deal.Volume) * deal.VolumeRate;
			m_Deal[0].m_dPrice = deal.Price;
			m_Deal[0].m_dMarginRate = ((m_dMntnMarginRate[0] != 0.0) ? m_dMntnMarginRate[0] : m_dInitMarginRate[0]);
			return true;
		}
		if (deal.Type == DealType.DealSell)
		{
			m_Deal[1].m_lVolume += deal.Volume;
			m_Deal[1].m_dLots += ULL2DBL(deal.Volume) * deal.OpenPrice;
			m_Deal[1].m_dVolume += ULL2DBL(deal.Volume) * deal.VolumeRate;
			m_Deal[1].m_dPrice = deal.Price;
			m_Deal[1].m_dMarginRate = ((m_dMntnMarginRate[1] != 0.0) ? m_dMntnMarginRate[1] : m_dInitMarginRate[1]);
			return true;
		}
		return false;
	}

	public async Task<bool> AcceptOrder(OrderInternal order, bool bOrder)
	{
		if (m_CalcMode == CalculationMode.Collateral)
		{
			return false;
		}
		OrderType type = order.Type;
		if (order.IsAssociativeDealOrder() || type == OrderType.CloseBy)
		{
			return true;
		}
		if (bOrder)
		{
			if (order.s1C8 == 1 && (order.IsLimitOrder() || order.IsStopOrder()))
			{
				type = ((!order.IsBuyOrder()) ? OrderType.Sell : OrderType.Buy);
			}
			else if (order.s1C8 == 2 && order.IsStopLimitOrder())
			{
				type = (order.IsBuyOrder() ? OrderType.BuyLimit : OrderType.SellLimit);
			}
		}
		double mr = GetMarginRate(type, init: true, m_sCurrency);
		if (mr <= 0.0)
		{
			return true;
		}
		double price = order.OpenPrice;
		if (price == 0.0 && (type == OrderType.Buy || type == OrderType.Sell))
		{
			price = order.Price;
		}
		if (type == OrderType.BuyStopLimit || type == OrderType.SellStopLimit)
		{
			price = order.StopLimitPrice;
		}
		double profitRate;
		if (type == OrderType.Buy || type == OrderType.BuyStop || type == OrderType.BuyLimit || type == OrderType.BuyStopLimit)
		{
			profitRate = order.ProfitRate;
			if (profitRate == 0.0)
			{
				profitRate = await GetAskProfitRate(m_sMarginCurrency, RateCurrency, price);
			}
			if (profitRate <= 0.0)
			{
				return true;
			}
		}
		else
		{
			if (type != OrderType.Sell && type != OrderType.SellStop && type != OrderType.SellLimit && type != OrderType.SellStopLimit)
			{
				return false;
			}
			profitRate = order.ProfitRate;
			if (profitRate == 0.0)
			{
				profitRate = await GetBidProfitRate(m_sMarginCurrency, RateCurrency, price);
			}
			if (profitRate <= 0.0)
			{
				return true;
			}
		}
		m_Order[(int)type].m_lVolume += order.RequestVolume;
		m_Order[(int)type].m_dLots += ULL2DBL(order.RequestVolume) * price;
		m_Order[(int)type].m_dVolume += ULL2DBL(order.RequestVolume) * profitRate;
		m_Order[(int)type].m_dMarginRate = mr;
		return true;
	}

	public async Task<double> GetTradeMargin()
	{
		TradesInfo trdInfo = m_pTradesInfo;
		m_dTradeMargin = 0.0;
		if (m_Deal[0].m_lVolume != 0)
		{
			double vr = 1.0 / ULL2DBL(m_Deal[0].m_lVolume);
			m_Deal[0].m_dLots *= vr;
			m_Deal[0].m_dVolume *= vr;
		}
		if (m_Deal[1].m_lVolume != 0)
		{
			double vr2 = 1.0 / ULL2DBL(m_Deal[1].m_lVolume);
			m_Deal[1].m_dLots *= vr2;
			m_Deal[1].m_dVolume *= vr2;
		}
		if (m_CalcMode == CalculationMode.Collateral)
		{
			if (m_Deal[0].m_lVolume != 0)
			{
				double profit2 = await GetAskProfitRate(m_SymInfo.ProfitCurrency, RateCurrency);
				double price2 = m_Deal[0].m_dPrice;
				if (price2 == 0.0)
				{
					price2 = await GetBid(m_sCurrency);
				}
				double volume2 = AsLots(m_Deal[0].m_lVolume, m_dContractSize);
				double margin2 = Math.Round(Math.Round(volume2 * price2, m_SymInfo.Digits) * profit2 * s1E8, m_SymInfo.Digits);
				trdInfo.m_dAssets = RoundAdd(trdInfo.m_dAssets, margin2, m_SymInfo.Digits);
				trdInfo.m_dCollateral = RoundAdd(trdInfo.m_dCollateral, margin2, m_SymInfo.Digits);
			}
			if (m_Deal[1].m_lVolume != 0)
			{
				double profit = await GetBidProfitRate(m_SymInfo.ProfitCurrency, RateCurrency);
				double price = m_Deal[1].m_dPrice;
				if (price == 0.0)
				{
					price = await GetAsk(m_sCurrency);
				}
				double volume = AsLots(m_Deal[1].m_lVolume, m_dContractSize);
				double margin = 0.0 - Math.Round(Math.Round(volume * price, m_SymInfo.Digits) * profit, m_SymInfo.Digits);
				trdInfo.m_dLiabilities = RoundAdd(trdInfo.m_dLiabilities, margin, m_SymInfo.Digits);
				trdInfo.m_dCollateral = RoundAdd(trdInfo.m_dCollateral, margin, m_SymInfo.Digits);
			}
			return m_dTradeMargin;
		}
		if (LeverageRule != null)
		{
			double plain = (m_dTradeMargin = CalcMarginLegs());
			try
			{
				if (LeverageRule.Mode == 1)
				{
					m_dTradeMargin = GetPerSymbolMargin(LeverageRule, notional: false);
				}
				else if (LeverageRule.Mode == 2 || LeverageRule.Mode == 3)
				{
					await CalcLegNotionals(LeverageRule);
					if (LeverageRule.Mode == 3)
					{
						m_dTradeMargin = GetPerSymbolMargin(LeverageRule, notional: true);
					}
				}
			}
			catch (Exception ex2)
			{
				Exception ex = ex2;
				LeverageFailed = true;
				m_dTradeMargin = plain;
				if (WarnedRules.TryAdd(LeverageRule.Name + "|" + Symbol, 0))
				{
					Api.Log?.warn("Floating leverage rule '" + LeverageRule.Name + "' not applied to " + Symbol + ": " + ex.Message);
				}
			}
			trdInfo.m_dMargin = RoundAdd(trdInfo.m_dMargin, m_dTradeMargin, m_SymInfo.Digits);
			return m_dTradeMargin;
		}
		double buyMargin2 = 0.0;
		double sellMargin2 = 0.0;
		if (((uint)s148 & 4u) != 0)
		{
			for (int i = 0; i < 8; i++)
			{
				HedStatInfo stat = m_Order[i];
				if (stat.m_lVolume != 0)
				{
					double vr3 = 1.0 / ULL2DBL(stat.m_lVolume);
					stat.m_dLots *= vr3;
					stat.m_dVolume *= vr3;
					if (i == 0 || i == 4 || i == 2 || i == 6)
					{
						buyMargin2 += CalcHedMargin(m_pTradesInfo, stat.m_lVolume, bInitialMargin: true, bPrice: false, stat.m_dLots) * stat.m_dVolume * stat.m_dMarginRate;
					}
					if (i == 1 || i == 5 || i == 3 || i == 7)
					{
						sellMargin2 += CalcHedMargin(m_pTradesInfo, stat.m_lVolume, bInitialMargin: true, bPrice: false, stat.m_dLots) * stat.m_dVolume * stat.m_dMarginRate;
					}
				}
			}
			double buyDealMargin = 0.0;
			if (m_Deal[0].m_lVolume != 0)
			{
				buyDealMargin = CalcHedMargin(m_pTradesInfo, m_Deal[0].m_lVolume, bInitialMargin: false, bPrice: false, m_Deal[0].m_dLots) * m_Deal[0].m_dVolume * m_Deal[0].m_dMarginRate;
			}
			double sellDealMargin = 0.0;
			if (m_Deal[1].m_lVolume != 0)
			{
				sellDealMargin = CalcHedMargin(m_pTradesInfo, m_Deal[1].m_lVolume, bInitialMargin: false, bPrice: false, m_Deal[1].m_dLots) * m_Deal[1].m_dVolume * m_Deal[1].m_dMarginRate;
			}
			buyMargin2 += buyDealMargin;
			sellMargin2 += sellDealMargin;
			m_dTradeMargin = Math.Max(buyMargin2, sellMargin2);
		}
		else
		{
			double dealMargin = CalculateDealMargin();
			for (int j = 0; j < 8; j++)
			{
				HedStatInfo stat2 = m_Order[j];
				if (stat2.m_lVolume != 0)
				{
					double vr5 = 1.0 / ULL2DBL(stat2.m_lVolume);
					stat2.m_dLots *= vr5;
					stat2.m_dVolume *= vr5;
					if (j == 4 || j == 2 || j == 6)
					{
						buyMargin2 += CalcHedMargin(m_pTradesInfo, stat2.m_lVolume, bInitialMargin: true, bPrice: false, stat2.m_dLots) * stat2.m_dVolume * stat2.m_dMarginRate;
					}
					if (j == 5 || j == 3 || j == 7)
					{
						sellMargin2 += CalcHedMargin(m_pTradesInfo, stat2.m_lVolume, bInitialMargin: true, bPrice: false, stat2.m_dLots) * stat2.m_dVolume * stat2.m_dMarginRate;
					}
				}
			}
			if (m_Order[0].m_lVolume != 0)
			{
				if (m_Deal[0].m_dMarginRate == 0.0)
				{
					m_Deal[0].m_dMarginRate = m_Order[0].m_dMarginRate;
				}
				double vr6 = 1.0 / ULL2DBL(m_Order[0].m_lVolume + m_Deal[0].m_lVolume);
				double orderAmount4 = ULL2DBL(m_Order[0].m_lVolume) * m_Order[0].m_dLots;
				double dealAmount4 = ULL2DBL(m_Deal[0].m_lVolume) * m_Deal[0].m_dLots;
				m_Deal[0].m_dLots = (orderAmount4 + dealAmount4) * vr6;
				orderAmount4 = ULL2DBL(m_Order[0].m_lVolume) * m_Order[0].m_dVolume;
				dealAmount4 = ULL2DBL(m_Deal[0].m_lVolume) * m_Deal[0].m_dVolume;
				m_Deal[0].m_dVolume = (orderAmount4 + dealAmount4) * vr6;
				m_Deal[0].m_lVolume += m_Order[0].m_lVolume;
				m_Deal[0].m_lOrderVolume = m_Order[0].m_lVolume;
			}
			if (m_Order[1].m_lVolume != 0)
			{
				if (m_Deal[1].m_dMarginRate == 0.0)
				{
					m_Deal[1].m_dMarginRate = m_Order[1].m_dMarginRate;
				}
				double vr4 = 1.0 / ULL2DBL(m_Order[1].m_lVolume + m_Deal[1].m_lVolume);
				double orderAmount2 = ULL2DBL(m_Order[1].m_lVolume) * m_Order[1].m_dLots;
				double dealAmount2 = ULL2DBL(m_Deal[1].m_lVolume) * m_Deal[1].m_dLots;
				m_Deal[1].m_dLots = (orderAmount2 + dealAmount2) * vr4;
				orderAmount2 = ULL2DBL(m_Order[1].m_lVolume) * m_Order[1].m_dVolume;
				dealAmount2 = ULL2DBL(m_Deal[1].m_lVolume) * m_Deal[1].m_dVolume;
				m_Deal[1].m_dVolume = (orderAmount2 + dealAmount2) * vr4;
				m_Deal[1].m_lVolume += m_Order[1].m_lVolume;
				m_Deal[1].m_lOrderVolume = m_Order[1].m_lVolume;
			}
			double margin3 = dealMargin;
			if (m_Order[0].m_lVolume != 0L || m_Order[1].m_lVolume != 0)
			{
				dealMargin = CalculateDealMargin();
				margin3 = Math.Max(margin3, dealMargin);
			}
			m_dTradeMargin = margin3 + buyMargin2 + sellMargin2;
		}
		trdInfo.m_dMargin = RoundAdd(trdInfo.m_dMargin, m_dTradeMargin, m_SymInfo.Digits);
		return m_dTradeMargin;
	}

	private double CalcDealMarginLegs()
	{
		m_lDealVolume = 0uL;
		m_lMinDealVolume = 0uL;
		m_lOrderVolume = 0uL;
		m_dDealMargin = 0.0;
		double num = 0.0;
		for (int i = 0; i < 2; i++)
		{
			HedStatInfo hedStatInfo = m_Deal[i];
			HedStatInfo hedStatInfo2 = m_Deal[1 - i];
			if (hedStatInfo.m_lVolume > hedStatInfo2.m_lVolume)
			{
				m_lDealVolume = hedStatInfo.m_lVolume - hedStatInfo2.m_lVolume;
				m_lOrderVolume = hedStatInfo.m_lOrderVolume;
				double num2;
				if (m_lOrderVolume != 0)
				{
					m_dDealMargin = CalcHedMargin(m_pTradesInfo, m_lOrderVolume, bInitialMargin: true, bPrice: false, hedStatInfo.m_dLots);
					num2 = ((m_lDealVolume > m_lOrderVolume) ? (m_dDealMargin + CalcHedMargin(m_pTradesInfo, m_lDealVolume - m_lOrderVolume, bInitialMargin: false, bPrice: false, hedStatInfo.m_dLots)) : m_dDealMargin);
				}
				else
				{
					num2 = CalcHedMargin(m_pTradesInfo, m_lDealVolume, bInitialMargin: false, bPrice: false, hedStatInfo.m_dLots);
				}
				num = num2 * hedStatInfo.m_dVolume * hedStatInfo.m_dMarginRate;
				m_dDealMargin *= hedStatInfo.m_dVolume * hedStatInfo.m_dMarginRate;
			}
		}
		m_lMinDealVolume = Math.Min(m_Deal[0].m_lVolume, m_Deal[1].m_lVolume);
		if (m_lMinDealVolume == 0)
		{
			return num;
		}
		double num3 = ULL2DBL(m_Deal[0].m_lVolume + m_Deal[1].m_lVolume);
		double num4 = ULL2DBL(m_Deal[0].m_lVolume);
		double num5 = ULL2DBL(m_Deal[1].m_lVolume);
		double lots = (num4 * m_Deal[0].m_dLots + num5 * m_Deal[1].m_dLots) / num3;
		double num6 = (num4 * m_Deal[0].m_dVolume + num5 * m_Deal[1].m_dVolume) / num3;
		double num7 = (m_Deal[0].m_dMarginRate + m_Deal[1].m_dMarginRate) * 0.5;
		return num + CalcHedMargin(m_pTradesInfo, m_lMinDealVolume, bInitialMargin: false, bPrice: true, lots) * num6 * num7;
	}

	private double CalcMarginLegs()
	{
		Array.Clear(LegVolume, 0, 3);
		Array.Clear(LegMargin, 0, 3);
		Array.Clear(LegNotional, 0, 3);
		bool flag = (s148 & 4) != 0;
		double num = 0.0;
		double num2 = 0.0;
		for (int i = 0; i < 8; i++)
		{
			HedStatInfo hedStatInfo = m_Order[i];
			if (hedStatInfo.m_lVolume == 0)
			{
				continue;
			}
			double num3 = 1.0 / ULL2DBL(hedStatInfo.m_lVolume);
			hedStatInfo.m_dLots *= num3;
			hedStatInfo.m_dVolume *= num3;
			if (flag || (i != 0 && i != 1))
			{
				double num4 = CalcHedMargin(m_pTradesInfo, hedStatInfo.m_lVolume, bInitialMargin: true, bPrice: false, hedStatInfo.m_dLots) * hedStatInfo.m_dVolume * hedStatInfo.m_dMarginRate;
				if (i % 2 == 0)
				{
					num += num4;
				}
				else
				{
					num2 += num4;
				}
			}
		}
		if (flag)
		{
			double[] array = new double[2];
			double[] array2 = new double[2];
			for (int j = 0; j < 2; j++)
			{
				HedStatInfo hedStatInfo2 = m_Deal[j];
				if (hedStatInfo2.m_lVolume != 0)
				{
					ulong lOrderVolume = hedStatInfo2.m_lOrderVolume;
					double num5;
					if (lOrderVolume != 0)
					{
						array2[j] = CalcHedMargin(m_pTradesInfo, lOrderVolume, bInitialMargin: true, bPrice: false, hedStatInfo2.m_dLots);
						num5 = ((hedStatInfo2.m_lVolume > lOrderVolume) ? (array2[j] + CalcHedMargin(m_pTradesInfo, hedStatInfo2.m_lVolume - lOrderVolume, bInitialMargin: false, bPrice: false, hedStatInfo2.m_dLots)) : array2[j]);
					}
					else
					{
						num5 = CalcHedMargin(m_pTradesInfo, hedStatInfo2.m_lVolume, bInitialMargin: false, bPrice: false, hedStatInfo2.m_dLots);
					}
					array[j] = num5 * hedStatInfo2.m_dVolume * hedStatInfo2.m_dMarginRate;
					array2[j] *= hedStatInfo2.m_dVolume * hedStatInfo2.m_dMarginRate;
				}
			}
			double num6 = num + array[0];
			double num7 = num2 + array[1];
			int num8 = ((!(num6 >= num7)) ? 1 : 0);
			ulong num9 = Math.Min(m_Deal[num8].m_lOrderVolume, m_Deal[num8].m_lVolume);
			LegVolume[0] = m_Deal[num8].m_lVolume - num9;
			LegVolume[1] = num9;
			LegMargin[0] = array[num8] - array2[num8];
			LegMargin[1] = array2[num8];
			LegPrice[0] = (LegPrice[1] = m_Deal[num8].m_dLots);
			LegRate[0] = (LegRate[1] = m_Deal[num8].m_dVolume);
			LegMargin[2] = ((num8 == 0) ? num : num2);
			if (LegMargin[2] != 0.0)
			{
				SetPendingLeg(num8);
			}
			return Math.Max(num6, num7);
		}
		double num10 = CalcDealMarginLegs();
		for (int k = 0; k < 2; k++)
		{
			HedStatInfo hedStatInfo3 = m_Order[k];
			HedStatInfo hedStatInfo4 = m_Deal[k];
			if (hedStatInfo3.m_lVolume != 0)
			{
				if (hedStatInfo4.m_dMarginRate == 0.0)
				{
					hedStatInfo4.m_dMarginRate = hedStatInfo3.m_dMarginRate;
				}
				double num11 = ULL2DBL(hedStatInfo3.m_lVolume + hedStatInfo4.m_lVolume);
				hedStatInfo4.m_dLots = (ULL2DBL(hedStatInfo3.m_lVolume) * hedStatInfo3.m_dLots + ULL2DBL(hedStatInfo4.m_lVolume) * hedStatInfo4.m_dLots) / num11;
				hedStatInfo4.m_dVolume = (ULL2DBL(hedStatInfo3.m_lVolume) * hedStatInfo3.m_dVolume + ULL2DBL(hedStatInfo4.m_lVolume) * hedStatInfo4.m_dVolume) / num11;
				hedStatInfo4.m_lVolume += hedStatInfo3.m_lVolume;
				hedStatInfo4.m_lOrderVolume = hedStatInfo3.m_lVolume;
			}
		}
		if (m_Order[0].m_lVolume != 0L || m_Order[1].m_lVolume != 0)
		{
			num10 = Math.Max(CalcDealMarginLegs(), num10);
		}
		ulong num12 = ((m_lMinDealVolume != 0L && s160 > 0.0) ? ((ulong)(ULL2DBL(m_lMinDealVolume) * m_dContractSize / s160)) : 0);
		LegVolume[0] = ((m_lDealVolume > m_lOrderVolume) ? (m_lDealVolume - m_lOrderVolume) : 0) + num12;
		LegVolume[1] = m_lOrderVolume;
		LegMargin[0] = num10 - m_dDealMargin;
		LegMargin[1] = m_dDealMargin;
		double num13 = ULL2DBL(m_Deal[0].m_lVolume + m_Deal[1].m_lVolume);
		if (num13 != 0.0)
		{
			LegPrice[0] = (LegPrice[1] = (ULL2DBL(m_Deal[0].m_lVolume) * m_Deal[0].m_dLots + ULL2DBL(m_Deal[1].m_lVolume) * m_Deal[1].m_dLots) / num13);
			LegRate[0] = (LegRate[1] = (ULL2DBL(m_Deal[0].m_lVolume) * m_Deal[0].m_dVolume + ULL2DBL(m_Deal[1].m_lVolume) * m_Deal[1].m_dVolume) / num13);
		}
		LegMargin[2] = num + num2;
		if (LegMargin[2] != 0.0)
		{
			SetPendingLeg(-1);
		}
		return num10 + num + num2;
	}

	private void SetPendingLeg(int side)
	{
		double num = 0.0;
		double num2 = 0.0;
		ulong num3 = 0uL;
		for (int i = 0; i < 8; i++)
		{
			if (side < 0 || i % 2 == side)
			{
				HedStatInfo hedStatInfo = m_Order[i];
				num3 += hedStatInfo.m_lVolume;
				num += ULL2DBL(hedStatInfo.m_lVolume) * hedStatInfo.m_dLots;
				num2 += ULL2DBL(hedStatInfo.m_lVolume) * hedStatInfo.m_dVolume;
			}
		}
		LegVolume[2] = num3;
		if (num3 != 0)
		{
			LegPrice[2] = num / ULL2DBL(num3);
			LegRate[2] = num2 / ULL2DBL(num3);
		}
	}

	private double GetPerSymbolMargin(FloatingLeverageRule rule, bool notional)
	{
		int nDigits = m_pTradesInfo.m_nDigits;
		double num = 0.0;
		int index = 0;
		for (int i = 0; i < 3; i++)
		{
			double num2 = (notional ? LegNotional[i] : ((LegVolume[i] != 0L) ? AsAmounts(LegVolume[i]) : 0.0));
			if (num2 != 0.0 && LegMargin[i] != 0.0)
			{
				num = Round(num + LeverageMarginPerSymbol(rule, ref index, num2, LegMargin[i], i != 0, nDigits), nDigits);
			}
		}
		return num;
	}

	private async Task CalcLegNotionals(FloatingLeverageRule rule)
	{
		string account = Api.Symbols.Base?.Currency;
		string target = (string.IsNullOrEmpty(rule.Currency) ? account : rule.Currency);
		string from = NotionalCurrency;
		for (int leg = 0; leg < 3; leg++)
		{
			if (LegVolume[leg] != 0L && LegMargin[leg] != 0.0)
			{
				double rate = ((from == target) ? 1.0 : ((!(from == m_sMarginCurrency) || !(target == account)) ? (await GetConversionRate(from, target)) : LegRate[leg]));
				double[] legNotional = LegNotional;
				int num = leg;
				legNotional[num] = Round(await TradeVolume(LegVolume[leg], LegPrice[leg]) * rate, rule.MarginDigits);
			}
		}
	}

	private async Task<double> TradeVolume(ulong volume, double price)
	{
		double lots = AsLots(volume, m_dContractSize);
		switch (m_CalcMode)
		{
		case CalculationMode.Forex:
		case CalculationMode.CalcMode5:
			return lots;
		case CalculationMode.Futures:
		case CalculationMode.ExchangeFutures:
		case CalculationMode.FORTSFutures:
			return (m_dTickSize != 0.0 && m_dTickValue != 0.0) ? Round(price * AsAmounts(volume) * m_dTickValue / m_dTickSize, ExBndDigits) : 0.0;
		case CalculationMode.CFD:
		case CalculationMode.CFDIndex:
		case CalculationMode.CFDLeverage:
		case CalculationMode.ExchangeStocks:
		case CalculationMode.ExchangeOption:
		case CalculationMode.ExchangeMarginOption:
		case CalculationMode.Collateral:
			return Round(lots * price, ExBndProfitDigits);
		case CalculationMode.ExchangeBounds:
		{
			double bond = Round(lots * price * m_dFaceValue / 100.0, ExBndDigits);
			string baseCurrency = (string.IsNullOrEmpty(m_SymInfo.BaseCurrency) ? m_sMarginCurrency : m_SymInfo.BaseCurrency);
			return Round(Round(bond * await GetConversionRate(baseCurrency, m_SymInfo.ProfitCurrency), ExBndProfitDigits) + Round(lots * m_SymInfo.AccruedInterest, ExBndProfitDigits), ExBndProfitDigits);
		}
		default:
			return 0.0;
		}
	}

	internal static double Round(double value, int digits)
	{
		if (double.IsNaN(value) || double.IsInfinity(value) || Math.Abs(value) >= 9.2E+18)
		{
			return value;
		}
		double num = Math.Truncate(value);
		digits = Math.Max(0, Math.Min(digits, 11));
		long num2 = (long)((value - num) * DegreeP[digits] + ((value > 0.0) ? 0.5 : (-0.5)));
		return num + (double)num2 / DegreeP[digits];
	}

	private static double TierRate(FloatingLeverageTier tier, bool initial)
	{
		return initial ? tier.InitialRate : tier.MaintenanceRate;
	}

	internal static double LeverageMarginPerSymbol(FloatingLeverageRule rule, ref int index, double amounts, double lvrMargin, bool initial, int digits)
	{
		double num = 0.0;
		double num2 = amounts;
		double num3 = 0.0;
		while (index < rule.Tiers.Length)
		{
			FloatingLeverageTier floatingLeverageTier = rule.Tiers[index];
			if (floatingLeverageTier.Upper == double.MaxValue || floatingLeverageTier.Lower == double.MaxValue)
			{
				break;
			}
			double num4 = floatingLeverageTier.Upper - floatingLeverageTier.Lower;
			if (!(num4 <= 0.0))
			{
				num3 = ((num3 != 0.0) ? Math.Min(num4, num3) : num4);
				double num5 = Math.Min(num2, num3);
				num = Round(num + num5 / amounts * lvrMargin * TierRate(floatingLeverageTier, initial), digits);
				num3 = ((num2 < num3) ? (num3 - num2) : 0.0);
				if (!(num5 < num2))
				{
					if (num3 == 0.0)
					{
						index++;
					}
					num2 = 0.0;
					break;
				}
				num2 -= num5;
			}
			index++;
		}
		if (num2 != 0.0)
		{
			num = Round(num + num2 / amounts * lvrMargin * TierRate(rule.Tiers[rule.Tiers.Length - 1], initial), digits);
		}
		return num;
	}

	internal static double LeverageMargin(FloatingLeverageRule rule, ref int index, ref double lvrVolume, double[] recAmounts, double amounts, double lvrMargin, bool initial, int digits)
	{
		double num = amounts;
		double num2 = 0.0;
		while (index < rule.Tiers.Length)
		{
			FloatingLeverageTier floatingLeverageTier = rule.Tiers[index];
			if (floatingLeverageTier.Upper == double.MaxValue || floatingLeverageTier.Lower == double.MaxValue)
			{
				break;
			}
			double num3 = floatingLeverageTier.Upper - floatingLeverageTier.Lower;
			if (!(num3 <= 0.0))
			{
				double num4 = ((lvrVolume != 0.0) ? Math.Min(num3, lvrVolume) : num3);
				lvrVolume = ((num < num4) ? (num4 - num) : 0.0);
				num4 = Math.Min(num, num4);
				double num5 = num4 / amounts * lvrMargin;
				foreach (double num6 in recAmounts)
				{
					if (num6 != 0.0)
					{
						num2 = Round(num2 + num5 * (num6 / amounts) * TierRate(floatingLeverageTier, initial), digits);
					}
				}
				if (!(num4 < num))
				{
					if (lvrVolume == 0.0)
					{
						index++;
					}
					num = 0.0;
					break;
				}
				num -= num4;
			}
			index++;
		}
		if (num != 0.0)
		{
			num2 = Round(num2 + num / amounts * lvrMargin * TierRate(rule.Tiers[rule.Tiers.Length - 1], initial), digits);
		}
		return num2;
	}

	internal static double GetGroupTradeMargin(FloatingLeverageRule rule, List<SymbolMargin> recs, int digits)
	{
		double num = 0.0;
		double lvrVolume = 0.0;
		int index = 0;
		for (int i = 0; i < 3; i++)
		{
			double[] array = new double[recs.Count];
			double num2 = 0.0;
			double num3 = 0.0;
			for (int j = 0; j < recs.Count; j++)
			{
				SymbolMargin symbolMargin = recs[j];
				array[j] = ((rule.Mode == 0) ? AsAmountsStatic(symbolMargin.LegVolume[i]) : symbolMargin.LegNotional[i]);
				num2 += array[j];
				num3 += symbolMargin.LegMargin[i];
			}
			if (num2 != 0.0 && num3 != 0.0)
			{
				num = Round(num + LeverageMargin(rule, ref index, ref lvrVolume, array, num2, num3, i != 0, digits), digits);
			}
		}
		return num;
	}

	private static double AsAmountsStatic(ulong value)
	{
		return Math.Round((double)value * 1E-08, 8);
	}

	private async Task<double> GetConversionRate(string from, string currency)
	{
		if (currency == from)
		{
			return 1.0;
		}
		if (string.IsNullOrEmpty(currency))
		{
			throw new InvalidOperationException("Missing floating margin currency for " + Symbol);
		}
		string suffix = ((Symbol.Length > 6) ? Symbol.Substring(6) : "");
		string direct = from + currency;
		string inverse = currency + from;
		List<string> candidates = new List<string>();
		string[] names = Api.Symbols.Names;
		foreach (string name2 in names)
		{
			if (name2.StartsWith(direct, StringComparison.Ordinal) || name2.StartsWith(inverse, StringComparison.Ordinal))
			{
				candidates.Add(name2);
			}
		}
		candidates.Sort((string a, string b) => ((!(a == direct + suffix) && !(a == inverse + suffix)) ? 1 : 0).CompareTo((!(b == direct + suffix) && !(b == inverse + suffix)) ? 1 : 0));
		foreach (string name in candidates)
		{
			if (Api.ConversionQuoteMissing.TryGetValue(name, out var retry) && DateTime.UtcNow < retry)
			{
				continue;
			}
			Quote quote = await Api.GetQuoteInternal(name, Api.GetQuoteTimeoutMs);
			if (quote == null)
			{
				Api.ConversionQuoteMissing[name] = DateTime.UtcNow + MT5API.ConversionQuoteRetry;
				continue;
			}
			Api.ConversionQuoteMissing.TryRemove(name, out var _);
			double rate = (name.StartsWith(direct, StringComparison.Ordinal) ? quote.Ask : (1.0 / quote.Bid));
			if (double.IsNaN(rate) || double.IsInfinity(rate) || !(rate > 0.0))
			{
				continue;
			}
			return rate;
		}
		throw new InvalidOperationException("Cannot convert floating margin exposure from " + from + " to " + currency + " for " + Symbol);
	}

	public double CalculateDealMargin()
	{
		double num = 0.0;
		if (m_Deal[0].m_lVolume > m_Deal[1].m_lVolume)
		{
			ulong num2 = m_Deal[0].m_lVolume - m_Deal[1].m_lVolume;
			if (m_dInitialMargin == 0.0 || m_dMaintenanceMargin == 0.0 || m_dInitialMargin == m_dMaintenanceMargin || m_Deal[0].m_lOrderVolume == 0)
			{
				num = CalcHedMargin(m_pTradesInfo, num2, bInitialMargin: false, bPrice: false, m_Deal[0].m_dLots);
			}
			else
			{
				ulong num3 = num2;
				if (num3 > m_Deal[0].m_lOrderVolume)
				{
					num3 -= m_Deal[0].m_lOrderVolume;
				}
				num2 -= num3;
				num = CalcHedMargin(m_pTradesInfo, num3, bInitialMargin: true, bPrice: false, m_Deal[0].m_dLots);
				if (num2 != 0)
				{
					num += CalcHedMargin(m_pTradesInfo, num2, bInitialMargin: false, bPrice: false, m_Deal[0].m_dLots);
				}
			}
			num *= m_Deal[0].m_dVolume * m_Deal[0].m_dMarginRate;
		}
		if (m_Deal[0].m_lVolume < m_Deal[1].m_lVolume)
		{
			ulong num4 = m_Deal[1].m_lVolume - m_Deal[0].m_lVolume;
			if (m_dInitialMargin == 0.0 || m_dMaintenanceMargin == 0.0 || m_dInitialMargin == m_dMaintenanceMargin || m_Deal[1].m_lOrderVolume == 0)
			{
				num = CalcHedMargin(m_pTradesInfo, num4, bInitialMargin: false, bPrice: false, m_Deal[1].m_dLots);
			}
			else
			{
				ulong num5 = num4;
				if (num5 > m_Deal[1].m_lOrderVolume)
				{
					num5 -= m_Deal[1].m_lOrderVolume;
				}
				num4 -= num5;
				num = CalcHedMargin(m_pTradesInfo, num5, bInitialMargin: true, bPrice: false, m_Deal[1].m_dLots);
				if (num4 != 0)
				{
					num += CalcHedMargin(m_pTradesInfo, num4, bInitialMargin: false, bPrice: false, m_Deal[1].m_dLots);
				}
			}
			num *= m_Deal[1].m_dVolume * m_Deal[1].m_dMarginRate;
		}
		ulong num6 = Math.Min(m_Deal[0].m_lVolume, m_Deal[1].m_lVolume);
		if (num6 == 0)
		{
			return num;
		}
		double num7 = 1.0 / ULL2DBL(m_Deal[0].m_lVolume + m_Deal[1].m_lVolume);
		double num8 = ULL2DBL(m_Deal[0].m_lVolume);
		double num9 = ULL2DBL(m_Deal[1].m_lVolume);
		double lots = (m_Deal[0].m_dLots * num8 + m_Deal[1].m_dLots * num9) * num7;
		double num10 = (m_Deal[0].m_dVolume * num8 + m_Deal[1].m_dVolume * num9) * num7;
		double num11 = (m_Deal[0].m_dMarginRate + m_Deal[1].m_dMarginRate) * 0.5;
		return num + CalcHedMargin(m_pTradesInfo, num6, bInitialMargin: false, bPrice: true, lots) * num10 * num11;
	}

	public double CalcHedMargin(TradesInfo trdInfo, ulong volume, bool bInitialMargin, bool bPrice, double lots)
	{
		double num = AsLots(volume, m_dContractSize);
		double num2 = AsAmounts(volume);
		double num3 = m_dInitialMargin;
		if (!bInitialMargin && m_dMaintenanceMargin != 0.0)
		{
			num3 = m_dMaintenanceMargin;
		}
		if (bPrice)
		{
			if ((int)num3 != 0)
			{
				num3 = s160;
			}
			num = AsLots(volume, s160);
		}
		double result = 0.0;
		double num4 = IntToDouble(trdInfo.m_nLeverage);
		switch (m_CalcMode)
		{
		case CalculationMode.Forex:
			result = ((!(num3 > 0.0)) ? (num / num4) : (num2 * num3 / num4));
			break;
		case CalculationMode.Futures:
		case CalculationMode.ExchangeFutures:
		case CalculationMode.FORTSFutures:
		case CalculationMode.ExchangeMarginOption:
			result = num2 * num3;
			break;
		case CalculationMode.CFD:
		case CalculationMode.ExchangeStocks:
			result = ((!(num3 > 0.0)) ? (num * lots) : (num2 * num3));
			break;
		case CalculationMode.CFDIndex:
			if (num3 > 0.0)
			{
				result = num2 * num3;
			}
			else if (m_dTickSize != 0.0)
			{
				result = num * lots / m_dTickSize * m_dTickValue;
			}
			break;
		case CalculationMode.CFDLeverage:
			result = ((!(num3 > 0.0)) ? (num * lots / num4) : (num2 * num3 / num4));
			break;
		case CalculationMode.CalcMode5:
			result = ((!(num3 > 0.0)) ? num : (num2 * num3));
			break;
		case CalculationMode.ExchangeBounds:
			result = ((!(num3 > 0.0)) ? Math.Round(num * lots * m_dFaceValue * 0.01, sE8) : (num2 * num3));
			break;
		}
		return result;
	}

	private Task<double> GetBidRate(string pCurrency1, string pCurrency2, double price = 0.0)
	{
		return GetRate(pCurrency1, pCurrency2, price, ask: false);
	}

	protected Task<double> GetAskRate(string pCurrency1, string pCurrency2, double price = 0.0)
	{
		return GetRate(pCurrency1, pCurrency2, price, ask: true);
	}

	private async Task<double> GetRate(string pCurrency1, string pCurrency2, double price, bool ask)
	{
		bool forex = m_SymInfo.CalcMode == CalculationMode.Forex || m_SymInfo.CalcMode == CalculationMode.CalcMode5;
		bool[] array = new bool[2] { true, false };
		foreach (bool direct in array)
		{
			foreach (string name in RatePairs(direct ? (pCurrency1 + pCurrency2) : (pCurrency2 + pCurrency1)))
			{
				double rate;
				if (price != 0.0 && forex && name == m_sCurrency)
				{
					rate = price;
				}
				else
				{
					if (Api.ConversionQuoteMissing.TryGetValue(name, out var retry) && DateTime.UtcNow < retry)
					{
						continue;
					}
					Quote quote = await Api.GetQuoteInternal(name, Api.GetQuoteTimeoutMs);
					if (quote == null)
					{
						Api.ConversionQuoteMissing[name] = DateTime.UtcNow + MT5API.ConversionQuoteRetry;
						continue;
					}
					Api.ConversionQuoteMissing.TryRemove(name, out var _);
					rate = ((direct == ask) ? quote.Ask : quote.Bid);
				}
				if (rate > 0.0 && !double.IsInfinity(rate))
				{
					return direct ? rate : (1.0 / rate);
				}
			}
		}
		return 0.0;
	}

	private List<string> RatePairs(string pair)
	{
		string suffix = ((m_sCurrency.Length > 6) ? m_sCurrency.Substring(6) : "");
		List<string> list = new List<string>();
		string[] names = Api.Symbols.Names;
		foreach (string text in names)
		{
			if (text.StartsWith(pair, StringComparison.Ordinal))
			{
				list.Add(text);
			}
		}
		return list.OrderBy(Rank).ToList();
		int Rank(string name)
		{
			CalculationMode calcMode = Api.Symbols.GetInfo(name).CalcMode;
			bool flag = calcMode == CalculationMode.Forex || calcMode == CalculationMode.CalcMode5;
			return ((!(name == pair + suffix)) ? ((name == pair) ? 1 : 2) : 0) * 2 + ((!flag) ? 1 : 0);
		}
	}

	public async Task<double> GetBidProfitRate(string pCurrency1, string pCurrency2, double price = 0.0)
	{
		if (string.IsNullOrEmpty(pCurrency1) || string.IsNullOrEmpty(pCurrency2))
		{
			return 0.0;
		}
		if (IsRubleCurrency(pCurrency1, pCurrency2))
		{
			return 1.0;
		}
		double rate = await GetBidRate(pCurrency1, pCurrency2, price);
		if (rate != 0.0)
		{
			return rate;
		}
		double toUSD = await GetBidRate(pCurrency1, "USD", price);
		if (toUSD == 0.0)
		{
			return 0.0;
		}
		double fromUsd = await GetBidRate("USD", pCurrency2, price);
		if (fromUsd == 0.0)
		{
			return 0.0;
		}
		return toUSD * fromUsd;
	}

	public static bool IsRubleCurrency(string pCurrency1, string pCurrency2)
	{
		if (pCurrency1 == pCurrency2)
		{
			return true;
		}
		if (pCurrency1 == "RUB" && pCurrency2 == "RUR")
		{
			return true;
		}
		if (pCurrency2 == "RUB" && pCurrency1 == "RUR")
		{
			return true;
		}
		return false;
	}

	public async Task<double> GetAskProfitRate(string pCurrency1, string pCurrency2, double price = 0.0)
	{
		if (string.IsNullOrEmpty(pCurrency1) || string.IsNullOrEmpty(pCurrency2))
		{
			return 0.0;
		}
		if (IsRubleCurrency(pCurrency1, pCurrency2))
		{
			return 1.0;
		}
		double rate = await GetAskRate(pCurrency1, pCurrency2, price);
		if (rate != 0.0)
		{
			return rate;
		}
		double toUSD = await GetAskRate(pCurrency1, "USD", price);
		if (toUSD == 0.0)
		{
			return 0.0;
		}
		double fromUSD = await GetAskRate("USD", pCurrency2, price);
		if (fromUSD == 0.0)
		{
			return 0.0;
		}
		return toUSD * fromUSD;
	}

	protected async Task<double> GetPrice(Order order)
	{
		if (Api.GetQuoteInternal(order.Symbol, Api.GetQuoteTimeoutMs) == null)
		{
			return 0.0;
		}
		if (order.OrderType == OrderType.Buy)
		{
			return (await Api.GetQuoteInternal(order.Symbol, 0)).Bid;
		}
		if (order.OrderType == OrderType.Sell)
		{
			return (await Api.GetQuoteInternal(order.Symbol, 0)).Ask;
		}
		return 0.0;
	}

	protected async Task<double> GetBid(string symbol)
	{
		if (Api.GetQuoteInternal(symbol, Api.GetQuoteTimeoutMs) == null)
		{
			return 0.0;
		}
		return (await Api.GetQuoteInternal(symbol, 0)).Bid;
	}

	protected async Task<double> GetAsk(string symbol)
	{
		if (Api.GetQuoteInternal(symbol, Api.GetQuoteTimeoutMs) == null)
		{
			return 0.0;
		}
		return (await Api.GetQuoteInternal(symbol, 0)).Ask;
	}

	private double GetMarginRate(OrderType type, bool init, string symbol)
	{
		double[] initMarginRate = Api.Symbols.GetGroup(symbol).InitMarginRate;
		double[] mntnMarginRate = Api.Symbols.GetGroup(symbol).MntnMarginRate;
		double num = 0.0;
		double num2 = 0.0;
		switch (type)
		{
		case OrderType.Buy:
			num = initMarginRate[0];
			num2 = mntnMarginRate[0];
			break;
		case OrderType.Sell:
			num = initMarginRate[1];
			num2 = mntnMarginRate[1];
			break;
		case OrderType.BuyLimit:
			num = initMarginRate[2];
			num2 = mntnMarginRate[2];
			break;
		case OrderType.SellLimit:
			num = initMarginRate[3];
			num2 = mntnMarginRate[3];
			break;
		case OrderType.BuyStop:
			num = initMarginRate[4];
			num2 = mntnMarginRate[4];
			break;
		case OrderType.SellStop:
			num = initMarginRate[5];
			num2 = mntnMarginRate[5];
			break;
		case OrderType.BuyStopLimit:
			num = initMarginRate[6];
			num2 = mntnMarginRate[6];
			break;
		case OrderType.SellStopLimit:
			num = initMarginRate[7];
			num2 = mntnMarginRate[7];
			break;
		}
		return init ? num : num2;
	}

	private double RoundAdd(double value1, double value2, int digits)
	{
		return Math.Round(value1 + value2, digits);
	}

	private double ULL2DBL(ulong value)
	{
		return value;
	}

	private double AsLots(ulong value, double lots)
	{
		return Math.Round(ULL2DBL(value) * 1E-08 * lots, 8);
	}

	private double AsAmounts(ulong value)
	{
		return Math.Round(ULL2DBL(value) * 1E-08, 8);
	}

	private double IntToDouble(int value)
	{
		double num = 4294967296.0;
		double num2 = value;
		if (value < 0)
		{
			num2 += num;
		}
		return num2;
	}
}
