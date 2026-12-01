using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace mtapi.mt5;

internal class AccountLoader
{
	private Logger Log;

	private MT5API QuoteClient;

	private CmdHandler CmdHandler;

	private Connection Connection;

	private bool sawSymbols;

	private static readonly ConcurrentDictionary<string, ServerRec> ServerRecCache = new ConcurrentDictionary<string, ServerRec>();

	internal AccountLoader(MT5API qc, CmdHandler cmdHandler, Connection connection)
	{
		Log = new Logger(this);
		QuoteClient = qc;
		CmdHandler = cmdHandler;
		Connection = connection;
		if (QuoteClient.Symbols.Groups == null)
		{
			QuoteClient.Symbols.Groups = new ConcurrentDictionary<string, SymGroup>();
		}
		QuoteClient.Symbols.FloatingLeverage = null;
		if (QuoteClient.Symbols.Sessions == null)
		{
			QuoteClient.Symbols.Sessions = new ConcurrentDictionary<string, SymbolSessions>();
		}
	}

	internal void Parse(InBufAccLoad buf)
	{
		try
		{
			Msg msg = (Msg)buf.Int();
			if (msg != 0)
			{
				throw new Exception("Account info parse status = " + msg);
			}
			ConcurrentDictionary<long, Order> concurrentDictionary = new ConcurrentDictionary<long, Order>();
			if (Connection.Fb80Mode && QuoteClient.Account == null)
			{
				QuoteClient.Account = new AccountRec
				{
					Login = QuoteClient.User
				};
			}
			bool flag = false;
			try
			{
				while (buf.hasData)
				{
					byte b = buf.Byte();
					int num = 0;
					if (b == 0)
					{
						while (buf.hasData && b == 0)
						{
							try
							{
								b = buf.Byte();
								num++;
							}
							catch (Exception)
							{
								b = 0;
								break;
							}
						}
						if (b == 0)
						{
							Log.trace($"[AccountLoader] Skipped {num} zeroes, end of data reached");
							break;
						}
					}
					Log.trace($"[AccountLoader] Processing cmd byte: {b} (0x{b:X2})");
					switch (b)
					{
					case 7:
						LoadSymbols(buf);
						LoadSymbolSets(buf);
						flag = true;
						break;
					case 17:
						LoadTickers(buf);
						break;
					case 23:
						QuoteClient.ServerDetails = LoadServer(buf);
						RememberServerRec();
						break;
					case 24:
					{
						MailRecipient[] array = LoadMailRecepients(buf);
						break;
					}
					case 31:
						OpenedClosedOrders.Add(LoadOrders(buf), QuoteClient, concurrentDictionary);
						break;
					case 36:
						OpenedClosedOrders.Add(LoadDeals(buf), QuoteClient, concurrentDictionary);
						break;
					case 37:
						QuoteClient.Account = LoadAccount(buf);
						if (Connection.Fb80Mode)
						{
							buf.LoadFinish = true;
						}
						break;
					case 40:
						LoadSpreads(buf);
						break;
					case 103:
						LoadSubscriptions(buf);
						break;
					case 105:
					{
						Log.trace("LoadSubscriptionCategories");
						int num2 = buf.Int();
						buf.Bytes(128 * num2);
						break;
					}
					case 120:
						LoadPayments(buf);
						break;
					case 121:
						LoadPayments2(buf);
						break;
					case 128:
						LoadPayments2(buf);
						break;
					case 132:
						LoadSomeAccountData(buf);
						break;
					case 139:
						UpdateSignalSubscription(buf);
						break;
					default:
						Log.trace($"[AccountLoader] UNHANDLED cmd byte: {b} (0x{b:X2}) at ind={buf.CurrentIndex}");
						break;
					}
				}
			}
			catch (Exception ex)
			{
				Log.trace($"[AccountLoader] Exception caught in Parse: {ex}");
			}
			RestoreServerRecIfMissing();
			if (concurrentDictionary.Count > 0 || QuoteClient.Orders.Opened.Count == 0)
			{
				QuoteClient.Orders.Opened = concurrentDictionary;
			}
			if (Connection.Fb80Mode && QuoteClient.Account == null && (flag || sawSymbols))
			{
				QuoteClient.Account = new AccountRec
				{
					Login = QuoteClient.User
				};
				Log.trace("fb80: synthesized minimal account (MetaQuotes account not on wire) to allow trading");
			}
			CmdHandler.GotAccountInfo = true;
			CmdHandler.GotAccountInfoTime = DateTime.Now;
		}
		catch (Exception ex2)
		{
			CmdHandler.AccountLoaderException = ex2;
			QuoteClient.OnConnectCall(ex2, ConnectProgress.Exception);
		}
		finally
		{
			buf.Buf = null;
		}
	}

