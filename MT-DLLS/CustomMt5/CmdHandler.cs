using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace mtapi.mt5;

internal class CmdHandler
{
	private class PartialPacket
	{
		public readonly MemoryStream Data = new MemoryStream();

		public readonly byte Type;

		public readonly DateTime Started;

		public PartialPacket(byte type)
		{
			Type = type;
			Started = DateTime.Now;
		}
	}

	private readonly MT5API QuoteClient;

	private readonly Logger Log;

	internal readonly Task HandlerTask;

	internal readonly CancellationTokenSource Cts = new CancellationTokenSource();

	private DateTime LastPing;

	private Dictionary<ushort, PartialPacket> Packets = new Dictionary<ushort, PartialPacket>();

	private static readonly TimeSpan ReassemblyTimeout = TimeSpan.FromSeconds(120.0);

	internal bool GotAccountInfo = false;

	internal DateTime GotAccountInfoTime = default(DateTime);

	internal Exception AccountLoaderException = null;

	private readonly ushort PackCompress = 1;

	private readonly ushort PackComplete = 2;

	private InBufAccLoad BufferAccountLoader;

	public bool Running
	{
		get
		{
			if (HandlerTask == null)
			{
				return false;
			}
			return !HandlerTask.IsCompleted && !Cts.IsCancellationRequested;
		}
	}

	public CmdHandler(MT5API quoteClient, Connection con)
	{
		CmdHandler cmdHandler = this;
		QuoteClient = quoteClient;
		Log = quoteClient.Log;
		LastPing = DateTime.Now;
		HandlerTask = Task.Run(() => cmdHandler.RunAsync(con, cmdHandler.Cts.Token), Cts.Token);
		Task.Run(() => cmdHandler.KeepAliveAsync(con, cmdHandler.Cts.Token));
	}

	private async Task KeepAliveAsync(Connection con, CancellationToken cancellation)
	{
		try
		{
			await Task.Delay(5000, cancellation).ConfigureAwait(continueOnCapturedContext: false);
			while (!cancellation.IsCancellationRequested)
			{
				try
				{
					await con.SendPacket(10, new OutBuf()).ConfigureAwait(continueOnCapturedContext: false);
					LastPing = DateTime.Now;
				}
				catch
				{
					break;
				}
				await Task.Delay(3000, cancellation).ConfigureAwait(continueOnCapturedContext: false);
			}
		}
		catch (OperationCanceledException)
		{
		}
		catch
		{
		}
	}

