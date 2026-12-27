using DocumentFormat.OpenXml;
using HtmlAgilityPack;
using Microsoft.Extensions.Logging;
using Prices.WindowsService.Helpers;
using Prices.WindowsService.POCO;
using System.Globalization;
using System.Text.RegularExpressions;
using Prices.WindowsService.Helpers;

namespace Prices.WindowsService.CSV_Jobs
{
    public class KonzumJob : Base<KonzumJob>
    {
        private readonly ILogger<KonzumJob> _logger;
        private readonly string _basePageUrl = "https://www.konzum.hr/cjenici?page=";
        private readonly string _baseDownloadUrl = "https://www.konzum.hr";
        private readonly string dateFormat = "dd.MM.yyyy.";

        public KonzumJob(ILogger<KonzumJob> Logger, BaseJobDependencies Dependencies) 
            : base(Logger, Dependencies)
        {
            _logger = Logger;
        }

        public override async Task Work()
        {
            try
            {
                RetailerDataPOCO retailerData = await GetRetailerBasicDataAsync(RetailersEnum.KONZUM);

                List<RetailerBusinessUnitPOCO> stores = await GetStoresAsync(retailerData.retailerId);

                if (stores.Any())
                {
                    bool finished = false;
                    int page = 1;
                    List<DownloadsDataPOCO> downloadsData = new List<DownloadsDataPOCO>();
                    List<ImportLog> importLogs = new List<ImportLog>();

                    

                    while (!finished)
                    {
                        string _pageUrl = _basePageUrl + page;

                        HtmlDocument? doc = await GetWebDocAsync(_pageUrl);

                        HtmlNode downloadElement = doc.DocumentNode.Descendants("section")
                        .Where(node => node.GetAttributeValue("class", "").Contains("py-1")).FirstOrDefault();

                        string csvDate = downloadElement.Descendants("h4").Where(node => node.GetAttributeValue("class", "").Contains("f-weight-bold")).FirstOrDefault().InnerHtml;
                        string todaysDate = DateTime.Now.ToString(dateFormat);

                        IEnumerable<HtmlNode> downloadUrls = downloadElement.Descendants("a")
                        .Where(node => node.GetAttributeValue("href", "").Contains(".CSV"));

                        if (!downloadUrls.Any() || csvDate != todaysDate)
                        {
                            finished = true;
                        }

                        foreach (HtmlNode url in downloadUrls)
                        {

                            downloadsData.Add(new DownloadsDataPOCO
                            {
                                innerHtml = url.InnerHtml,
                                hrefDownload = url.Attributes["href"].Value
                            });
                        }
                        page++;
                    }

                    List<ProductPOCO> products = new List<ProductPOCO>();
                    DateTime lastUpdate = ProductHelpers.TodayAsLastUpdate();

                    foreach (RetailerBusinessUnitPOCO store in stores)
                    {
                        var downloadData = downloadsData.Where(x => x.innerHtml.Contains(store.filenameLookup, StringComparison.InvariantCultureIgnoreCase)).FirstOrDefault();

                        if (downloadData != null)
                        {
                            await using var stream = await _httpClient.GetStreamAsync(downloadData.hrefDownload);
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
                                    ProductPOCO product = new ProductPOCO();
                                    product.retailerID = store.retailerID;
                                    product.unitID = store.unitID;
                                    product.productName = columns[0];
                                    product.measureValue = ProductHelpers.ExtractDouble(columns[3], true);
                                    product.measureUnit = columns[4];
                                    product.price = ProductHelpers.ToDecimal(columns[5], true);
                                    product.pricePerMeasure = ProductHelpers.ToDecimal(columns[7], true);
                                    product.barcode = barcode;
                                    product.lastUpdate = lastUpdate;

                                    products.Add(product);
                                }

                            }

                            importLogs.Add(new ImportLog { retailerID = store.retailerID, unitID = store.unitID});
                        }
                    }

                    if (products.Any())
                    {
                        await InsertData(products, "ext_pricelist_konzum");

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
