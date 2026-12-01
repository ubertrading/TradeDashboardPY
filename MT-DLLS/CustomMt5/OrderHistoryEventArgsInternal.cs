using System.Collections.Concurrent;

namespace mtapi.mt5;

public class OrderHistoryEventArgsInternal
{
	public ConcurrentDictionary<long, Order> Orders;

	public ConcurrentDictionary<long, DealInternal> InternalDeals;

	public ConcurrentDictionary<long, OrderInternal> InternalOrders;

	public int Action;
}