	private async Task RunAsync(Connection con, CancellationToken cancellation)
	{
		try
		{
			while (!cancellation.IsCancellationRequested)
			{
				InBuf buf;
				try
				{
					Task<InBuf> task = con.RecievePacket();
					if (!task.IsCompleted && await Task.WhenAny(new Task[2]
					{
						task,
						Task.Delay(30000, cancellation)
					}) != task)
					{
						if (!cancellation.IsCancellationRequested)
						{
							throw new TimeoutException("No data received for 30 seconds");
						}
					}
					else if (!cancellation.IsCancellationRequested)
					{
						buf = await task;
						if (buf == null)
						{
							throw new NullReferenceException("Buf is null");
						}
						goto IL_029c;
					}
				}
				catch (Exception ex) when (con.Fb80Mode && BufferAccountLoader != null)
				{
					Log.trace($"fb80: socket closed / exception in CmdHandler: {ex}");
					BufferAccountLoader.LoadFinish = true;
					BufferAccountLoader.AbbBufEvent.Set();
				}
				break;
				IL_029c:
				bool isCompressed = (buf.Hdr.Flags & PackCompress) > 0;
				bool fb80Config = con.Fb80Mode && buf.Hdr.Type == 12;
				Log.trace($"[CmdHandler] Received packet type={buf.Hdr.Type}, size={buf.Hdr.PacketSize}, flags={buf.Hdr.Flags}, fb80Config={fb80Config}, hex={BitConverter.ToString(buf.ToBytes(), 0, Math.Min(32, buf.ToBytes().Length))}");
				if (isCompressed && !fb80Config)
				{
					con.Decompress(buf);
				}
				if (fb80Config)
				{
					if (BufferAccountLoader == null)
					{
						if (isCompressed)
						{
							con.Decompress(buf);
						}
						BufferAccountLoader = new InBufAccLoad(buf.ToBytes(), buf.Hdr, QuoteClient.ConnectTimeout);
						BufferAccountLoader.DecompressFn = (byte[] raw) => con.DecompressPayload(raw);
						new Task(delegate
						{
							try
							{
								new AccountLoader(QuoteClient, this, con).Parse(BufferAccountLoader);
								QuoteClient.OnSymbolsUpdateCall();
							}
							catch (Exception accountLoaderException2)
							{
								AccountLoaderException = accountLoaderException2;
							}
						}).Start();
					}
					else
					{
						BufferAccountLoader.AddBuffer(buf.ToBytes(), isCompressed);
					}
					QuoteClient.LastServerMessageTime = DateTime.Now;
					continue;
				}
				Packets.TryGetValue(buf.Hdr.Id, out var partial);
				if (partial != null && IsStale(partial, buf.Hdr))
				{
					Log.warn($"Dropping abandoned reassembly buffer, id {buf.Hdr.Id}, cmd {partial.Type:X}");
					Drop(buf.Hdr.Id, partial);
					partial = null;
				}
				if (partial != null)
				{
					if ((buf.Hdr.Flags & PackComplete) <= 0)
					{
						if (buf.Hdr.Type == 12)
						{
							BufferAccountLoader.AddBuffer(buf.ToBytes());
						}
						else
						{
							partial.Data.Write(buf.ToBytes(), 0, buf.ToBytes().Length);
						}
						continue;
					}
					if (buf.Hdr.Type == 12)
					{
						BufferAccountLoader.AddBuffer(buf.ToBytes());
					}
					else
					{
						partial.Data.Write(buf.ToBytes(), 0, buf.ToBytes().Length);
						buf.SetBuf(partial.Data.ToArray());
					}
					Drop(buf.Hdr.Id, partial);
				}
				else if ((buf.Hdr.Flags & PackComplete) <= 0)
				{
					DropStalePackets();
					partial = new PartialPacket(buf.Hdr.Type);
					Packets.Add(buf.Hdr.Id, partial);
					if (buf.Hdr.Type == 12)
					{
						BufferAccountLoader = new InBufAccLoad(buf.ToBytes(), buf.Hdr, QuoteClient.ConnectTimeout);
						new Task(delegate
						{
							try
							{
								new AccountLoader(QuoteClient, this, con).Parse(BufferAccountLoader);
								QuoteClient.OnSymbolsUpdateCall();
							}
							catch (Exception accountLoaderException)
							{
								AccountLoaderException = accountLoaderException;
							}
						}).Start();
					}
					else
					{
						partial.Data.Write(buf.ToBytes(), 0, buf.ToBytes().Length);
					}
					continue;
				}
				QuoteClient.LastServerMessageTime = DateTime.Now;
				byte cmd = buf.Hdr.Type;
				if (cmd != 12 && con.Fb80Mode && BufferAccountLoader != null && !BufferAccountLoader.LoadFinish && BufferAccountLoader.TotalFrames > 0)
				{
					Log.trace($"fb80: non-12 packet received (cmd={cmd}) after {BufferAccountLoader.TotalFrames} frames of packet 12 -> marking AccountLoader finish");
					BufferAccountLoader.LoadFinish = true;
					BufferAccountLoader.AbbBufEvent.Set();
				}
				try
				{
					switch (cmd)
					{
					case 10:
						Log.trace("Cmd Ping");
						break;
					case 12:
						Log.trace("Cmd AccountLoad finish");
						BufferAccountLoader.LoadFinish = true;
						break;
					case 31:
					{
						Log.trace("[CmdHandler] Cmd 31 (0x1F) LoadServer");
						try
						{
							QuoteClient.ServerDetails = new AccountLoader(QuoteClient, this, con).LoadServer(buf);
							Log.trace($"[CmdHandler] ServerDetails parsed! ServerName={QuoteClient.ServerDetails.Key?.ServerName}, AccessServers={QuoteClient.ServerDetails.Value?.Length}");
							if (QuoteClient.ServerDetails.Value != null)
							{
								foreach (var access in QuoteClient.ServerDetails.Value)
								{
									Log.trace($"  AccessServer: {access.Key?.ServerName}, Addresses={string.Join(", ", access.Value?.Select(a => a.Address) ?? Array.Empty<string>())}");
								}
							}
						}
						catch (Exception p31Ex)
						{
							Log.warn(p31Ex, QuoteClient);
						}
						break;
					}
					case 32:
						Log.trace("Cmd ResolveTradeServer");
						ResolveTradeServer(buf);
						break;
					case 50:
						Log.trace("ParseTicks");
						await QuoteClient.Subscriber.Parse(buf);
						if (con.Fb80Mode && BufferAccountLoader != null && !BufferAccountLoader.LoadFinish)
						{
							BufferAccountLoader.LoadFinish = true;
							BufferAccountLoader.AbbBufEvent.Set();
						}
						break;
					case 51:
						Log.trace("ParseSubscribeSymbols");
						await QuoteClient.Subscriber.ParseSymbolData(buf);
						break;
					case 52:
						QuoteClient.OrderBook.ParseBooks(buf);
						break;
					case 53:
						Log.trace("ReceiveNews");
						ReceiveNews(buf);
						break;
					case 54:
						Log.trace("RecieveMail");
						QuoteClient.Mail.Parse(buf);
						break;
					case 55:
						Log.trace("ParseTrades");
						QuoteClient.Orders.ParseTrades(buf);
						break;
					case 56:
						Log.trace("UpdateQuoteHistory");
						break;
					case 101:
						Log.trace("Cmd TradeHistory");
						QuoteClient.OrderHistory.Parse(buf);
						break;
					case 102:
						Log.trace("Cmd QuoteHistory");
						new QuoteHistory(QuoteClient).Parse(buf);
						break;
					case 103:
						Log.trace("News");
						ParseNews(buf);
						break;
					case 104:
						Log.trace("RecieveMailBody");
						QuoteClient.Mail.ParseBody(buf);
						break;
					case 105:
						Log.trace("Cmd Symbols");
						new TickParser(QuoteClient).Parse(buf);
						break;
					case 107:
						Log.trace("UpdatePushNotifications");
						UpdatePushNotifications(buf, con);
						break;
					case 108:
						Log.trace("Cmd TradeResult");
						ParseResult(buf);
						break;
					default:
						Log.trace("Unknown cmd = " + cmd.ToString("X"));
						break;
					}
				}
				catch (Exception ex4)
				{
					Exception ex2 = ex4;
					Log.warn(ex2, QuoteClient);
				}
				finally
				{
					buf.Hdr = null;
					Array.Resize(ref buf.Buf, 0);
					buf.Buf = null;
				}
				// if (DateTime.Now.Subtract(LastPing).TotalSeconds > 10.0)
				// {
				// 	con.SendPacket(10, new OutBuf()).Wait();
				// 	LastPing = DateTime.Now;
				// }
				partial = null;
			}
			Cts.Cancel();
			con.Disconnect();
		}
		catch (Exception ex4)
		{
			Exception ex = (AccountLoaderException = ex4);
			try
			{
				Log.warn(ex, QuoteClient);
				Cts.Cancel();
				QuoteClient.OnDisconnect(ex);
				con.Close();
			}
			catch (Exception)
			{
			}
		}
		finally
		{
			foreach (PartialPacket item in Packets.Values)
			{
				Clear(item.Data);
			}
			Packets.Clear();
			Symbols.RemoveInstance(QuoteClient?.ClusterSummary?.ServerName, QuoteClient?.Symbols);
		}
	}

