namespace mtapi.mt5;

public enum UpdateType
{
	Unknown,
	PendingClose,
	MarketOpen,
	PendingOpen,
	MarketClose,
	PartialClose,
	Started,
	Filled,
	Cancelling,
	MarketModify,
	PendingModify,
	OnStopLoss,
	OnTakeProfit,
	OnStopOut,
	Balance,
	Expired,
	Rejected,
	MarketCloseBy,
	PartialFill,
	Credit
}
