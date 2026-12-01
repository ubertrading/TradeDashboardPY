using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Reflection;

namespace mtapi.mt5;

internal static class SymbolTableEquality
{
	private static readonly ConcurrentDictionary<Type, Func<object, object, bool>> Comparers = new ConcurrentDictionary<Type, Func<object, object, bool>>();

	private static readonly MethodInfo ValueEqualMethod = typeof(SymbolTableEquality).GetMethod("ValueEqual", BindingFlags.Static | BindingFlags.NonPublic);

	internal static bool Equal(SymbolTables a, SymbolTables b)
	{
		return ValueEqual(a.SymGroups, b.SymGroups) && DictionaryEqual(a.Infos, b.Infos, ValueEqual) && DictionaryEqual(a.InfosById, b.InfosById, SameSymbol) && DictionaryEqual(a.Groups, b.Groups, ValueEqual) && DictionaryEqual(a.Sessions, b.Sessions, ValueEqual);
	}

	private static bool SameSymbol(object a, object b)
	{
		return ((SymbolInfo)a).Currency == ((SymbolInfo)b).Currency;
	}

	private static bool DictionaryEqual<TKey, TValue>(ConcurrentDictionary<TKey, TValue> a, ConcurrentDictionary<TKey, TValue> b, Func<object, object, bool> valueEqual)
	{
		if (a == b)
		{
			return true;
		}
		if (a == null || b == null || a.Count != b.Count)
		{
			return false;
		}
		foreach (KeyValuePair<TKey, TValue> item in a)
		{
			if (!b.TryGetValue(item.Key, out var value) || !valueEqual(item.Value, value))
			{
				return false;
			}
		}
		return true;
	}

	internal static bool Same(object a, object b)
	{
		return ValueEqual(a, b);
	}

	private static bool ValueEqual(object a, object b)
	{
		if (a == b)
		{
			return true;
		}
		if (a == null || b == null)
		{
			return false;
		}
		Type type = a.GetType();
		if (type != b.GetType())
		{
			return false;
		}
		if (type.IsPrimitive || type.IsEnum || a is string)
		{
			return a.Equals(b);
		}
		if (a is byte[] array)
		{
			byte[] array2 = (byte[])b;
			if (array.Length != array2.Length)
			{
				return false;
			}
			for (int i = 0; i < array.Length; i++)
			{
				if (array[i] != array2[i])
				{
					return false;
				}
			}
			return true;
		}
		if (a is double[] array3)
		{
			double[] array4 = (double[])b;
			if (array3.Length != array4.Length)
			{
				return false;
			}
			for (int j = 0; j < array3.Length; j++)
			{
				if (!array3[j].Equals(array4[j]))
				{
					return false;
				}
			}
			return true;
		}
		if (a is object[] array5)
		{
			object[] array6 = (object[])b;
			if (array5.Length != array6.Length)
			{
				return false;
			}
			for (int k = 0; k < array5.Length; k++)
			{
				if (!ValueEqual(array5[k], array6[k]))
				{
					return false;
				}
			}
			return true;
		}
		if (a is IList list)
		{
			IList list2 = (IList)b;
			if (list.Count != list2.Count)
			{
				return false;
			}
			for (int l = 0; l < list.Count; l++)
			{
				if (!ValueEqual(list[l], list2[l]))
				{
					return false;
				}
			}
			return true;
		}
		return Comparers.GetOrAdd(type, Build)(a, b);
	}

	private static Func<object, object, bool> Build(Type type)
	{
		if (type.Namespace != typeof(Symbols).Namespace)
		{
			return (object x, object y) => x.Equals(y);
		}
		ParameterExpression parameterExpression = Expression.Parameter(typeof(object), "a");
		ParameterExpression parameterExpression2 = Expression.Parameter(typeof(object), "b");
		ParameterExpression parameterExpression3 = Expression.Variable(type, "ta");
		ParameterExpression parameterExpression4 = Expression.Variable(type, "tb");
		Expression expression = Expression.Constant(true);
		Type type2 = type;
		while (type2 != null && type2 != typeof(object))
		{
			FieldInfo[] fields = type2.GetFields(BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
			foreach (FieldInfo fieldInfo in fields)
			{
				if (!fieldInfo.IsDefined(typeof(ObsoleteAttribute), inherit: false))
				{
					Expression expression2 = Expression.Field(parameterExpression3, fieldInfo);
					Expression expression3 = Expression.Field(parameterExpression4, fieldInfo);
					Type fieldType = fieldInfo.FieldType;
					Expression right = (fieldType.IsEnum ? Expression.Equal(Expression.Convert(expression2, Enum.GetUnderlyingType(fieldType)), Expression.Convert(expression3, Enum.GetUnderlyingType(fieldType))) : ((fieldType == typeof(double) || fieldType == typeof(float)) ? Expression.Call(expression2, fieldType.GetMethod("Equals", new Type[1] { fieldType }), expression3) : (fieldType.IsPrimitive ? ((Expression)Expression.Equal(expression2, expression3)) : ((Expression)((!(fieldType == typeof(string))) ? Expression.Call(ValueEqualMethod, Expression.Convert(expression2, typeof(object)), Expression.Convert(expression3, typeof(object))) : Expression.Call(typeof(string).GetMethod("Equals", new Type[2]
					{
						typeof(string),
						typeof(string)
					}), expression2, expression3))))));
					expression = Expression.AndAlso(expression, right);
				}
			}
			type2 = type2.BaseType;
		}
		BlockExpression body = Expression.Block(new ParameterExpression[2] { parameterExpression3, parameterExpression4 }, Expression.Assign(parameterExpression3, Expression.Convert(parameterExpression, type)), Expression.Assign(parameterExpression4, Expression.Convert(parameterExpression2, type)), expression);
		return Expression.Lambda<Func<object, object, bool>>(body, new ParameterExpression[2] { parameterExpression, parameterExpression2 }).Compile();
	}
}