	private static bool IsStale(PartialPacket partial, PacketHdr hdr)
	{
		if (partial.Type != hdr.Type)
		{
			return true;
		}
		if (partial.Type == 12)
		{
			return false;
		}
		return DateTime.Now.Subtract(partial.Started) > ReassemblyTimeout;
	}

	private void Drop(ushort id, PartialPacket partial)
	{
		Clear(partial.Data);
		Packets.Remove(id);
	}

	private void DropStalePackets()
	{
		List<ushort> list = null;
		foreach (KeyValuePair<ushort, PartialPacket> packet in Packets)
		{
			if (packet.Value.Type != 12 && !(DateTime.Now.Subtract(packet.Value.Started) <= ReassemblyTimeout))
			{
				if (list == null)
				{
					list = new List<ushort>();
				}
				list.Add(packet.Key);
			}
		}
		if (list == null)
		{
			return;
		}
		foreach (ushort item in list)
		{
			Log.warn($"Dropping abandoned reassembly buffer, id {item}, cmd {Packets[item].Type:X}");
			Drop(item, Packets[item]);
		}
	}

	private Msg UpdatePushNotifications(InBuf buf, Connection con)
	{
		if (con.TradeBuild >= 4008 && buf.Left < 4)
		{
			return Msg.COMMON_ERROR;
		}
		int result = buf.Int();
		if (buf.Left < 1)
		{
			return Msg.COMMON_ERROR;
		}
		switch (buf.Byte())
		{
		case 40:
			return Msg.OK;
		case 12:
			QuoteClient.ChangePasswordResult?.TrySetResult((Msg)result);
			return Msg.OK;
		default:
			ParsePushNotifications(buf, con);
			return Msg.DONE;
		}
	}

	private string ParsePushNotifications(InBuf buf, Connection con)
	{
		if (buf.Left < 4)
		{
			return null;
		}
		int num = buf.Int();
		if (buf.Left < 8)
		{
			return null;
		}
		long num2 = buf.Long();
		string text = "";
		if ((num2 & 0x40) != 0)
		{
			text += "deals, ";
		}
		if ((num2 & 0x80) != 0)
		{
			text += "orders, ";
		}
		if ((num2 & 0x100) != 0)
		{
			text += "balance, ";
		}
		int length = text.Length;
		if (length < 3)
		{
			return null;
		}
		text = text.Substring(0, length - 2);
		return string.Format("Network", "'%I64u': subscribed to %s push notifications from trade server", QuoteClient.User, text);
	}

	private void ParseNews(InBuf buf)
	{
		buf.Bytes(buf.Left);
	}

	private void ReceiveNews(InBuf buf)
	{
		buf.Bytes(buf.Left);
	}

	private void ResolveTradeServer(InBuf buf)
	{
		buf.Bytes(buf.Left);
	}

	private static void Clear(MemoryStream ms)
	{
		byte[] buffer = ms.GetBuffer();
		Array.Clear(buffer, 0, buffer.Length);
		ms.Position = 0L;
		ms.SetLength(0L);
		ms.Capacity = 0;
		ms.Dispose();
	}

	internal void StopCmdHandler()
	{
		Cts.Cancel();
	}

	private void ParseResult(InBuf buf)
	{
		Msg msg = (Msg)buf.Int();
		Logger log = Log;
		int num = (int)msg;
		log.trace("TradeResult ack status=" + num);
	}
}
