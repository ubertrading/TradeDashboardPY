using System.Collections.Generic;

namespace mtapi.mt5;

internal class Container
{
	public ContainerHeader Header;

	public HourHeader[] HourHeaders;

	public ZipInfo ZipInfo;

	public List<ZipRecord> ZipRecords;
}
