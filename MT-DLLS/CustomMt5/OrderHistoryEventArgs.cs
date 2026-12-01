using System.Collections.Generic;

namespace mtapi.mt5;

public class OrderHistoryEventArgs
{
	public List<Order> Orders;

	public List<DealInternal> InternalDeals;

	public List<OrderInternal> InternalOrders;

	public int Action;

	public bool PartialResponse => Action == 14;
}
