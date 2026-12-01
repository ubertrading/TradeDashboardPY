using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace mtapi.mt5;

internal class OrderHistory
{
	private Logger Log;

	private readonly MT5API Api;

	internal OrderHistory(MT5API api, Logger log)
	{
		Log = log;
		Api = api;
	}

	internal async Task Request(DateTime from, DateTime to, DealInternal[] partialResponse, DealInternal[] exist)
	{
		int partialResponseCount = 0;
		long partialReponseMaxTime = 0L;
		if (partialResponse != null)
		{
			partialResponseCount = partialResponse.Length;
			foreach (DealInternal item in partialResponse)
			{
				if (item.HistoryTime > partialReponseMaxTime)
				{
					partialReponseMaxTime = item.HistoryTime;
				}
			}
			for (int j = 0; j < partialResponse.Length; j++)
			{
				_ = partialResponse[j];
			}
		}
		if (exist != null)
		{
			for (int k = 0; k < exist.Length; k++)
			{
				_ = exist[k];
			}
		}
		OutBuf buf = new OutBuf();
		buf.ByteToBuffer(33);
		buf.LongLongToBuffer(ConvertTo.Long(from));
		buf.LongLongToBuffer(ConvertTo.Long(to));
		if (partialResponseCount > 0)
		{
			buf.LongToBuffer(1u);
			buf.LongLongToBuffer(ConvertTo.Long(from));
			buf.LongLongToBuffer(ConvertTo.Long(to));
			buf.LongLongToBuffer(partialReponseMaxTime);
			buf.LongToBuffer((uint)partialResponseCount);
			buf.LongToBuffer(0u);
			buf.LongToBuffer(0u);
			buf.LongToBuffer(0u);
		}
		else
		{
			buf.LongToBuffer(0u);
		}
		await Api.Connection.SendPacket(101, buf);
	}

	internal async Task RequestPending(DateTime from, DateTime to, int existCount = 0, long historyTime = 0L)
	{
		OutBuf buf = new OutBuf();
		buf.ByteToBuffer(32);
		buf.LongLongToBuffer(ConvertTo.Long(from));
		buf.LongLongToBuffer(ConvertTo.Long(to));
		if (existCount > 0)
		{
			buf.LongToBuffer(1u);
			buf.LongLongToBuffer(ConvertTo.Long(from));
			buf.LongLongToBuffer(ConvertTo.Long(to));
			buf.LongLongToBuffer(historyTime);
			buf.LongToBuffer((uint)existCount);
			buf.LongToBuffer(0u);
			buf.LongToBuffer(0u);
			buf.LongToBuffer(0u);
		}
		else
		{
			buf.LongToBuffer(0u);
		}
		await Api.Connection.SendPacket(101, buf);
	}

	internal void Parse(InBuf buf)
	{
		byte b = buf.Byte();
		switch (b)
		{
		case 32:
		{
			OrderInternal[] source = Parse<OrderInternal>(buf);
			OrderHistoryEventArgs orderHistoryEventArgs2 = new OrderHistoryEventArgs();
			orderHistoryEventArgs2.Orders = new List<Order>();
			orderHistoryEventArgs2.InternalDeals = new List<DealInternal>();
			orderHistoryEventArgs2.InternalOrders = source.ToList();
			Api.OnOrderHisotyCall(orderHistoryEventArgs2);
			break;
		}
		case 33:
		{
			int action = 0;
			Dictionary<long, ConcurrentDictionary<long, DealInternal>> dictionary = ParseDeals(buf, ref action);
			List<Order> list = new List<Order>();
			foreach (KeyValuePair<long, ConcurrentDictionary<long, DealInternal>> item in dictionary)
			{
				foreach (DealInternal value2 in item.Value.Values)
				{
					if (value2.Type == DealType.Balance || value2.Type == DealType.Credit)
					{
						list.Add(new Order(value2, Api));
					}
				}
				if (item.Value.Count > 1 && item.Key != 0L && item.Value.First().Value.Type != DealType.Balance)
				{
					list.Add(new Order(item.Value.Values.ToArray(), Api));
				}
				if (item.Value.Count != 1)
				{
					continue;
				}
				DealInternal value = item.Value.First().Value;
				if (value.Type == DealType.Balance || value.Type == DealType.Credit)
				{
					continue;
				}
				if (value.Type == DealType.DealBuy || value.Type == DealType.DealSell)
				{
					if (value.Direction == Direction.Out || value.Direction == Direction.OutBy)
					{
						list.Add(new Order(item.Value.Values.ToArray(), Api));
					}
				}
				else
				{
					list.Add(new Order(value, Api));
				}
			}
			OrderHistoryEventArgs orderHistoryEventArgs = new OrderHistoryEventArgs();
			orderHistoryEventArgs.Action = action;
			foreach (Order item2 in list)
			{
				if (item2.DealType == DealType.Balance)
				{
					item2.CloseTime = item2.OpenTime;
				}
			}
			orderHistoryEventArgs.Orders = list;
			List<DealInternal> list2 = new List<DealInternal>();
			foreach (KeyValuePair<long, ConcurrentDictionary<long, DealInternal>> item3 in dictionary)
			{
				list2.AddRange(item3.Value.Values);
			}
			orderHistoryEventArgs.InternalDeals = list2;
			orderHistoryEventArgs.InternalOrders = new List<OrderInternal>();
			Api.OnOrderHisotyCall(orderHistoryEventArgs);
			break;
		}
		default:
			throw new Exception("Unknown Trade Parse Cmd = 0x" + b.ToString("X"));
		}
	}

