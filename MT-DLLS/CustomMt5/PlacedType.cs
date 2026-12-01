using System.ComponentModel;

namespace mtapi.mt5;

[DefaultValue(PlacedType.Default)]
public enum PlacedType
{
	Manually = 0,
	Mobile = 16,
	Web = 17,
	ByExpert = 1,
	OnSL = 3,
	OnTP = 4,
	OnStopOut = 5,
	OnRollover = 6,
	OnVmargin = 8,
	OnSplit = 18,
	ByDealer = 2,
	Gateway = 9,
	Signal = 10,
	Settlement = 11,
	Transfer = 12,
	Sync = 13,
	ExternalService = 14,
	Migration = 15,
	Default = 20
}
