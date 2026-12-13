using HtmlAgilityPack;
using Microsoft.Extensions.Logging;
using Prices.WindowsService.Database;
using Prices.WindowsService.Helpers;
using Prices.WindowsService.POCO;

namespace Prices.WindowsService.CSV_Jobs
{
    public class KTCJob : Base<KTCJob>
    {
        private readonly ILogger<KTCJob> _logger;
        private readonly string _basePageUrl = "https://www.ktc.hr/cjenici?poslovnica=";
        private readonly string _baseDownloadUrl = "https://www.ktc.hr";

        public KTCJob(ILogger<KTCJob> Logger, BaseJobDependencies Dependencies) 
            : base(Logger, Dependencies)
        {
            _logger = Logger;
        }

        public override async Task Work()
        {
            try
            {
                var retailerData = await GetRetailerBasicDataAsync(RetailersEnum.KTC);

                var stores = await GetStoresAsync(retailerData.retailerId);

                List<ImportLog> importLogs = new List<ImportLog>();

                string todaysDate = DateTime.Now.ToString("yyyyMMdd");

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
                            //await DownloadCSVAsync(_baseDownloadUrl + downloadHref, store.retailerID, store.unitID, retailerData.csvDirectory);

                            await using var stream = await _httpClient.GetStreamAsync(_baseDownloadUrl + downloadHref);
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

                                string barcode = columns[8].Replace("'", "");

                                if (!String.IsNullOrEmpty(barcode))
                                {
                                    ProductPOCO product = new ProductPOCO();
                                    product.retailerID = store.retailerID;
                                    product.unitID = store.unitID;
                                    product.productName = columns[0];
                                    product.measureValue = ProductHelpers.ExtractDouble(columns[3]);
                                    product.measureUnit = columns[4];
                                    product.price = ProductHelpers.ExtractDecimal(columns[5]);
                                    product.pricePerMeasure = ProductHelpers.ToDecimal(columns[6]);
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
                        await InsertData(products, "ext_pricelist_ktc");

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