	private string ServerRecKey()
	{
		return (QuoteClient.Server ?? (QuoteClient.Host + ":" + QuoteClient.Port)).Trim().ToLowerInvariant();
	}

	private void RememberServerRec()
	{
		ServerRec key = QuoteClient.ServerDetails.Key;
		if (key != null && !string.IsNullOrEmpty(key.ServerName))
		{
			ServerRecCache[ServerRecKey()] = key;
		}
	}

	private void RestoreServerRecIfMissing()
	{
		KeyValuePair<ServerRec, KeyValuePair<AccessInfo, AddressRec[]>[]> serverDetails = QuoteClient.ServerDetails;
		if ((serverDetails.Key == null || string.IsNullOrEmpty(serverDetails.Key.ServerName)) && ServerRecCache.TryGetValue(ServerRecKey(), out var value))
		{
			QuoteClient.ServerDetails = new KeyValuePair<ServerRec, KeyValuePair<AccessInfo, AddressRec[]>[]>(value, serverDetails.Value);
			Log.trace("Server record not received in this config, restored cached time zone " + value.TimeZone + " DST " + value.DST);
		}
	}

	private void UpdateSignalSubscription(InBuf buf)
	{
		Log.trace("UpdateSignalSubscription");
		buf.Bytes(16);
	}

	private void LoadPayments2(InBuf buf)
	{
		Log.trace("LoadPayments2");
		int num = buf.Int();
		for (int i = 0; i < num; i++)
		{
			buf.Bytes(20);
			int count = buf.Int();
			buf.Bytes(104);
			buf.Bytes(count);
		}
	}

	private void LoadPayments3(InBuf buf)
	{
		int num = buf.Int();
		for (int i = 0; i < num; i++)
		{
			buf.Bytes(20);
			int count = buf.Int();
			buf.Bytes(104);
			buf.Bytes(count);
		}
	}

	private void LoadSomeAccountData(InBuf buf)
	{
		Log.trace("LoadAccountData");
		buf.Bytes(3084);
		int num = buf.Int();
		for (int i = 0; i < num; i++)
		{
			buf.Bytes(1288);
		}
	}

	private void LoadSubscriptions(InBuf buf)
	{
		Log.trace("LoadSubscriptions");
		Msg msg = (Msg)buf.Int();
		switch (msg)
		{
		case Msg.OK:
			break;
		default:
			throw new Exception(msg.ToString());
		case Msg.DONE:
		{
			int num = buf.Int();
			List<long> list = new List<long>(num);
			long num2 = 0L;
			for (int i = 0; i < num; i++)
			{
				byte[] value = buf.Bytes(1240);
				long num3 = BitConverter.ToInt64(value, 0);
				long item = BitConverter.ToInt64(value, 8);
				list.Add(item);
				if (num3 > num2)
				{
					num2 = num3;
				}
				int count = buf.Int();
				buf.Bytes(count);
				int num4 = buf.Int();
				for (int j = 0; j < num4; j++)
				{
					buf.Bytes(256);
				}
				num4 = buf.Int();
				for (int k = 0; k < num4; k++)
				{
					buf.Bytes(256);
				}
				num4 = buf.Int();
				for (int l = 0; l < num4; l++)
				{
					buf.Bytes(292);
				}
				num4 = buf.Int();
				for (int m = 0; m < num4; m++)
				{
					buf.Bytes(292);
				}
			}
			num = buf.Int();
			buf.Bytes(num * 8);
			buf.Bytes(16);
			if (list.Count > 0)
			{
				QuoteClient.Symbols.SubIds = list;
				QuoteClient.Symbols.SubMaxTime = num2;
				SymHashCache.SaveSubs(QuoteClient, list, num2);
			}
			break;
		}
		}
	}

