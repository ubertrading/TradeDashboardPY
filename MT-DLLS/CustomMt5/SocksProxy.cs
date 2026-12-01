using System;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace mtapi.mt5;

public class SocksProxy
{
	private static string[] errorMsgs = new string[10] { "Operation completed successfully.", "General SOCKS server failure.", "Connection not allowed by ruleset.", "Network unreachable.", "Host unreachable.", "Connection refused.", "TTL expired.", "Command not supported.", "Address type not supported.", "Unknown error." };

	private SocksProxy()
	{
	}

	public static Socket ConnectToSocks5Proxy(string proxyAdress, ushort proxyPort, string destAddress, ushort destPort, string userName, string password)
	{
		IPAddress iPAddress = null;
		IPAddress iPAddress2 = null;
		byte[] array = new byte[257];
		byte[] array2 = new byte[257];
		try
		{
			iPAddress2 = IPAddress.Parse(proxyAdress);
		}
		catch (FormatException)
		{
			iPAddress2 = Dns.GetHostEntry(proxyAdress).AddressList[0];
		}
		try
		{
			iPAddress = IPAddress.Parse(destAddress);
		}
		catch (FormatException)
		{
		}
		IPEndPoint remoteEP = new IPEndPoint(iPAddress2, proxyPort);
		Socket socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
		socket.Connect(remoteEP);
		ushort size = 0;
		array[size++] = 5;
		array[size++] = 2;
		array[size++] = 0;
		array[size++] = 2;
		socket.Send(array, size, SocketFlags.None);
		int num = socket.Receive(array2, 2, SocketFlags.None);
		if (num != 2)
		{
			throw new ConnectionException("Bad response received from proxy server.");
		}
		if (array2[1] == byte.MaxValue)
		{
			socket.Close();
			throw new ConnectionException("None of the authentication method was accepted by proxy server.");
		}
		bool flag = true;
		size = 0;
		array[size++] = 5;
		array[size++] = (byte)userName.Length;
		byte[] bytes = Encoding.Default.GetBytes(userName);
		bytes.CopyTo(array, size);
		size += (ushort)bytes.Length;
		array[size++] = (byte)password.Length;
		bytes = Encoding.Default.GetBytes(password);
		bytes.CopyTo(array, size);
		size += (ushort)bytes.Length;
		socket.Send(array, size, SocketFlags.None);
		num = socket.Receive(array2, 2, SocketFlags.None);
		if (num != 2)
		{
			throw new ConnectionException("Bad response received from proxy server.");
		}
		if (array2[1] != 0)
		{
			throw new ConnectionException("Bad Username/Password.");
		}
		size = 0;
		array[size++] = 5;
		array[size++] = 1;
		array[size++] = 0;
		if (iPAddress != null)
		{
			switch (iPAddress.AddressFamily)
			{
			case AddressFamily.InterNetwork:
				array[size++] = 1;
				bytes = iPAddress.GetAddressBytes();
				bytes.CopyTo(array, size);
				size += (ushort)bytes.Length;
				break;
			case AddressFamily.InterNetworkV6:
				array[size++] = 4;
				bytes = iPAddress.GetAddressBytes();
				bytes.CopyTo(array, size);
				size += (ushort)bytes.Length;
				break;
			}
		}
		else
		{
			array[size++] = 3;
			array[size++] = Convert.ToByte(destAddress.Length);
			bytes = Encoding.Default.GetBytes(destAddress);
			bytes.CopyTo(array, size);
			size += (ushort)bytes.Length;
		}
		byte[] bytes2 = BitConverter.GetBytes(destPort);
		for (int num2 = bytes2.Length - 1; num2 >= 0; num2--)
		{
			array[size++] = bytes2[num2];
		}
		socket.Send(array, size, SocketFlags.None);
		socket.Receive(array2);
		if (array2[1] != 0)
		{
			throw new ConnectionException(errorMsgs[array2[1]]);
		}
		return socket;
	}
}
