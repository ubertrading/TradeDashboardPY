using System;
using System.Threading.Tasks;

namespace mtapi.mt5;

internal class Profit
{
	private class BidAskWrapper
	{
		public double Bid = 0.0;

		public double Ask = 0.0;
	}

	private MT5API Api;

	internal Profit(MT5API api)
	{
		Api = api;
	}

	public void Calculate(Quote quote)
	{
		Order[] openedOrders = Api.GetOpenedOrders();
		foreach (Order order in openedOrders)
		{
			if (order.OrderType != 0 && order.OrderType != OrderType.Sell)
			{
				continue;
			}
			if (order.Symbol == quote.Symbol)
			{
				try
				{
					double price = ((order.OrderType == OrderType.Buy) ? quote.Ask : quote.Bid);
					SymbolInfo info = Api.Symbols.GetInfo(order.Symbol);
					DealInternal dealInternalIn = order.DealInternalIn;
					CalculateProfit(info, dealInternalIn.Type == DealType.DealBuy, dealInternalIn.Lots, dealInternalIn.ContractSize, dealInternalIn.OpenPrice, price, dealInternalIn);
				}
				catch (Exception ex)
				{
					Api.Log.exception(ex, Api);
				}
			}
			else if (!Api.IsSubscribed(order.Symbol))
			{
				Api.Subscribe(order.Symbol);
			}
		}
	}

	private double AsSize(double value, double lots)
	{
		return Math.Round(lots * value, 8);
	}

	private double AsLots(double value)
	{
		return Math.Round(value * 1E-08, 8);
	}

	internal async Task CalculateProfit(SymbolInfo sym, bool buy, double volume, double lots, double openPrice, double price, DealInternal deal)
	{
		double profit4;
		switch (sym.CalcMode)
		{
		case CalculationMode.Forex:
		case CalculationMode.CalcMode5:
			profit4 = AsSize(volume, lots);
			profit4 = ((!buy) ? (Math.Round(profit4 * openPrice, sym.Precision) - Math.Round(profit4 * price, sym.Precision)) : (Math.Round(profit4 * price, sym.Precision) - Math.Round(profit4 * openPrice, sym.Precision)));
			break;
		case CalculationMode.Futures:
		case CalculationMode.ExchangeFutures:
		case CalculationMode.ExchangeOption:
		case CalculationMode.ExchangeMarginOption:
			profit4 = AsLots(volume);
			profit4 = ((!buy) ? (profit4 * (openPrice - price)) : (profit4 * (price - openPrice)));
			profit4 *= sym.TickValue;
			if (sym.TickSize > 0.0)
			{
				profit4 /= sym.TickSize;
			}
			break;
		case CalculationMode.FORTSFutures:
		{
			profit4 = AsLots(volume);
			double v1 = sym.TickValue * openPrice;
			double v3 = sym.TickValue * price;
			if (sym.TickSize > 0.0)
			{
				v1 /= sym.TickSize;
				v3 /= sym.TickSize;
			}
			v1 = Math.Round(v1, sym.Precision);
			v3 = Math.Round(v3, sym.Precision);
			profit4 = ((!buy) ? (profit4 * (v1 - v3)) : (profit4 * (v3 - v1)));
			break;
		}
		case CalculationMode.ExchangeBounds:
			profit4 = AsSize(volume, lots);
			profit4 = ((!buy) ? (Math.Round(profit4 * openPrice * sym.FaceValue / 100.0, sym.Precision) - Math.Round(profit4 * price * sym.FaceValue / 100.0, sym.Precision)) : (Math.Round(profit4 * price * sym.FaceValue / 100.0, sym.Precision) - Math.Round(profit4 * openPrice * sym.FaceValue / 100.0, sym.Precision)));
			break;
		case CalculationMode.Collateral:
			profit4 = 0.0;
			break;
		default:
			profit4 = AsSize(volume, lots);
			profit4 = ((!buy) ? (profit4 * (openPrice - price)) : (profit4 * (price - openPrice)));
			break;
		}
		if (profit4 > 100000000000.0 || profit4 < -100000000000.0)
		{
			profit4 = 0.0;
		}
		BidAskWrapper bidAndAsk = new BidAskWrapper();
		await GetAskBidProfitRate(sym.ProfitCurrency, Api.Symbols.Base.Currency, bidAndAsk, sym, price);
		double rate = (((sym.CalcMode != 0 && sym.CalcMode != CalculationMode.CalcMode5) || (sym.s550 & 1) != 0) ? ((profit4 > 0.0) ? bidAndAsk.Bid : bidAndAsk.Ask) : (buy ? bidAndAsk.Ask : bidAndAsk.Bid));
		profit4 /= rate;
		deal.ProfitRate = rate;
		deal.Profit = profit4;
	}

