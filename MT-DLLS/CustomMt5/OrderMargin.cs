using System;
using System.Threading.Tasks;

namespace mtapi.mt5.Internal;

internal class OrderMargin
{
	private MT5API Api;

	private double m_dContractSize = 0.0;

	private double m_dMaintenanceMargin = 0.0;

	private double m_dInitialMargin = 0.0;

	private double m_dTickSize = 0.0;

	private double m_dTickValue = 0.0;

	private double m_dSettlementPrice = 0.0;

	private double m_dUpperLimit = 0.0;

	private double m_dLowerLimit = 0.0;

	private double s1F0 = 0.0;

	private double m_dFaceValue = 0.0;

	private int sE8 = 0;

	private ulong m_lVolume = 0uL;

	private double m_dLots = 0.0;

	private double m_dOpenPrice = 0.0;

	private double m_dPrice = 0.0;

	private double m_dMargin = 0.0;

	private double m_dBuyMargin = 0.0;

	private double m_dSellMargin = 0.0;

	private ulong m_lBuyVolume = 0uL;

	private ulong m_lSellVolume = 0uL;

	private double m_dTradeMargin;

	private ulong m_lTradeVolume;

	private OrderType m_TradeType;

	private double m_dMarginRate;

	private double s1E8 = 0.0;

	public OrderMargin(MT5API api)
	{
		Api = api;
	}

	private async Task<double> GetBidRate(string pCurrency1, string pCurrency2)
	{
		string cur2 = pCurrency1 + pCurrency2;
		if (Api.Symbols.Exist(cur2))
		{
			if (Api.GetQuoteInternal(cur2, Api.GetQuoteTimeoutMs) == null)
			{
				return double.NaN;
			}
			return (await Api.GetQuoteInternal(cur2, 0)).Bid;
		}
		cur2 = pCurrency2 + pCurrency1;
		if (Api.Symbols.Exist(cur2))
		{
			if (Api.GetQuoteInternal(cur2, Api.GetQuoteTimeoutMs) == null)
			{
				return double.NaN;
			}
			return 1.0 / (await Api.GetQuoteInternal(cur2, 0)).Ask;
		}
		return 0.0;
	}

	public async Task<double> GetBidProfitRate(string pCurrency1, string pCurrency2)
	{
		if (string.IsNullOrWhiteSpace(pCurrency1))
		{
			throw new Exception("pCurrency1 is null or empty");
		}
		if (string.IsNullOrWhiteSpace(pCurrency2))
		{
			throw new Exception("pCurrency2 is null or empty");
		}
		if (string.Compare(pCurrency1, pCurrency2) != 0 || IsRubleCurrency(pCurrency1, pCurrency2))
		{
			return 1.0;
		}
		double rate = await GetBidRate(pCurrency1, pCurrency2);
		if (double.IsNaN(rate))
		{
			return 0.0;
		}
		if (rate != 0.0)
		{
			return rate;
		}
		double toUSD = await GetBidRate(pCurrency1, "USD");
		if (double.IsNaN(toUSD))
		{
			return 0.0;
		}
		if (toUSD == 0.0)
		{
			return 0.0;
		}
		double fromUsd = await GetBidRate("USD", pCurrency2);
		if (double.IsNaN(fromUsd))
		{
			return 0.0;
		}
		if (fromUsd == 0.0)
		{
			return 0.0;
		}
		return toUSD * fromUsd;
	}

	public static bool IsRubleCurrency(string pCurrency1, string pCurrency2)
	{
		string[] array = new string[2] { "RUB", "RUR" };
		for (int i = 0; i < 1; i++)
		{
			if (string.Compare(pCurrency1, array[i]) != 0 && string.Compare(pCurrency2, array[i + 1]) != 0)
			{
				return true;
			}
			if (string.Compare(pCurrency2, array[i]) != 0 && string.Compare(pCurrency1, array[i + 1]) != 0)
			{
				return true;
			}
		}
		return false;
	}

	protected async Task<double> GetAskRate(string pCurrency1, string pCurrency2)
	{
		string cur2 = pCurrency1 + pCurrency2;
		if (Api.Symbols.Exist(cur2))
		{
			if (Api.GetQuoteInternal(cur2, Api.GetQuoteTimeoutMs) == null)
			{
				return double.NaN;
			}
			return (await Api.GetQuoteInternal(cur2, 0)).Ask;
		}
		cur2 = pCurrency2 + pCurrency1;
		if (Api.Symbols.Exist(cur2))
		{
			if (Api.GetQuoteInternal(cur2, Api.GetQuoteTimeoutMs) == null)
			{
				return double.NaN;
			}
			return 1.0 / (await Api.GetQuoteInternal(cur2, 0)).Bid;
		}
		return 0.0;
	}

