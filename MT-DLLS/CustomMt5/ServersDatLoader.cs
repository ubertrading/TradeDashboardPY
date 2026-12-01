using System;
using System.Collections.Generic;
using System.IO;

namespace mtapi.mt5;

public class ServersDatLoader
{
	public Server[] Load(string path)
	{
		return Load(File.ReadAllBytes(path));
	}

	public Server[] Load(byte[] bytes)
	{
		InBuf inBuf = new InBuf(bytes, 0);
		DatHeader datHeader = inBuf.Struct<DatHeader>();
		List<Server> list = new List<Server>();
		while (inBuf.Left != 0)
		{
			Server server = new Server();
			if (datHeader.Id == 505 || datHeader.Id == 506)
			{
				server.ServerInfoEx = inBuf.CryptStruct<ServerInfoEx>(ServerInfoEx.Size);
				int num = inBuf.Int();
				if (num < 0 || num > 128)
				{
					break;
				}
				server.Accesses = new Access[num];
				for (int i = 0; i < num; i++)
				{
					server.Accesses[i] = new Access();
					server.Accesses[i].AccessRec = inBuf.CryptStruct<AccessRec>(AccessRec.Size);
					server.Accesses[i].Addresses = inBuf.CryptArray<AddressRec>(AddressRec.Size);
				}
				num = inBuf.Int();
				if (num < 0 || num > 128)
				{
					break;
				}
				server.AccessesEx = new AccessEx[num];
				for (int j = 0; j < num; j++)
				{
					server.AccessesEx[j] = new AccessEx();
					server.AccessesEx[j].AccessRec = inBuf.CryptStruct<AccessRecEx>(AccessRecEx.Size);
					server.AccessesEx[j].Addresses = inBuf.CryptArray<AddressRecEx>(AddressRecEx.Size);
				}
			}
			else
			{
				if (datHeader.Id != 503 && datHeader.Id != 504)
				{
					throw new NotImplementedException("hdr.Id = 0x" + datHeader.Id.ToString("X"));
				}
				server.ServerInfo = inBuf.CryptStruct<ServerInfo>(ServerInfo.Size);
				int num2 = inBuf.Int();
				if (num2 < 0 || num2 > 128)
				{
					break;
				}
				server.Accesses = new Access[num2];
				for (int k = 0; k < num2; k++)
				{
					server.Accesses[k] = new Access();
					server.Accesses[k].AccessRec = inBuf.CryptStruct<AccessRec>(AccessRec.Size);
					server.Accesses[k].Addresses = inBuf.CryptArray<AddressRec>(AddressRec.Size);
				}
			}
			list.Add(server);
		}
		return list.ToArray();
	}
}