	private void LoadPayments(InBuf buf)
	{
		Log.trace("LoadPayments");
		int num = buf.Int();
		for (int i = 0; i < num; i++)
		{
			buf.Bytes(776);
			int num2 = buf.Int();
			if (num2 == 0)
			{
				num2 = buf.Int();
			}
			buf.Bytes(num2);
			int num3 = buf.Int();
			for (int j = 0; j < num3; j++)
			{
				buf.Bytes(528);
			}
			num3 = buf.Int();
			for (int k = 0; k < num3; k++)
			{
				buf.Bytes(208);
			}
			num3 = buf.Int();
			for (int l = 0; l < num3; l++)
			{
				buf.Bytes(112);
			}
		}
	}

	private void LoadSpreads(InBuf buf)
	{
		Log.trace("LoadSpreads");
		Msg msg = (Msg)buf.Int();
		switch (msg)
		{
		case Msg.OK:
			break;
		default:
			throw new Exception(msg.ToString());
		case Msg.DONE:
		{
			int num = buf.Int();
			for (int i = 0; i < num; i++)
			{
				LoadSpread(buf);
			}
			LoadRemoveList(buf);
			break;
		}
		}
	}

	private void LoadSpread(InBuf buf)
	{
		SpreadInfo spreadInfo = buf.Struct<SpreadInfo>();
		int num = buf.Int();
		SpreadData[] array = new SpreadData[num];
		for (int i = 0; i < num; i++)
		{
			array[i] = buf.Struct<SpreadData>();
		}
		num = buf.Int();
		SpreadData[] array2 = new SpreadData[num];
		for (int j = 0; j < num; j++)
		{
			array2[j] = buf.Struct<SpreadData>();
		}
	}

	private AccountRec LoadAccount(InBuf buf)
	{
		return buf.Struct<AccountRec>();
	}

	private List<DealInternal> LoadDeals(InBuf buf)
	{
		Log.trace("LoadDeals");
		int num = buf.Int();
		int num2 = buf.Int();
		List<DealInternal> list = new List<DealInternal>();
		for (int i = 0; i < num2; i++)
		{
			if (Connection.TradeBuild < 1891)
			{
				throw new NotImplementedException();
			}
			DealInternal item = buf.Struct<DealInternal>();
			list.Add(item);
		}
		return list;
	}

	private List<OrderInternal> LoadOrders(InBuf buf)
	{
		Log.trace("LoadOrders");
		int num = buf.Int();
		int num2 = buf.Int();
		List<OrderInternal> list = new List<OrderInternal>();
		for (int i = 0; i < num2; i++)
		{
			if (Connection.TradeBuild < 1891)
			{
				throw new NotImplementedException();
			}
			OrderInternal item = buf.Struct<OrderInternal>();
			list.Add(item);
		}
		return list;
	}

	private MailRecipient[] LoadMailRecepients(InBuf buf)
	{
		Log.trace("LoadMailRecepients");
		return buf.Array<MailRecipient>();
	}

	internal KeyValuePair<ServerRec, KeyValuePair<AccessInfo, AddressRec[]>[]> LoadServer(InBuf buf)
	{
		Log.trace("LoadServer");
		ServerRec key = buf.Struct<ServerRec>();
		int num = buf.Int();
		List<KeyValuePair<AccessInfo, AddressRec[]>> list = new List<KeyValuePair<AccessInfo, AddressRec[]>>();
		for (int i = 0; i < num; i++)
		{
			list.Add(LoadAccess(buf));
		}
		return new KeyValuePair<ServerRec, KeyValuePair<AccessInfo, AddressRec[]>[]>(key, list.ToArray());
	}

	internal KeyValuePair<AccessInfo, AddressRec[]> LoadAccess(InBuf buf)
	{
		AccessInfo key = buf.Struct<AccessInfo>();
		int num = buf.Int();
		List<AddressRec> list = new List<AddressRec>();
		for (int i = 0; i < num; i++)
		{
			list.Add(buf.Struct<AddressRec>());
		}
		return new KeyValuePair<AccessInfo, AddressRec[]>(key, list.ToArray());
	}

