using System;

namespace mtapi.mt5;

internal class ConnectLogs
{
	internal string Progress = "";

	internal string Stage = "starting";

	internal DateTime StageSince = DateTime.UtcNow;

	internal void SetStage(string stage)
	{
		Stage = stage;
		StageSince = DateTime.UtcNow;
	}

	internal string StageDetail()
	{
		int num = (int)(DateTime.UtcNow - StageSince).TotalMilliseconds;
		return Stage + " (stuck " + num + " ms)";
	}
}
