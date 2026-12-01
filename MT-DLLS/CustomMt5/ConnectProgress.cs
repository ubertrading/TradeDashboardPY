namespace mtapi.mt5;

public enum ConnectProgress
{
	SendLogin,
	SendAccountPassword,
	AcceptAuthorized,
	RequestTradeInfo,
	Connected,
	Exception,
	Disconnect
}
