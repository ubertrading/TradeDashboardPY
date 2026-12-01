using System;

namespace mtapi.mt5;

internal class SymbolSet : FromBufReader
{
	public long UpdateTime;

	public string GroupNames;

	private string s108;

	internal override object ReadFromBuf(InBuf buf)
	{
		int num = buf.CurrentIndex + 392;
		SymbolSet symbolSet = new SymbolSet();
		symbolSet.UpdateTime = BitConverter.ToInt64(buf.Bytes(8), 0);
		symbolSet.GroupNames = FromBufReader.GetString(buf.Bytes(256));
		symbolSet.s108 = FromBufReader.GetString(buf.Bytes(128));
		if (buf.CurrentIndex != num)
		{
			throw new Exception("Wrong reading from buffer(buf.CurrentIndex != endInd): " + buf.CurrentIndex + " != " + num);
		}
		return symbolSet;
	}
}
