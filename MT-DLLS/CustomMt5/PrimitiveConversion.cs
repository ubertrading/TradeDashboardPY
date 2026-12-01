using System.Reflection;

namespace mtapi.mt5.Internal;

internal static class PrimitiveConversion
{
	public static long ToLong<T>(T t) where T : struct
	{
		long num = 0L;
		int num2 = 0;
		FieldInfo[] fields = t.GetType().GetFields();
		foreach (FieldInfo fieldInfo in fields)
		{
			object[] customAttributes = fieldInfo.GetCustomAttributes(typeof(BitfieldLengthAttribute), inherit: false);
			if (customAttributes.Length == 1)
			{
				uint length = ((BitfieldLengthAttribute)customAttributes[0]).Length;
				long num3 = 0L;
				for (int j = 0; j < length; j++)
				{
					num3 |= 1L << j;
				}
				num |= ((uint)fieldInfo.GetValue(t) & num3) << num2;
				num2 += (int)length;
			}
		}
		return num;
	}
}
