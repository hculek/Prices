using HtmlAgilityPack;
using Microsoft.Extensions.Logging;
using Prices.WindowsService.Helpers;
using Prices.WindowsService.POCO;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Prices.WindowsService.CSV_Jobs
{
    public class ZOOCityJob : Base<ZOOCityJob>
    {
        private readonly ILogger<ZOOCityJob> _logger;
        private readonly string _basePageUrl = "https://www.zoocity.hr/pricelist/?location=";
        public ZOOCityJob(ILogger<ZOOCityJob> Logger, BaseJobDependencies dependencies) : base(Logger, dependencies)
        {
            _logger = Logger;
        }

        public override async Task Work()
        {
            try
            {
                var retailerData = await GetRetailerBasicDataAsync(RetailersEnum.ZOOCITY);

                var stores = await GetStoresAsync(retailerData.retailerId);

                List<ImportLog> importLogs = new List<ImportLog>();

                string todaysDate = DateTime.Now.ToString("dd.MM.yyyy");

                if (stores.Any())
                {
                    List<ProductPOCO> products = new List<ProductPOCO>();
                    DateTime lastUpdate = ProductHelpers.TodayAsLastUpdate();

                    foreach (var store in stores)
                    {
                        string _pageUrl = _basePageUrl + store.filenameLookup;

                        HtmlDocument? doc = await GetWebDocAsync(_pageUrl);

                        var downloadHref = doc.DocumentNode.Descendants("li")
                            .Select(li => li.Descendants("a").FirstOrDefault(a => a.GetAttributeValue("href", "").Contains(todaysDate)))
                            .Where(a => a != null)
                            .Select(a => a.GetAttributeValue("href", "")).FirstOrDefault();

                        if (downloadHref != null)
                        {
                            await using var stream = await _httpClient.GetStreamAsync(downloadHref);
                            using var reader = new StreamReader(stream);

                            await reader.ReadLineAsync();

                            string? line;

                            while ((line = await reader.ReadLineAsync()) != null)
                            {
                                if (String.IsNullOrWhiteSpace(line) || line.Contains("nedostupno"))
                                {
                                    continue;
                                }

                                var columns = SplitLineHelper(line);

                                string barcode = columns[9];
                                decimal price = !String.IsNullOrEmpty(columns[6]) ? ProductHelpers.ExtractDecimal(columns[6]) : ProductHelpers.ExtractDecimal(columns[5]);

                                if (!String.IsNullOrEmpty(barcode))
                                {
                                    ProductPOCO product = new ProductPOCO();
                                    product.retailerID = store.retailerID;
                                    product.unitID = store.unitID;
                                    product.productName = columns[0];
                                    product.measureValue = 0;  //ProductHelpers.ExtractDouble(columns[3]);
                                    product.measureUnit = columns[3];
                                    product.price = price;
                                    product.pricePerMeasure = ProductHelpers.ToDecimal(columns[4]);
                                    product.barcode = barcode;
                                    product.lastUpdate = lastUpdate;

                                    products.Add(product);
                                }
                            }


                            importLogs.Add(new ImportLog { retailerID = store.retailerID, unitID = store.unitID });
                        }

                    }

                    if (products.Any())
                    {
                        await InsertData(products, "ext_pricelist_zoo_city");

                        await InsertImportLogs(importLogs);
                        SetSleepMinutes(1440);
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex.Message);
            }
        }

        private string[] SplitLineHelper(string line) 
        {
            try
            {
                int commaCount = 0;

                foreach (var character in line)
                {
                    if (character == ',')
                    {
                        commaCount++;
                    }
                }

                if (commaCount == 11)
                {
                    return line.Split(',');
                }
                else
                {
                    var firstOccurence = line.IndexOf(',');

                    line.Remove(firstOccurence, 1).Insert(firstOccurence, ".");

                    var result = line.Split(",");

                    result[0].Replace('.', ',');

                    return result;
                }

            }
            catch (Exception ex)
            {

                throw;
            }
            
        }
    }
}
