using CsvHelper;
using HtmlAgilityPack;
using Microsoft.Extensions.Logging;
using Prices.WindowsService.Helpers;
using Prices.WindowsService.POCO;
using System;
using System.Globalization;
using System.Linq;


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
                            using var reader = CsvReader.Create(stream);

                            await reader.ReadAsync();

                            while (await reader.ReadAsync())
                            {
                                var availability = reader.GetString(11);

                                if (availability.ToString().Contains("nedostupno"))
                                {
                                    continue;
                                }

                                string barcode = reader.GetString(9);
                                decimal price = !String.IsNullOrEmpty(reader.GetString(6)) ? ProductHelpers.ExtractDecimal(reader.GetString(6)) : ProductHelpers.ExtractDecimal(reader.GetString(5));

                                if (!String.IsNullOrEmpty(barcode))
                                {
                                    ProductPOCO product = new ProductPOCO();
                                    product.retailerID = store.retailerID;
                                    product.unitID = store.unitID;
                                    product.productName = reader.GetString(0);
                                    product.measureValue = 0;
                                    product.measureUnit = reader.GetString(3);
                                    product.price = price;
                                    product.pricePerMeasure = ProductHelpers.ToDecimal(reader.GetString(4));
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
    }
}
