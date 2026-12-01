using System;

namespace mtapi.mt5;

internal class BuildRec : FromBufReader
{
	public short s0;

	public Msg StatusCode;

	public short Build;

	public byte[] SignData;

	public short[] LastBuild;

	internal override object ReadFromBuf(InBuf buf)
	{
		int num = buf.CurrentIndex + 32;
		BuildRec buildRec = new BuildRec();
		buildRec.s0 = BitConverter.ToInt16(buf.Bytes(2), 0);
		buildRec.StatusCode = (Msg)BitConverter.ToInt32(buf.Bytes(4), 0);
		buildRec.Build = BitConverter.ToInt16(buf.Bytes(2), 0);
		buildRec.SignData = new byte[16];
		for (int i = 0; i < 16; i++)
		{
			buildRec.SignData[i] = buf.Byte();
		}
		buildRec.LastBuild = new short[4];
		for (int j = 0; j < 4; j++)
		{
			buildRec.LastBuild[j] = BitConverter.ToInt16(buf.Bytes(2), 0);
		}
		if (buf.CurrentIndex != num)
		{
			throw new Exception("Wrong reading from buffer(buf.CurrentIndex != endInd): " + buf.CurrentIndex + " != " + num);
		}
		return buildRec;
	}
}