	private async Task GetAskBidProfitRate(string cur1, string cur2, BidAskWrapper bidAndAsk, SymbolInfo sym, double price)
	{
		if (!(await GetBidAskRate(cur1, cur2, bidAndAsk, sym, price)))
		{
			BidAskWrapper toUSD = new BidAskWrapper();
			BidAskWrapper fromUSD = new BidAskWrapper();
			bool flag = !(await GetBidAskRate(cur1, "USD", toUSD, sym, price));
			bool flag2 = flag;
			if (!flag2)
			{
				flag2 = !(await GetBidAskRate("USD", cur2, fromUSD, sym, price));
			}
			if (flag2)
			{
				bidAndAsk.Bid = 0.0;
				bidAndAsk.Ask = 0.0;
			}
			else
			{
				bidAndAsk.Bid = toUSD.Ask * fromUSD.Ask;
				bidAndAsk.Ask = toUSD.Bid * fromUSD.Bid;
			}
		}
	}

	private async Task<bool> GetBidAskRate(string cur1, string cur2, BidAskWrapper bidAskWrapper, SymbolInfo sym, double price)
	{
		string cur3 = Api.Symbols.ExistStartsWith(cur1 + cur2);
		if (cur3 != null)
		{
			if (price != 0.0 && (sym.CalcMode == CalculationMode.Forex || sym.CalcMode == CalculationMode.CalcMode5) && (sym.s550 & 1) == 0L && sym.Currency == cur3)
			{
				bidAskWrapper.Bid = price;
				bidAskWrapper.Ask = price;
				return true;
			}
			Api.Subscribe(cur3);
			if (Api.GetQuoteInternal(cur3, Api.GetQuoteTimeoutMs) == null)
			{
				bidAskWrapper.Bid = 0.0;
				bidAskWrapper.Ask = 0.0;
				return false;
			}
			bidAskWrapper.Bid = (await Api.GetQuoteInternal(cur3, 0)).Bid;
			bidAskWrapper.Ask = (await Api.GetQuoteInternal(cur3, 0)).Ask;
			return true;
		}
		cur3 = Api.Symbols.ExistStartsWith(cur2 + cur1);
		if (cur3 != null)
		{
			if (price != 0.0 && (sym.CalcMode == CalculationMode.Forex || sym.CalcMode == CalculationMode.CalcMode5) && (sym.s550 & 1) == 0L && sym.Currency == cur3)
			{
				bidAskWrapper.Bid = 1.0 / price;
				bidAskWrapper.Ask = 1.0 / price;
				return true;
			}
			Api.Subscribe(cur3);
			if (Api.GetQuoteInternal(cur3, Api.GetQuoteTimeoutMs) == null)
			{
				bidAskWrapper.Bid = 0.0;
				bidAskWrapper.Ask = 0.0;
				return false;
			}
			bidAskWrapper.Bid = (await Api.GetQuoteInternal(cur3, 0)).Bid;
			bidAskWrapper.Ask = (await Api.GetQuoteInternal(cur3, 0)).Ask;
			return true;
		}
		bidAskWrapper.Bid = 0.0;
		bidAskWrapper.Ask = 0.0;
		return false;
	}
}