	private T[] Parse<T>(InBuf buf) where T : FromBufReader, new()
	{
		int num = buf.Int();
		int num2 = buf.Int();
		List<T> list = new List<T>();
		for (int i = 0; i < num2; i++)
		{
			DateTime dateTime = ConvertTo.DateTime(buf.Long());
			int num3 = buf.Int();
			if (num3 != 1 && num3 != 4)
			{
				list.AddRange(ParseReceivedData<T>(num3, buf, out var _));
			}
		}
		return list.ToArray();
	}

	private Dictionary<long, ConcurrentDictionary<long, DealInternal>> ParseDeals(InBuf buf, ref int action)
	{
		int num = buf.Int();
		int num2 = buf.Int();
		Dictionary<long, ConcurrentDictionary<long, DealInternal>> dictionary = new Dictionary<long, ConcurrentDictionary<long, DealInternal>>();
		for (int i = 0; i < num2; i++)
		{
			DateTime dateTime = ConvertTo.DateTime(buf.Long());
			action = buf.Int();
			if (action == 1)
			{
				continue;
			}
			if (action == 4)
			{
			}
			if (dictionary == null)
			{
				dictionary = ParseReceivedDeals(action, buf);
				continue;
			}
			foreach (KeyValuePair<long, ConcurrentDictionary<long, DealInternal>> item in ParseReceivedDeals(action, buf))
			{
				if (!dictionary.ContainsKey(item.Key))
				{
					dictionary.Add(item.Key, item.Value);
					continue;
				}
				foreach (KeyValuePair<long, DealInternal> item2 in item.Value)
				{
					dictionary[item.Key].TryAdd(item2.Key, item2.Value);
				}
			}
		}
		return dictionary;
	}

	private Dictionary<long, ConcurrentDictionary<long, DealInternal>> ParseReceivedDeals(int action, InBuf buf)
	{
		if (action == 0)
		{
			int num = buf.Int();
			long[] array = new long[num];
			for (int i = 0; i < num; i++)
			{
				array[i] = buf.Long();
			}
			if (Api.Connection != null && Api.Connection.TradeBuild <= 1892)
			{
				throw new NotImplementedException("TradeBuild <= 1892");
			}
			Dictionary<long, ConcurrentDictionary<long, DealInternal>> result = buf.ArrayDeal();
			buf.Bytes(16);
			return result;
		}
		Msg msg = (Msg)buf.Int();
		return buf.ArrayDeal();
	}

	private T[] ParseReceivedData<T>(int action, InBuf buf, out long[] tickets) where T : FromBufReader, new()
	{
		if (action == 0)
		{
			int num = buf.Int();
			tickets = new long[num];
			for (int i = 0; i < num; i++)
			{
				tickets[i] = buf.Long();
			}
			if (Api.Connection != null && Api.Connection.TradeBuild <= 1892)
			{
				throw new NotImplementedException("TradeBuild <= 1892");
			}
			T[] result = buf.Array<T>();
			buf.Bytes(16);
			return result;
		}
		Msg msg = (Msg)buf.Int();
		T[] result2 = buf.Array<T>();
		tickets = new long[0];
		return result2;
	}

	private DealInternal LoadDeal(InBuf buf)
	{
		if (Api.Connection != null && Api.Connection.TradeBuild <= 1892)
		{
			throw new NotImplementedException("TradeBuild <= 1892");
		}
		return buf.Struct<DealInternal>();
	}
}
