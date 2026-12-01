using System;
using System.Collections.Generic;

namespace mtapi.mt5;

internal static class SpecificCurrency
{
	private static readonly HashSet<string> Codes = new HashSet<string>(StringComparer.Ordinal)
	{
		"AED", "AFN", "ALL", "AMD", "ANG", "AOA", "ARS", "AUD", "AWG", "AZN",
		"BAM", "BDT", "BGN", "BHD", "BIF", "BND", "BOB", "BRL", "BTN", "BWP",
		"BYR", "BZD", "CAD", "CDF", "CHF", "CLP", "CNY", "COP", "CRC", "CUC",
		"CZK", "DJF", "DKK", "DOP", "DZD", "EGP", "ERN", "ETB", "EUR", "GBP",
		"GEL", "GHS", "GMD", "GNF", "GTQ", "HKD", "HNL", "HRK", "HTG", "HUF",
		"IDR", "ILS", "INR", "IQD", "IRR", "ISK", "JMD", "JOD", "JPY", "KES",
		"KGS", "KHR", "KMF", "KPW", "KRW", "KWD", "KZT", "LAK", "LBP", "LKR",
		"LRD", "LTL", "LVL", "LYD", "MAD", "MDL", "MGA", "MKD", "MMK", "MNT",
		"MOP", "MRO", "MUR", "MVR", "MWK", "MXN", "MYR", "MZN", "NAD", "NGN",
		"NIO", "NOK", "NPR", "NZD", "OMR", "PAB", "PEN", "PGK", "PHP", "PKR",
		"PLN", "PYG", "QAR", "RON", "RSD", "RUB", "RUR", "RWF", "SAR", "SDG",
		"SEK", "SGD", "SLL", "SOS", "SRD", "SSP", "SYP", "THB", "TJS", "TMT",
		"TND", "TRY", "TWD", "TZS", "UAH", "UGX", "USD", "UYU", "UZS", "VEF",
		"VND", "VUV", "XAF", "XAG", "XAU", "XOF", "XPF", "YER", "ZAR", "ZMK"
	};

	internal static bool Is(string currency)
	{
		return !string.IsNullOrEmpty(currency) && Codes.Contains(currency);
	}

	internal static int Digits(string currency)
	{
		return (!string.Equals(currency, "JPY", StringComparison.OrdinalIgnoreCase) && !string.Equals(currency, "VND", StringComparison.OrdinalIgnoreCase)) ? 2 : 0;
	}
}
