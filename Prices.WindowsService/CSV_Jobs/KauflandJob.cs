using Microsoft.Extensions.Logging;
using Microsoft.Playwright;
using Prices.WindowsService.Database;
using Prices.WindowsService.Helpers;
using System.Text.Json;
using Prices.WindowsService.POCO;

namespace Prices.WindowsService.CSV_Jobs
{
    public class KauflandJob : Base<KauflandJob>
    {
        private readonly ILogger<KauflandJob> _logger;
        private readonly string _basePageUrl = "https://www.kaufland.hr/akcije-novosti/popis-mpc.html";
        private readonly string _baseUrl = "https://www.kaufland.hr";
        private readonly int _downloadDays = 30;

        public KauflandJob(ILogger<KauflandJob> Logger, BaseJobDependencies Dependencies) 
            : base(Logger, Dependencies)
        {
            _logger = Logger;
        }

        public override async Task Work()
        {
            try
            {
                RetailerDataPOCO retailerData = await GetRetailerBasicDataAsync(RetailersEnum.KAUFLAND);

                List<RetailerBusinessUnitPOCO> stores = await GetStoresAsync(retailerData.retailerId);



                if (stores.Any())
                {
                    var storesDownloads = await GetStoresDownloadsAsync();

                    List<ImportLog> importLogs = new List<ImportLog>();
                    List<ProductPOCO> products = new List<ProductPOCO>();
                    DateTime lastUpdate = ProductHelpers.TodayAsLastUpdate();

                    foreach (var store in stores)
                    {
                        var storeDownloads = storesDownloads.Where(x => x.label.Contains(store.filenameLookup, StringComparison.InvariantCultureIgnoreCase)).TakeLast(_downloadDays);

                        string downloadUrl = ExtractTodaysDownloadUrl(storeDownloads);

                        if (!string.IsNullOrEmpty(downloadUrl))
                        {
                            //await DownloadCSVAsync(_baseUrl + downloadUrl, store.retailerID, store.unitID, retailerData.csvDirectory);

                            await using var stream = await _httpClient.GetStreamAsync(_baseUrl + downloadUrl);
                            using var reader = new StreamReader(stream);

                            await reader.ReadLineAsync();

                            string? line;

                            while ((line = await reader.ReadLineAsync()) != null)
                            {
                                if (String.IsNullOrWhiteSpace(line))
                                {
                                    continue;
                                }

                                var columns = line.Split('\t');

                                string barcode = columns[13];

                                if (!String.IsNullOrEmpty(barcode))
                                {
                                    string pricePerMeasure = !String.IsNullOrEmpty(columns[9]) ? columns[9] : "0";

                                    ProductPOCO product = new ProductPOCO();
                                    product.retailerID = store.retailerID;
                                    product.unitID = store.unitID;
                                    product.productName = columns[0];
                                    product.measureValue = ProductHelpers.ToDouble(columns[3], true);
                                    product.measureUnit = columns[4];
                                    product.price = ProductHelpers.ToDecimal(columns[5], true);
                                    product.pricePerMeasure = ProductHelpers.ToDecimal(pricePerMeasure, true);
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
                        await InsertData(products, "ext_pricelist_kaufland");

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


        public async Task<IEnumerable<Store>> GetStoresDownloadsAsync() 
        {
            IEnumerable<Store> result = new List<Store>();
             
            using (var playwright = await Playwright.CreateAsync())
            {
                await using (var browser = await playwright.Chromium.LaunchAsync(new()
                {
                    Headless = true,
                    Channel = "msedge"
                }))
                {
                    var context = await browser.NewContextAsync();
                    var page = await context.NewPageAsync();

                    await page.GotoAsync(_basePageUrl);
                    await page.WaitForLoadStateAsync(LoadState.NetworkIdle);

                    var assetList = page.Locator("div[data-component='AssetList']");
                    string dataProps = await assetList.GetAttributeAsync("data-props");
                    var vueProps = JsonSerializer.Deserialize<VueProps>(dataProps);
                    string jsonPath = vueProps?.settings?.dataUrlAssets;

                    var jsonUrl = new Uri(new Uri(_baseUrl), jsonPath).ToString();
                    var response = await page.APIRequest.GetAsync(jsonUrl);

                    if (response.Ok)
                    {
                        string jsonContent = await response.TextAsync();

                        if (!String.IsNullOrEmpty(jsonContent))
                        {
                            result = JsonSerializer.Deserialize<IEnumerable<Store>>(jsonContent);

                        }
                    }
                }
            }

            return result;
        }

        public string ExtractTodaysDownloadUrl(IEnumerable<Store> storeDownloads, double? day = 0)
        {
            string downloadUrl = string.Empty;
            int availableCount = storeDownloads.Count();

            var currentDate = DateTime.Today.AddDays(-day.Value).ToString("yyyyMMdd");

            for (int i = availableCount - 1; i >= 0; i--)
            {
                var storeDownload = storeDownloads.ElementAt(i);

                if (storeDownload.path.Contains(currentDate))
                {
                    downloadUrl = storeDownload.path;
                }
                else
                {
                    continue;
                }
            }

            if (string.IsNullOrEmpty(downloadUrl))
            {
                if (day < availableCount)
                {
                    day++;
                    downloadUrl = ExtractTodaysDownloadUrl(storeDownloads, day);
                }
                
            }

            return downloadUrl;
        }
    }
}
