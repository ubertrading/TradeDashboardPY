using System;
using System.Threading;
using System.Threading.Tasks;

namespace mtapi.mt5;

internal class OrderProfit
{
	internal class TickValues
	{
		public double Bid;

		public double Ask;
	}

	private MT5API QC;

	private readonly SemaphoreSlim UpdateSemaphore = new SemaphoreSlim(1, 1);

	internal OrderProfit(MT5API qc)
	{
		QC = qc;
	}

	internal async Task Update(Order order, double bid, double ask)
	{
		if (!(await UpdateSemaphore.WaitAsync(30000)))
		{
			throw new TimeoutException("OrderProfit.UpdateSemaphore timeout");
		}
		try
		{
			if (order.DealInternalIn == null || !QC.Symbols.Exist(order.Symbol))
			{
				return;
			}
			SymbolInfo sym = QC.Symbols.GetInfo(order.Symbol);
			if (order.OrderType == OrderType.Buy)
			{
				order.ClosePrice = bid;
			}
			else if (order.OrderType == OrderType.Sell)
			{
				order.ClosePrice = ask;
			}
			TickValues tv = new TickValues();
			if (!(await UpdateSymbolTick(sym, tv, QC.GetQuoteTimeoutMs)))
			{
				return;
			}
			if (sym.CalcMode == CalculationMode.Forex)
			{
				if (order.OrderType == OrderType.Buy)
				{
					double lots = order.Lots * tv.Bid;
					order.Profit = Math.Round(bid * lots, sym.Digits) - Math.Round(order.OpenPrice * lots, sym.Digits);
				}
				else if (order.OrderType == OrderType.Sell)
				{
					order.ClosePrice = ask;
					double lots2 = order.Lots * tv.Ask;
					order.Profit = Math.Round(order.OpenPrice * lots2, sym.Digits) - Math.Round(ask * lots2, sym.Digits);
				}
			}
			else if (sym.CalcMode == CalculationMode.ExchangeStocks || sym.CalcMode == CalculationMode.ExchangeBounds || sym.CalcMode == CalculationMode.ExchangeFutures || sym.CalcMode == CalculationMode.FORTSFutures || sym.CalcMode == CalculationMode.ExchangeBounds)
			{
				double tick_size = QC.GetTickSize(order.Symbol);
				if (tick_size == 0.0)
				{
					tick_size = 1.0;
				}
				if (order.OrderType == OrderType.Buy)
				{
					double lots3 = order.Lots;
					order.Profit = lots3 * ((await QC.GetQuoteInternal(order.Symbol, QC.GetQuoteTimeoutMs)).Last - order.OpenPrice) / tick_size;
				}
				else if (order.OrderType == OrderType.Sell)
				{
					double lots4 = order.Lots;
					double openPrice = order.OpenPrice;
					order.Profit = lots4 * (openPrice - (await QC.GetQuoteInternal(order.Symbol, QC.GetQuoteTimeoutMs)).Last) / tick_size;
				}
			}
			else if (sym.CalcMode == CalculationMode.CFDLeverage)
			{
				double price2 = 0.0;
				if (order.OrderType == OrderType.Buy)
				{
					price2 = bid - order.OpenPrice;
				}
				else if (order.OrderType == OrderType.Sell)
				{
					price2 = order.OpenPrice - ask;
				}
				double profit = price2 * order.Lots;
				double rate = ((profit > 0.0) ? tv.Bid : tv.Ask);
				order.Profit = profit * rate;
			}
			else
			{
				double price = 0.0;
				if (order.OrderType == OrderType.Buy)
				{
					price = (bid - order.OpenPrice) * tv.Bid;
				}
				else if (order.OrderType == OrderType.Sell)
				{
					price = (order.OpenPrice - ask) * tv.Ask;
				}
				order.Profit = price * order.Lots;
				if (sym.CalcMode == CalculationMode.Futures)
				{
					order.Profit /= QC.GetTickSize(order.Symbol);
				}
			}
			order.Profit = Math.Round(order.Profit, sym.Digits);
		}
		finally
		{
			UpdateSemaphore.Release();
		}
	}

	private async Task<int> GetTickRate(string symbol, Quote rate, int msTimeout)
	{
		if (!QC.Symbols.Exist(symbol))
		{
			return 0;
		}
		if (await QC.GetQuoteInternal(symbol, msTimeout) == null)
		{
			return -1;
		}
		Quote q = await QC.GetQuoteInternal(symbol, 0);
		rate.Bid = q.Bid;
		rate.Ask = q.Ask;
		return 1;
	}

	private bool memcmp(string str1, int ind, string str2, int count)
	{
		return memcmp(str1.Substring(3), str2, count);
	}

	private bool memcmp(string str1, string str2, int count)
	{
		for (int i = 0; i < count; i++)
		{
			if (i == str1.Length)
			{
				if (str1.Length == str2.Length)
				{
					return true;
				}
				return false;
			}
			if (i == str2.Length)
			{
				if (str1.Length == str2.Length)
				{
					return true;
				}
				return false;
			}
			if (str1[i] != str2[i])
			{
				return false;
			}
		}
		return true;
	}

