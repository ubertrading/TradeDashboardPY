using System.Collections.Generic;
using System.Text;

namespace mtapi.mt5;

internal sealed class FloatingLeverageTable
{
	internal readonly List<FloatingLeverageRule> Rules;

	internal FloatingLeverageTable(List<FloatingLeverageRule> rules)
	{
		Rules = rules;
	}

	internal FloatingLeverageRule Find(string symbol, string groupName)
	{
		foreach (FloatingLeverageRule rule in Rules)
		{
			if (groupName != null && MatchWildcard.IsMatch(rule.GroupName, groupName))
			{
				return rule;
			}
		}
		foreach (FloatingLeverageRule rule2 in Rules)
		{
			if (rule2.GroupName.Length == 0 && rule2.Name == symbol)
			{
				return rule2;
			}
		}
		return null;
	}

	internal string Describe()
	{
		StringBuilder stringBuilder = new StringBuilder();
		stringBuilder.Append("Floating leverage rules: ").Append(Rules.Count);
		foreach (FloatingLeverageRule rule in Rules)
		{
			stringBuilder.Append("\n  name='").Append(rule.Name).Append("' description='")
				.Append(rule.Description)
				.Append("' group='")
				.Append(rule.GroupName)
				.Append("' mode=")
				.Append(rule.Mode)
				.Append(" (")
				.Append(rule.ModeName)
				.Append(") currency='")
				.Append(rule.Currency)
				.Append("' digits=")
				.Append(rule.MarginDigits);
			FloatingLeverageTier[] tiers = rule.Tiers;
			foreach (FloatingLeverageTier floatingLeverageTier in tiers)
			{
				stringBuilder.Append("\n    [").Append(floatingLeverageTier.Lower).Append(" .. ")
					.Append((floatingLeverageTier.Upper == double.MaxValue) ? "max" : floatingLeverageTier.Upper.ToString())
					.Append("] initial=")
					.Append(floatingLeverageTier.InitialRate)
					.Append(" maintenance=")
					.Append(floatingLeverageTier.MaintenanceRate);
			}
		}
		return stringBuilder.ToString();
	}
}
