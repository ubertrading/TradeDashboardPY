using System;
using System.IO;

namespace mtapi.mt5;

public class ServersDatSaver
{
	internal void Save(string path, Server[] servers, DatHeader header)
	{
		byte[] bytes = Save(servers, header);
		File.WriteAllBytes(path, bytes);
	}

	internal byte[] Save(Server[] servers, DatHeader header)
	{
		OutBuf outBuf = new OutBuf();
		outBuf.Add(UDTSaver.WriteStruct(header, DatHeader.Size));
		foreach (Server server in servers)
		{
			if (header.Id == 505 || header.Id == 506)
			{
				outBuf.Add(UDTSaver.WriteCryptStruct(server.ServerInfoEx, ServerInfoEx.Size));
				outBuf.Add(server.Accesses.Length);
				Access[] accesses = server.Accesses;
				foreach (Access access in accesses)
				{
					outBuf.Add(UDTSaver.WriteCryptStruct(access.AccessRec, AccessRec.Size));
					WriteCryptArray(outBuf, access.Addresses, AddressRec.Size);
				}
				outBuf.Add(server.AccessesEx.Length);
				AccessEx[] accessesEx = server.AccessesEx;
				foreach (AccessEx accessEx in accessesEx)
				{
					outBuf.Add(UDTSaver.WriteCryptStruct(accessEx.AccessRec, AccessRecEx.Size));
					WriteCryptArray(outBuf, accessEx.Addresses, AddressRecEx.Size);
				}
			}
			else
			{
				if (header.Id != 503 && header.Id != 504)
				{
					throw new NotImplementedException("header.Id = 0x" + header.Id.ToString("X"));
				}
				outBuf.Add(UDTSaver.WriteCryptStruct(server.ServerInfo, ServerInfo.Size));
				outBuf.Add(server.Accesses.Length);
				Access[] accesses2 = server.Accesses;
				foreach (Access access2 in accesses2)
				{
					outBuf.Add(UDTSaver.WriteCryptStruct(access2.AccessRec, AccessRec.Size));
					WriteCryptArray(outBuf, access2.Addresses, AddressRec.Size);
				}
			}
		}
		return outBuf.ToArray();
	}

	private void WriteCryptArray<T>(OutBuf buf, T[] array, int structSize) where T : ToBufWriter, new()
	{
		buf.Add(array.Length);
		foreach (T obj in array)
		{
			buf.Add(UDTSaver.WriteCryptStruct(obj, structSize));
		}
	}
}