	private void memcpy(ref string dst, int dstind, string src, int srcind, int count)
	{
		string text = dst.Substring(0, dstind);
		for (int i = 0; i < count && i + srcind < src.Length; i++)
		{
			text += src[i + srcind];
		}
		for (int j = dstind + count; j < dst.Length; j++)
		{
			text += dst[j];
		}
		dst = text;
	}

	private void memcpy(ref string dst, string src, int count)
	{
		string text = "";
		for (int i = 0; i < count && i != src.Length; i++)
		{
			text += src[i];
		}
		for (int j = count; j < dst.Length; j++)
		{
			text += dst[j];
		}
		dst = text;
	}

	internal async Task<bool> UpdateSymbolTick(SymbolInfo sym, TickValues tv, int msTimeout)
	{
		if (await ComputeSymbolTick(sym, tv, msTimeout))
		{
			QC.LastTickValues[sym.Currency] = new TickValues
			{
				Bid = tv.Bid,
				Ask = tv.Ask
			};
			return true;
		}
		if (QC.LastTickValues.TryGetValue(sym.Currency, out var last))
		{
			tv.Bid = last.Bid;
			tv.Ask = last.Ask;
			return true;
		}
		return false;
	}

	private async Task<bool> ComputeSymbolTick(SymbolInfo sym, TickValues tv, int msTimeout)
	{
		string accountCurrency = QC.Symbols.Base.Currency;
		if (accountCurrency == "USC")
		{
			accountCurrency = "USD";
		}
		if (accountCurrency == "EUC")
		{
			accountCurrency = "EUR";
		}
		if (sym.CalcMode == CalculationMode.Forex || sym.CalcMode == CalculationMode.CalcMode5)
		{
			Quote rate2 = new Quote();
			string sym_symbol2 = sym.Currency;
			string cur1 = sym_symbol2;
			string cur3 = "";
			if (memcmp(cur1, accountCurrency, 3))
			{
				Quote quote = await QC.GetQuoteInternal(sym_symbol2, msTimeout);
				if (quote != null)
				{
					tv.Bid = sym.ContractSize / quote.Bid;
					tv.Ask = sym.ContractSize / quote.Ask;
				}
			}
			else if (memcmp(cur1, 3, accountCurrency, 3))
			{
				tv.Bid = sym.ContractSize;
				tv.Ask = sym.ContractSize;
			}
			else
			{
				memcpy(ref cur3, accountCurrency, 3);
				memcpy(ref cur3, 3, cur1, 3, 3);
				memcpy(ref cur3, 6, sym_symbol2, 6, 6);
				if (QC.Symbols.Exist(cur3))
				{
					SymGroup gr = QC.Symbols.GetGroup(cur3);
					if (gr.TradeMode == TradeMode.Disabled || gr.TradeMode == TradeMode.CloseOnly)
					{
						string cur4 = cur3;
						memcpy(ref cur4, 0, cur1, 3, 3);
						memcpy(ref cur4, 3, accountCurrency, 0, 3);
						string symbol = QC.Symbols.ExistStartsWith(cur4);
						if (symbol != null)
						{
							gr = QC.Symbols.GetGroup(symbol);
							if ((gr.TradeMode != 0 || gr.TradeMode != TradeMode.CloseOnly) && await GetTickRate(symbol, rate2, msTimeout) == 1)
							{
								tv.Bid = sym.ContractSize * rate2.Bid;
								tv.Ask = sym.ContractSize * rate2.Ask;
								return true;
							}
						}
					}
				}
				if (await GetTickRate(cur3, rate2, msTimeout) == 1)
				{
					tv.Bid = sym.ContractSize / rate2.Bid;
					tv.Ask = sym.ContractSize / rate2.Ask;
				}
				else
				{
					memcpy(ref cur3, 0, cur1, 3, 3);
					memcpy(ref cur3, 3, accountCurrency, 0, 3);
					if (await GetTickRate(cur3, rate2, msTimeout) == 1)
					{
						tv.Bid = sym.ContractSize * rate2.Bid;
						tv.Ask = sym.ContractSize * rate2.Ask;
					}
					else
					{
						memcpy(ref cur3, "USD", 3);
						memcpy(ref cur3, 3, cur1, 3, 3);
						if (await GetTickRate(cur3, rate2, msTimeout) == 1)
						{
							tv.Bid = sym.ContractSize / rate2.Bid;
							tv.Ask = sym.ContractSize / rate2.Ask;
						}
						else
						{
							memcpy(ref cur3, 0, cur1, 3, 3);
							memcpy(ref cur3, 3, "USD", 0, 3);
							if (await GetTickRate(cur3, rate2, msTimeout) == 1)
							{
								tv.Bid = sym.ContractSize * rate2.Bid;
								tv.Ask = sym.ContractSize * rate2.Ask;
							}
						}
						memcpy(ref cur3, "USD", 3);
						memcpy(ref cur3, 3, accountCurrency, 0, 3);
						if (await GetTickRate(cur3, rate2, msTimeout) == 1)
						{
							tv.Bid *= rate2.Bid;
							tv.Ask *= rate2.Ask;
						}
						else
						{
							memcpy(ref cur3, accountCurrency, 3);
							memcpy(ref cur3, 3, "USD", 0, 3);
							if (await GetTickRate(cur3, rate2, msTimeout) == 1)
							{
								tv.Bid /= rate2.Bid;
								tv.Ask /= rate2.Ask;
							}
						}
					}
				}
			}
			if (QC.Symbols.Base.Currency == "USC" || QC.Symbols.Base.Currency == "EUC")
			{
				tv.Bid *= 100.0;
				tv.Ask *= 100.0;
			}
			return tv.Bid > 0.0 && tv.Bid < double.MaxValue && tv.Ask > 0.0 && tv.Ask < double.MaxValue;
		}
		tv.Ask = (tv.Bid = ((sym.CalcMode == CalculationMode.Futures) ? sym.TickValue : sym.ContractSize));
		if (sym.ProfitCurrency != accountCurrency)
		{
			Quote rate = new Quote();
			string sym_symbol = sym.Currency;
			string cur2 = "";
			memcpy(ref cur2, sym.ProfitCurrency, 3);
			memcpy(ref cur2, 3, accountCurrency, 0, 3);
			if (cur2.Length > 6)
			{
				cur2 = cur2.Substring(0, 6);
			}
			switch (await GetTickRate(cur2, rate, msTimeout))
			{
			case -1:
				return false;
			case 1:
				tv.Bid *= rate.Bid;
				tv.Ask = tv.Bid;
				break;
			default:
				memcpy(ref cur2, accountCurrency, 3);
				memcpy(ref cur2, 3, sym.ProfitCurrency, 0, 3);
				if (cur2.Length > 6)
				{
					cur2 = cur2.Substring(0, 6);
				}
				switch (await GetTickRate(cur2, rate, msTimeout))
				{
				case -1:
					return false;
				case 1:
					tv.Bid /= rate.Bid;
					tv.Ask = tv.Bid;
					break;
				default:
					memcpy(ref cur2, 6, sym_symbol, 6, 6);
					switch (await GetTickRate(cur2, rate, msTimeout))
					{
					case -1:
						return false;
					case 1:
						tv.Bid /= rate.Bid;
						tv.Ask = tv.Bid;
						break;
					default:
						memcpy(ref cur2, sym.ProfitCurrency, 3);
						memcpy(ref cur2, 3, accountCurrency, 0, 3);
						switch (await GetTickRate(cur2, rate, msTimeout))
						{
						case -1:
							return false;
						case 1:
							tv.Bid *= rate.Bid;
							tv.Ask = tv.Bid;
							break;
						default:
							memcpy(ref cur2, "USD", 3);
							memcpy(ref cur2, 3, sym.ProfitCurrency, 0, 3);
							switch (await GetTickRate(cur2, rate, msTimeout))
							{
							case -1:
								return false;
							case 1:
								tv.Bid /= rate.Bid;
								tv.Ask = tv.Bid;
								break;
							default:
								memcpy(ref cur2, sym.ProfitCurrency, 3);
								memcpy(ref cur2, 3, "USD", 0, 3);
								switch (await GetTickRate(cur2, rate, msTimeout))
								{
								case -1:
									return false;
								case 1:
									break;
								default:
									return false;
								}
								tv.Bid *= rate.Bid;
								tv.Ask *= rate.Ask;
								break;
							}
							memcpy(ref cur2, "USD", 3);
							memcpy(ref cur2, 3, accountCurrency, 0, 3);
							switch (await GetTickRate(cur2, rate, msTimeout))
							{
							case -1:
								return false;
							case 1:
								tv.Bid *= rate.Bid;
								tv.Ask *= rate.Ask;
								break;
							default:
								memcpy(ref cur2, accountCurrency, 3);
								memcpy(ref cur2, 3, "USD", 0, 3);
								switch (await GetTickRate(cur2, rate, msTimeout))
								{
								case -1:
									return false;
								case 1:
									break;
								default:
									return false;
								}
								tv.Bid /= rate.Bid;
								tv.Ask /= rate.Ask;
								break;
							}
							break;
						}
						break;
					}
					break;
				}
				break;
			}
		}
		if (QC.Symbols.Base.Currency == "USC" || QC.Symbols.Base.Currency == "EUC")
		{
			tv.Bid *= 100.0;
			tv.Ask *= 100.0;
		}
		return tv.Bid > 0.0 && tv.Bid < double.MaxValue && tv.Ask > 0.0 && tv.Ask < double.MaxValue;
	}
}