	private void LoadTickers(InBuf buf)
	{
		int num = buf.Int();
		Log.trace($"[AccountLoader] LoadTickers count={num}, ind={buf.CurrentIndex}");
		if (Connection.SymBuild <= 1036)
		{
			throw new NotImplementedException();
		}
		buf.Bytes(num * 90);
		Log.trace($"[AccountLoader] LoadTickers done, ind={buf.CurrentIndex}");
	}

	private void LoadSymbols(InBuf buf)
	{
		Log.trace("LoadSymbols");
		buf.SymBuild = Connection.SymBuild;
		LoadSymBase(buf);
		if (Connection.SymBuild >= 4072)
		{
			LoadLeveargeBase(buf, QuoteClient.Symbols, Log);
		}
		Msg msg = (Msg)buf.Int();
		switch (msg)
		{
		case Msg.OK:
			Log.trace("DeleteDuplicatedSymbols");
			break;
		default:
			throw new Exception(msg.ToString());
		case Msg.DONE:
		{
			if (Connection.SymBuild <= 1891)
			{
				throw new NotImplementedException("SymBuild <= 1891");
			}
			int num = buf.Int();
			if (num > 0)
			{
				sawSymbols = true;
			}
			if (num > 0)
			{
				QuoteClient.Symbols.BeginWrite();
			}
			try
			{
				if (QuoteClient.Symbols.Infos == null)
				{
					QuoteClient.Symbols.Infos = new ConcurrentDictionary<string, SymbolInfo>();
					QuoteClient.Symbols.InfosById = new ConcurrentDictionary<int, SymbolInfo>();
				}
				if (QuoteClient.Symbols.Groups == null)
				{
					QuoteClient.Symbols.Groups = new ConcurrentDictionary<string, SymGroup>();
				}
				if (QuoteClient.Symbols.Sessions == null)
				{
					QuoteClient.Symbols.Sessions = new ConcurrentDictionary<string, SymbolSessions>();
				}
				List<long> list = new List<long>();
				Dictionary<long, long> dictionary = new Dictionary<long, long>();
				long num2 = 0L;
				if (SymHashCache.Load(QuoteClient, out var pairs, out var maxUpdateTime))
				{
					num2 = maxUpdateTime;
					for (int i = 0; i + 1 < pairs.Count; i += 2)
					{
						long num3 = pairs[i];
						if (!dictionary.ContainsKey(num3))
						{
							list.Add(num3);
						}
						dictionary[num3] = pairs[i + 1];
					}
				}
				try
				{
					for (int j = 0; j < num; j++)
					{
						SymbolInfo symbolInfo = UDT.ReadStruct<SymbolInfo>(buf);
						QuoteClient.Symbols.Infos[symbolInfo.Currency] = symbolInfo;
						QuoteClient.Symbols.InfosById[symbolInfo.Id] = symbolInfo;
						if (!dictionary.ContainsKey(symbolInfo.Id))
						{
							list.Add(symbolInfo.Id);
						}
						dictionary[symbolInfo.Id] = symbolInfo.UpdateTime;
						if (symbolInfo.UpdateTime > num2)
						{
							num2 = symbolInfo.UpdateTime;
						}
						SymGroup value = UDT.ReadStruct<SymGroup>(buf);
						QuoteClient.Symbols.Groups[symbolInfo.Currency] = value;
						QuoteClient.Symbols.Sessions[symbolInfo.Currency] = LoadSessions(buf);
						SymTicks symTicks = UDT.ReadStruct<SymTicks>(buf);
					}
				}
				catch
				{
					List<long> list2 = new List<long>(list.Count * 2);
					foreach (long item in list)
					{
						list2.Add(item);
						list2.Add(dictionary[item]);
					}
					QuoteClient.Symbols.HashPairs = list2;
					QuoteClient.Symbols.MaxUpdateTime = num2;
					if (list.Count > 0)
					{
						SymHashCache.Save(QuoteClient, list2, num2);
					}
					throw;
				}
				List<long> list3 = new List<long>(list.Count * 2);
				foreach (long item2 in list)
				{
					list3.Add(item2);
					list3.Add(dictionary[item2]);
				}
				QuoteClient.Symbols.HashPairs = list3;
				QuoteClient.Symbols.MaxUpdateTime = num2;
				if (list.Count > 0)
				{
					SymHashCache.Save(QuoteClient, list3, num2);
				}
			}
			finally
			{
				if (num > 0)
				{
					QuoteClient.Symbols.EndWrite();
				}
			}
			LoadRemoveList(buf);
			break;
		}
		}
	}

