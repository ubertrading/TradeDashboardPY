using System.Collections.Generic;
using System.Linq;

namespace mtapi.mt5;

public class BrokerSearchResultsAsArray
{
	public class Result
	{
		public string Name { get; set; }

		public string[] Access { get; set; }
	}

	public class Company
	{
		public string CompanyName { get; set; }

		public Result[] Results { get; set; }
	}

	public class Companies
	{
		public Company[] Result { get; set; }
	}

	public static Company[] Search(string company)
	{
		IList<Broker.Company> list = Broker.Search(company);
		return ConvertToArray(list);
	}

	public static Company[] SearchMQ(string company)
	{
		IList<Broker.Company> list = Broker.SearchMQ(company);
		return ConvertToArray(list);
	}

	private static Company[] ConvertToArray(IList<Broker.Company> list)
	{
		Company[] array = new Company[list.Count];
		for (int i = 0; i < list.Count; i++)
		{
			Company company = new Company();
			company.CompanyName = list[i].company;
			company.Results = new Result[list[i].results.Count];
			for (int j = 0; j < list[i].results.Count; j++)
			{
				company.Results[j] = new Result();
				company.Results[j].Name = list[i].results[j].name;
				company.Results[j].Access = list[i].results[j].access.ToArray();
			}
			array[i] = company;
		}
		return array;
	}
}
