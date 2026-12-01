using System;
using System.Collections.Generic;

namespace mtapi.mt5;

public class Pagination
{
	public DateTime Created = DateTime.Now;

	public int OrdersPerPage { get; private set; }

	public List<Order> Orders { get; private set; }

	public Pagination(List<Order> orders, int ordersPerPage)
	{
		Orders = orders;
		OrdersPerPage = ordersPerPage;
	}

	public int PagesCount()
	{
		if (Orders.Count % OrdersPerPage == 0)
		{
			return Orders.Count / OrdersPerPage;
		}
		return Orders.Count / OrdersPerPage + 1;
	}

	public List<Order> GetPage(int pageIndex)
	{
		List<Order> list = new List<Order>();
		int num = 0;
		while (list.Count < OrdersPerPage && pageIndex * OrdersPerPage + num < Orders.Count)
		{
			list.Add(Orders[pageIndex * OrdersPerPage + num]);
			num++;
		}
		return list;
	}
}