	private void LoadRemoveList(InBuf buf)
	{
		int num = buf.Int();
		int[] array = new int[num];
		for (int i = 0; i < num; i++)
		{
			array[i] = buf.Int();
		}
	}

	private void LoadSymbolSets(InBuf buf)
	{
		Msg msg = (Msg)buf.Int();
		switch (msg)
		{
		case Msg.OK:
			break;
		default:
			throw new Exception(msg.ToString());
		case Msg.DONE:
		{
			int num = buf.Int();
			List<long> list = new List<long>(num);
			for (int i = 0; i < num; i++)
			{
				SymbolSet symbolSet = UDT.ReadStruct<SymbolSet>(buf);
				list.Add(symbolSet.UpdateTime);
			}
			if (num > 0)
			{
				List<long> times;
				int num2 = (SymHashCache.LoadSymSets(QuoteClient, out times) ? times.Count : 0);
				if (num >= num2)
				{
					QuoteClient.Symbols.SymSetTimes = list;
					SymHashCache.SaveSymSets(QuoteClient, list);
				}
			}
			break;
		}
		}
	}

	internal static SymbolSessions LoadSessions(InBuf buf)
	{
		List<Session>[] array = new List<Session>[7];
		List<Session>[] array2 = new List<Session>[7];
		for (int i = 0; i < 7; i++)
		{
			int num = buf.Int();
			if (num > 16)
			{
				throw new Exception("Invalid session count: " + num);
			}
			array[i] = new List<Session>();
			for (int j = 0; j < num; j++)
			{
				Session item = UDT.ReadStruct<Session>(buf);
				array[i].Add(item);
			}
			num = buf.Int();
			if (num > 16)
			{
				throw new Exception("Invalid session count: " + num);
			}
			array2[i] = new List<Session>();
			for (int k = 0; k < num; k++)
			{
				Session item2 = UDT.ReadStruct<Session>(buf);
				array2[i].Add(item2);
			}
		}
		return new SymbolSessions
		{
			Quotes = array,
			Trades = array2
		};
	}

	private void LoadSymBase(InBuf buf)
	{
		short symBuild = Connection.SymBuild;
		if (symBuild <= 1495)
		{
			throw new NotImplementedException("SymBuild: " + Connection.SymBuild);
		}
		if (symBuild <= 1613)
		{
			throw new NotImplementedException("SymBuild: " + Connection.SymBuild);
		}
		if (symBuild <= 1891)
		{
			throw new NotImplementedException("SymBuild: " + Connection.SymBuild);
		}
		if (symBuild <= 2017)
		{
			LoadBuild2017(buf);
		}
		else if (symBuild <= 2124)
		{
			LoadBuild2124(buf);
		}
		else if (symBuild <= 2204)
		{
			LoadBuild2204(buf);
		}
		else if (symBuild <= 2204)
		{
			LoadBuild2204(buf);
		}
		else
		{
			LoadLastBuild(buf);
		}
	}

	private void LoadLastBuild(InBuf buf)
	{
		QuoteClient.Symbols.Base = UDT.ReadStruct<SymBaseInfo>(buf);
		int num = buf.Int();
		SymGroup[] array = new SymGroup[num];
		for (int i = 0; i < num; i++)
		{
			SymGroup symGroup = UDT.ReadStruct<SymGroup>(buf);
			array[i] = symGroup;
		}
		QuoteClient.Symbols.SymGroups = array;
		num = buf.Int();
		ComissionInfo[] array2 = new ComissionInfo[num];
		for (int j = 0; j < num; j++)
		{
			ComissionInfo comissionInfo = UDT.ReadStruct<ComissionInfo>(buf);
			comissionInfo.Comissions = buf.Array<Comission>();
			array2[j] = comissionInfo;
		}
		QuoteClient.Symbols.Comissions = array2;
	}

