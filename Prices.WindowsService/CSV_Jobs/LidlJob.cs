using HtmlAgilityPack;
using Microsoft.Extensions.Logging;
using Prices.WindowsService.Database;
using Prices.WindowsService.Helpers;
using Prices.WindowsService.POCO;
using System.IO.Compression;

namespace Prices.WindowsService.CSV_Jobs
{
    public class LidlJob : Base<LidlJob>
    {
        private readonly ILogger<LidlJob> _logger;
        private readonly string _basePageUrl = "https://www.lidl.hr/c/cijene/s10073252";
        private readonly string _baseDownloadUrl = "https://www.lidl.hr";

        public LidlJob(ILogger<LidlJob> Logger, BaseJobDependencies Dependencies) 
            : base(Logger, Dependencies)
        {
            _logger = Logger;
        }

        public override async Task Work()
        {
            try
            {
                RetailerDataPOCO retailerData = await GetRetailerBasicDataAsync(RetailersEnum.LIDL);

                List<RetailerBusinessUnitPOCO> stores = await GetStoresAsync(retailerData.retailerId);

                if (stores.Any())
                {
                    HtmlDocument? doc = await GetWebDocAsync(_basePageUrl);

                    string todaysDate = DateTime.Now.ToString("yyyyMMdd");

                    //var zipUrl = doc.DocumentNode.Descendants("p")
                    //        .Where(x => x.InnerText.Contains($"Cijene u trgovinama koje vrijede na dan {todaysDate}", StringComparison.InvariantCultureIgnoreCase))
                    //        .FirstOrDefault().Descendants("a").FirstOrDefault().Attributes["href"].Value;

                    var downloadUrls = doc.DocumentNode.Descendants("div")
                                        .Where(x => x.HasClass("AWebPriceData")).FirstOrDefault()
                                        .Descendants("li")
                                        .Where(d => d.Descendants("a").FirstOrDefault().Attributes["href"].Value.Contains(todaysDate, StringComparison.InvariantCulture));

                    if (downloadUrls.Any())
                    {
                        List<ImportLog> importLogs = new List<ImportLog>();
                        List<ProductPOCO> products = new List<ProductPOCO>();
                        DateTime lastUpdate = ProductHelpers.TodayAsLastUpdate();

                        foreach (var store in stores) 
                        {
                            var downloadUrl = downloadUrls.FirstOrDefault(x => x.Descendants("a").FirstOrDefault().Attributes["href"].Value.Contains(store.filenameLookup, StringComparison.InvariantCulture))
                                        .Descendants("a").FirstOrDefault().Attributes["href"].Value;

                            if (!String.IsNullOrEmpty(downloadUrl))
                            {
                                await using var stream = await _httpClient.GetStreamAsync(_baseDownloadUrl + downloadUrl);
                                using var reader = new StreamReader(stream);

                                await reader.ReadLineAsync();

                                string? line;

                                while ((line = await reader.ReadLineAsync()) != null)
                                {
                                    if (String.IsNullOrWhiteSpace(line))
                                    {
                                        continue;
                                    }

                                    var columns = line.Split(';');

                                    string barcode = columns[9];

                                    if (!String.IsNullOrEmpty(barcode))
                                    {
                                        string price = !String.IsNullOrEmpty(columns[5]) ? columns[5] : columns[6];

                                        ProductPOCO product = new ProductPOCO();
                                        product.retailerID = store.retailerID;
                                        product.unitID = store.unitID;
                                        product.productName = columns[0];
                                        product.measureValue = ProductHelpers.ExtractDouble(columns[3], true);
                                        product.measureUnit = columns[4];
                                        product.price = ProductHelpers.ToDecimal(price, true);
                                        product.pricePerMeasure = ProductHelpers.ToDecimal(columns[8], true);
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
                            await InsertData(products, "ext_pricelist_lidl");

                            await InsertImportLogs(importLogs);
                            SetSleepMinutes(1440);
                        }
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