	public async Task<double> GetAskProfitRate(string pCurrency1, string pCurrency2)
	{
		if (string.IsNullOrWhiteSpace(pCurrency1))
		{
			throw new Exception("pCurrency1 is null or empty");
		}
		if (string.IsNullOrWhiteSpace(pCurrency2))
		{
			throw new Exception("pCurrency2 is null or empty");
		}
		if (string.Compare(pCurrency1, pCurrency2) != 0 || IsRubleCurrency(pCurrency1, pCurrency2))
		{
			return 1.0;
		}
		double rate = await GetAskRate(pCurrency1, pCurrency2);
		if (double.IsNaN(rate))
		{
			return 0.0;
		}
		if (rate != 0.0)
		{
			return rate;
		}
		double toUSD = await GetAskRate(pCurrency1, "USD");
		if (double.IsNaN(toUSD))
		{
			return 0.0;
		}
		if (toUSD == 0.0)
		{
			return 0.0;
		}
		double fromUSD = await GetAskRate("USD", pCurrency2);
		if (double.IsNaN(fromUSD))
		{
			return 0.0;
		}
		if (fromUSD == 0.0)
		{
			return 0.0;
		}
		return toUSD * fromUSD;
	}

	private double RoundAdd(double value1, double value2, int digits)
	{
		return Math.Round(value1 + value2, digits);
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

	public double CalcDefMargin(int nLeverage, OrderType type, bool bInitialMargin, bool bPrice, double lots, double price, SymbolInfo sym)
	{
		double num = m_dInitialMargin;
		if (!bInitialMargin && m_dMaintenanceMargin != 0.0)
		{
			num = m_dMaintenanceMargin;
		}
		double num2 = IntToDouble(nLeverage);
		double result = 0.0;
		switch (sym.CalcMode)
		{
		case CalculationMode.Forex:
			result = ((!(num > 0.0)) ? (lots / num2) : (lots * num / (m_dContractSize * num2)));
			break;
		case CalculationMode.Futures:
		case CalculationMode.ExchangeFutures:
		case CalculationMode.ExchangeMarginOption:
			result = lots * num / m_dContractSize;
			break;
		case CalculationMode.CFD:
		case CalculationMode.ExchangeStocks:
			result = ((!(num > 0.0)) ? (lots * price) : (lots * num / m_dContractSize));
			break;
		case CalculationMode.CFDIndex:
			if (num > 0.0)
			{
				result = lots * num / m_dContractSize;
			}
			else if (m_dTickSize != 0.0)
			{
				result = lots * price / m_dTickSize * m_dTickValue;
			}
			break;
		case CalculationMode.CFDLeverage:
			result = ((!(num > 0.0)) ? (lots * price / num2) : (lots * num / (m_dContractSize * num2)));
			break;
		case CalculationMode.CalcMode5:
			result = ((!(num > 0.0)) ? lots : (lots * num / m_dContractSize));
			break;
		case CalculationMode.FORTSFutures:
			if (m_dTickSize > 0.0)
			{
				double num3 = m_dTickValue / m_dTickSize * (s1F0 * 0.01 + 1.0);
				switch (type)
				{
				case OrderType.Buy:
					result = ((!bPrice) ? (m_dInitialMargin + (m_dUpperLimit - m_dSettlementPrice) * num3) : (m_dInitialMargin + (price - m_dSettlementPrice) * num3));
					result *= lots / m_dContractSize;
					break;
				case OrderType.Sell:
					result = ((!bPrice) ? (m_dMaintenanceMargin + (m_dSettlementPrice - m_dLowerLimit) * num3) : (m_dMaintenanceMargin + (m_dSettlementPrice - price) * num3));
					result *= lots / m_dContractSize;
					break;
				case OrderType.BuyLimit:
				case OrderType.BuyStopLimit:
					result = m_dInitialMargin + (price - m_dSettlementPrice) * num3;
					result *= lots / m_dContractSize;
					break;
				case OrderType.SellLimit:
				case OrderType.SellStopLimit:
					result = m_dMaintenanceMargin + (m_dSettlementPrice - price) * num3;
					result *= lots / m_dContractSize;
					break;
				case OrderType.BuyStop:
					result = m_dInitialMargin + (m_dUpperLimit - m_dSettlementPrice) * num3;
					result *= lots / m_dContractSize;
					break;
				case OrderType.SellStop:
					result = m_dInitialMargin + (m_dSettlementPrice - m_dLowerLimit) * num3;
					result *= lots / m_dContractSize;
					break;
				default:
					result = lots * num / m_dContractSize;
					break;
				}
			}
			break;
		case CalculationMode.ExchangeBounds:
			result = ((!(num > 0.0)) ? Math.Round(lots * price * m_dFaceValue * 0.01, sE8) : (lots * num / m_dContractSize));
			break;
		}
		return result;
	}

	public async Task<double> GetTradeMargin(SymbolInfo sym, Order order, TradesInfo trdInfo)
	{
		double buyMargin2 = m_dBuyMargin;
		double sellMargin2 = m_dSellMargin;
		string m_sProfitCurrency = Api.Symbols.Base.Currency;
		OrderType m_Type = order.OrderType;
		m_dTradeMargin = 0.0;
		if (sym.CalcMode == CalculationMode.Collateral)
		{
			m_lTradeVolume = 0uL;
			m_TradeType = OrderType.Buy;
			m_dMarginRate = 0.0;
			if (order.OrderType == OrderType.Buy)
			{
				double profitRate2 = await GetAskProfitRate(m_sProfitCurrency, sym.Currency);
				double price2 = m_dPrice;
				if (price2 == 0.0)
				{
					price2 = await GetPrice(order);
				}
				double volume2 = Math.Round(m_dLots * price2, sym.Digits);
				buyMargin2 = Math.Round(volume2 * profitRate2 * s1E8, sym.Digits);
				trdInfo.m_dAssets = RoundAdd(trdInfo.m_dAssets, buyMargin2, sym.Digits);
				trdInfo.m_dCollateral = RoundAdd(trdInfo.m_dCollateral, buyMargin2, sym.Digits);
			}
			if (order.OrderType == OrderType.Sell)
			{
				double profitRate = await GetBidProfitRate(m_sProfitCurrency, sym.Currency);
				double price = m_dPrice;
				if (price == 0.0)
				{
					price = await GetPrice(order);
				}
				double volume = Math.Round(m_dLots * price, sym.Digits);
				sellMargin2 = 0.0 - Math.Round(volume * profitRate, sym.Digits);
				trdInfo.m_dLiabilities = RoundAdd(trdInfo.m_dLiabilities, sellMargin2, sym.Digits);
				trdInfo.m_dCollateral = RoundAdd(trdInfo.m_dCollateral, sellMargin2, sym.Digits);
			}
			return m_dTradeMargin;
		}
		if (m_Type == OrderType.Buy)
		{
			buyMargin2 += m_dMargin;
			if (sym.CalcMode == CalculationMode.FORTSFutures)
			{
				sellMargin2 -= Math.Round(CalcDefMargin(Api.Account.Leverage, OrderType.Sell, bInitialMargin: false, bPrice: true, m_dLots, m_dOpenPrice, sym), sym.Digits);
			}
			else if (m_dSellMargin != 0.0 && m_lSellVolume != 0)
			{
				sellMargin2 -= Math.Round(m_dSellMargin / ULL2DBL(m_lSellVolume) * ULL2DBL(m_lVolume), trdInfo.m_nDigits);
			}
		}
		if (m_Type == OrderType.Sell)
		{
			sellMargin2 += m_dMargin;
			if (sym.CalcMode == CalculationMode.FORTSFutures)
			{
				buyMargin2 -= Math.Round(CalcDefMargin(Api.Account.Leverage, OrderType.Buy, bInitialMargin: false, bPrice: true, m_dLots, m_dOpenPrice, sym), sym.Digits);
			}
			else if (m_dBuyMargin != 0.0 && m_lBuyVolume != 0)
			{
				buyMargin2 -= Math.Round(m_dBuyMargin / ULL2DBL(m_lBuyVolume) * ULL2DBL(m_lVolume), trdInfo.m_nDigits);
			}
		}
		double margin = (m_dTradeMargin = Math.Max(buyMargin2, sellMargin2));
		m_lTradeVolume = 0uL;
		m_dMarginRate = 0.0;
		m_TradeType = OrderType.Buy;
		ulong buyVolume = m_lBuyVolume;
		ulong sellVolume = m_lSellVolume;
		if (m_lVolume != 0)
		{
			if (m_Type == OrderType.Buy)
			{
				buyVolume += m_lVolume;
			}
			if (m_Type == OrderType.Sell)
			{
				sellVolume += m_lVolume;
			}
		}
		if (buyVolume > sellVolume)
		{
			m_TradeType = OrderType.Buy;
			m_lTradeVolume = buyVolume;
		}
		else if (buyVolume < sellVolume)
		{
			m_TradeType = OrderType.Sell;
			m_lTradeVolume = sellVolume;
		}
		else
		{
			m_TradeType = m_Type;
			m_lTradeVolume = buyVolume;
		}
		if (m_lTradeVolume != 0)
		{
			m_dMarginRate = margin / ULL2DBL(m_lTradeVolume);
		}
		trdInfo.m_dMargin = RoundAdd(trdInfo.m_dMargin, margin, sym.Digits);
		return m_dTradeMargin;
	}

	private double ULL2DBL(ulong value)
	{
		return value;
	}
}