	private void LoadBuild2124(InBuf buf)
	{
		QuoteClient.Symbols.Base = UDT.ReadStruct<SymBaseInfo>(buf);
		int num = buf.Int();
		SymGroup[] array = new SymGroup[num];
		for (int i = 0; i < num; i++)
		{
			SymGroup symGroup = UDT.ReadStruct<SymGroup>(buf);
			array[i] = symGroup;
		}
		QuoteClient.Symbols.SymGroups = array;
		num = buf.Int();
		if (num > 0)
		{
			Log.trace("vSymXX count > 0");
		}
		for (int j = 0; j < num; j++)
		{
			LoadSymXX(buf);
		}
	}

	private void LoadBuild2204(InBuf buf)
	{
		QuoteClient.Symbols.Base = UDT.ReadStruct<SymBaseInfo>(buf);
		int num = buf.Int();
		SymGroup[] array = new SymGroup[num];
		for (int i = 0; i < num; i++)
		{
			SymGroup symGroup = UDT.ReadStruct<SymGroup>(buf);
			array[i] = symGroup;
		}
		QuoteClient.Symbols.SymGroups = array;
		num = buf.Int();
		if (num > 0)
		{
			Log.trace("vSymXX count > 0");
		}
		for (int j = 0; j < num; j++)
		{
			LoadSymXX(buf);
		}
	}

	private void LoadBuild2017(InBuf buf)
	{
		QuoteClient.Symbols.Base = UDT.ReadStruct<SymBaseInfo>(buf);
		int num = buf.Int();
		SymGroup[] array = new SymGroup[num];
		for (int i = 0; i < num; i++)
		{
			SymGroup symGroup = UDT.ReadStruct<SymGroup>(buf);
			array[i] = symGroup;
		}
		QuoteClient.Symbols.SymGroups = array;
		num = buf.Int();
		if (num > 0)
		{
			Log.trace("vSymXX count > 0");
		}
		for (int j = 0; j < num; j++)
		{
			LoadSymXX(buf);
		}
	}

	private void LoadSymXX(InBuf buf)
	{
		buf.Bytes(908);
		int num = buf.Int();
		for (int i = 0; i < num; i++)
		{
			buf.Bytes(160);
		}
	}

	internal static void LoadLeveargeBase(InBuf buf, Symbols symbols, Logger log = null)
	{
		buf.Bytes(656);
		int num = buf.Int();
		if (num < 0 || num > 1024)
		{
			throw new InvalidDataException("Invalid floating leverage record count: " + num);
		}
		List<FloatingLeverageRule> list = new List<FloatingLeverageRule>();
		for (int i = 0; i < num; i++)
		{
			FloatingLeverageRule floatingLeverageRule = UDT.ReadStruct<FloatingLeverageRule>(buf);
			int num2 = buf.Int();
			if (num2 < 0 || num2 > 1024)
			{
				throw new InvalidDataException("Invalid floating leverage tier count: " + num2);
			}
			floatingLeverageRule.Tiers = new FloatingLeverageTier[num2];
			for (int j = 0; j < num2; j++)
			{
				floatingLeverageRule.Tiers[j] = UDT.ReadStruct<FloatingLeverageTier>(buf);
			}
			if (Array.Exists(floatingLeverageRule.Tiers, (FloatingLeverageTier t) => !t.IsValid))
			{
				log?.warn("Floating leverage rule '" + floatingLeverageRule.Name + "' has an invalid tier");
			}
			if (SpecificCurrency.Is(floatingLeverageRule.Currency))
			{
				floatingLeverageRule.MarginDigits = SpecificCurrency.Digits(floatingLeverageRule.Currency);
			}
			floatingLeverageRule.MarginDigits = Math.Max(0, Math.Min(floatingLeverageRule.MarginDigits, 11));
			floatingLeverageRule.Tiers = (from t in floatingLeverageRule.Tiers
				orderby t.Lower, t.Upper
				select t).ToArray();
			list.Add(floatingLeverageRule);
		}
		FloatingLeverageTable floatingLeverageTable = (symbols.FloatingLeverage = new FloatingLeverageTable(list));
		if (list.Count != 0)
		{
			log?.debug(floatingLeverageTable.Describe());
		}
	}
}
