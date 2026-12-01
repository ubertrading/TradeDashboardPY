using System;

namespace mtapi.mt5.Internal;

[AttributeUsage(AttributeTargets.Field, AllowMultiple = false)]
internal sealed class BitfieldLengthAttribute : Attribute
{
	private uint length;

	public uint Length => length;

	public BitfieldLengthAttribute(uint length)
	{
		this.length = length;
	}
}
