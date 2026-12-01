namespace mtapi.mt5.Internal;

internal class TradesInfo
{
	public ulong m_nLogin = 0uL;

	private string s8 = new string(new char[16]);

	public int m_nDigits = 0;

	private string s1C = new string(new char[36]);

	public double m_dBalance = 0.0;

	public double m_dCredit = 0.0;

	public double m_dCommission = 0.0;

	public double m_dBlocked = 0.0;

	private string s60 = new string(new char[24]);

	public double m_dMargin;

	public double m_dMarginFree = 0.0;

	public double m_dMarginLevel = 0.0;

	public int m_nLeverage;

	public double m_dMarginInitial = 0.0;

	public double m_dMarginMaintenance = 0.0;

	private string sA8 = new string(new char[16]);

	public double m_dOrderProfit = 0.0;

	public double m_dSwap = 0.0;

	public double m_dOrderCommission = 0.0;

	public double m_dProfit = 0.0;

	public double m_dEquity = 0.0;

	public double m_dAssets;

	public double m_dLiabilities;

	public double m_dCollateral;

	private string sF8 = new string(new char[136]);

	private string s184 = new string(new char[316]);

	private string s2CC = new string(new char[88]);
}
