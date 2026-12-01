namespace mtapi.mt5;

public struct TimesAndSalesHistoryEventArgs
{
	public string Symbol;

	public TimesAndSalesRecord[] Records;

	public bool Completed;
}
