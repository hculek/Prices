using HtmlAgilityPack;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using Prices.WindowsService.Database;
using Prices.WindowsService.Helpers;
using Prices.WindowsService.POCO;
using System.IO.Compression;
using System.Text;

namespace Prices.WindowsService.CSV_Jobs
{
    public class Base<T> : BackgroundService
    {
        internal readonly string _jobName;
        internal int _sleepMinutes = 15;
        internal int _sleepMinutesFail = 1440;

        private readonly ILogger<T> _logger;
        private readonly HtmlWeb _HtmlAgilityWeb;
        protected readonly IDbConnectionFactory _dbConnectionFactory;
        private readonly RetailersHelper _retailersHelper;
        protected readonly HttpClient _httpClient;
        public Base(ILogger<T> Logger, BaseJobDependencies dependencies)
        {
            _jobName = typeof(T).Name;
            _logger = Logger;
            _HtmlAgilityWeb = new HtmlWeb();
            _dbConnectionFactory = dependencies.DbConnectionFactory;
            _retailersHelper = dependencies.RetailersHelper;
            _httpClient = dependencies.HttpClient;
        }
        public virtual async Task Work() 
        { }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    _logger.LogInformation($"{_jobName} started.");
                    await Work();
                    _logger.LogInformation($"{_jobName} completed. Sleeping until {DateTime.Now.AddMinutes(_sleepMinutes)}.");
                    await Task.Delay(TimeSpan.FromMinutes(_sleepMinutes), stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, $"{_jobName} failed.");
                    await Task.Delay(TimeSpan.FromMinutes(_sleepMinutesFail), stoppingToken);
                }
            }
        }

        public override Task StartAsync(CancellationToken cancellationToken)
        {
            return base.StartAsync(cancellationToken);
        }

        public override Task StopAsync(CancellationToken cancellationToken)
        {
            return base.StopAsync(cancellationToken);
        }

        protected async Task<HtmlDocument> GetWebDocAsync(string url, Encoding? encoding = null)
        {
            _HtmlAgilityWeb.OverrideEncoding = encoding ?? Encoding.UTF8;
            return await _HtmlAgilityWeb.LoadFromWebAsync(url);
        }

        protected async Task DownloadCSVAsync(string downloadUrl, int retailerId, int storeId, string saveLocation)
        {
            byte[] csv = await _httpClient.GetByteArrayAsync(downloadUrl);
            await File.WriteAllBytesAsync(saveLocation + @$"\{retailerId}_{storeId}.csv", csv);
        }

        /// <summary>
        /// using (ZipArchive zip = await DownloadZipAsync(url))
        /// </summary>
        /// <param name="url"></param>
        /// <returns></returns>
        protected async Task<ZipArchive> DownloadZipAsync(string url) 
        {
            var stream = await _httpClient.GetStreamAsync(url);

            return new ZipArchive(stream, ZipArchiveMode.Read);
        }

        protected async Task SaveCsvFromZip(ZipArchiveEntry zip, int retailerId, int storeId, string saveLocation) 
        {
            string savePath = Path.Combine(saveLocation, $"{retailerId}_{storeId}.csv");
            
            await using (Stream zipStream = zip.Open())
            {
                await using (FileStream fs = File.Create(savePath))
                {
                    await zipStream.CopyToAsync(fs);
                }
            }
        }

        protected async Task<RetailerDataPOCO> GetRetailerBasicDataAsync(RetailersEnum retailer)
        {
            return await _retailersHelper.GetRetailerBasicData(retailer);
        }

        protected async Task<List<RetailerBusinessUnitPOCO>> GetStoresAsync(int retailerID)
        {
            List<RetailerBusinessUnitPOCO> result = new List<RetailerBusinessUnitPOCO>();

            try
            {
                using (NpgsqlConnection conn = _dbConnectionFactory.CreateConnection())
                {
                    string query = @"SELECT 
                                        u.retailer_id, 
                                        u.unit_id,
                                        u.filename_lookup
                                    from lkp_retailer_business_unit_data u
                                    where u.is_active = true
                                    and u.retailer_id = @retailerID";

                    await conn.OpenAsync();

                    using (NpgsqlCommand cmd = new NpgsqlCommand(query, conn))
                    {
                        cmd.Parameters.AddWithValue("@retailerID", retailerID);

                        using (NpgsqlDataReader reader = await cmd.ExecuteReaderAsync())
                        {
                            while (await reader.ReadAsync())
                            {
                                result.Add(new RetailerBusinessUnitPOCO
                                {
                                    retailerID = reader.GetInt32(reader.GetOrdinal("retailer_id")),
                                    unitID = reader.GetInt32(reader.GetOrdinal("unit_id")),
                                    filenameLookup = reader.GetValue(reader.GetOrdinal("filename_lookup")) as string
                                });
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex.Message);
            }
           
            return result;
        }


        protected async Task InsertData(List<ProductPOCO> products, string tableName)
        {
            try
            {
                await using (NpgsqlConnection conn = _dbConnectionFactory.CreateConnection())
                {
                    await conn.OpenAsync();

                    await using (NpgsqlTransaction transaction = await conn.BeginTransactionAsync())
                    {
                        await using (NpgsqlCommand cmdTruncate = new NpgsqlCommand($@"TRUNCATE TABLE {tableName};", conn, transaction))
                        {
                            await cmdTruncate.ExecuteNonQueryAsync();
                        }

                        await using (NpgsqlCommand cmdInsert = new NpgsqlCommand(
                            @$"INSERT INTO {tableName}(
	                        retailer_id, unit_id, product_name, measure_value, measure_unit, price, price_per_measure, barcode, last_update)
	                        VALUES (@retailerId, @unitId, @productName, @measureValue, @measureUnit, @price, @pricePerMeasure, @barcode, @lastUpdate);", conn, transaction))
                        {
                            cmdInsert.Parameters.Add("@retailerId", NpgsqlTypes.NpgsqlDbType.Integer);
                            cmdInsert.Parameters.Add("@unitId", NpgsqlTypes.NpgsqlDbType.Integer);
                            cmdInsert.Parameters.Add("@productName", NpgsqlTypes.NpgsqlDbType.Varchar);
                            cmdInsert.Parameters.Add("@measureValue", NpgsqlTypes.NpgsqlDbType.Double);
                            cmdInsert.Parameters.Add("@measureUnit", NpgsqlTypes.NpgsqlDbType.Varchar);
                            cmdInsert.Parameters.Add("@price", NpgsqlTypes.NpgsqlDbType.Money);
                            cmdInsert.Parameters.Add("@pricePerMeasure", NpgsqlTypes.NpgsqlDbType.Money);
                            cmdInsert.Parameters.Add("@barcode", NpgsqlTypes.NpgsqlDbType.Varchar);
                            cmdInsert.Parameters.Add("@lastUpdate", NpgsqlTypes.NpgsqlDbType.TimestampTz);


                            await cmdInsert.PrepareAsync();

                            foreach (var product in products)
                            {
                                cmdInsert.Parameters["@retailerId"].Value = product.retailerID;
                                cmdInsert.Parameters["@unitId"].Value = product.unitID;
                                cmdInsert.Parameters["productName"].Value = product.productName;
                                cmdInsert.Parameters["measureValue"].Value = product.measureValue;
                                cmdInsert.Parameters["measureUnit"].Value = product.measureUnit;
                                cmdInsert.Parameters["price"].Value = product.price;
                                cmdInsert.Parameters["pricePerMeasure"].Value = product.pricePerMeasure;
                                cmdInsert.Parameters["barcode"].Value = product.barcode;
                                cmdInsert.Parameters["lastUpdate"].Value = product.lastUpdate;
                                await cmdInsert.ExecuteNonQueryAsync();
                            }

                            await transaction.CommitAsync();
                        }
                    }
                }
            }
            catch (PostgresException ex) 
            { 
                _logger.LogError(ex, "Error while truncate insert to ext table");

            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error while truncate insert to ext table");
            }
        }


        protected async Task InsertImportLogs(List<ImportLog> importLogs) 
        {
            try
            {
                if (importLogs.Any())
                {
                    await using (NpgsqlConnection conn = _dbConnectionFactory.CreateConnection())
                    {
                        await conn.OpenAsync();

                        await using (NpgsqlTransaction transaction = await conn.BeginTransactionAsync())
                        {
                            await using (NpgsqlCommand cmd = new NpgsqlCommand(
                                @"INSERT INTO ext_import_logs (retailer_id, unit_id, last_update_date)
                              VALUES (@retailerId, @unitId, now())", conn, transaction))
                            {
                                cmd.Parameters.Add("@retailerId", NpgsqlTypes.NpgsqlDbType.Integer);
                                cmd.Parameters.Add("@unitId", NpgsqlTypes.NpgsqlDbType.Integer);

                                await cmd.PrepareAsync();

                                foreach (var log in importLogs)
                                {
                                    cmd.Parameters["@retailerId"].Value = log.retailerID;
                                    cmd.Parameters["@unitId"].Value = log.unitID;
                                    await cmd.ExecuteNonQueryAsync();
                                }

                                await transaction.CommitAsync();
                            }
                        }
                    }
                }  
            }
            catch (Exception ex)
            {
                _logger.LogError(ex.Message);
            }
        }

        protected void SetSleepMinutes(int minutes)
        {
            _sleepMinutes = minutes;
        }

        protected void SetSleepMinutesFail(int minutes)
        {
            _sleepMinutesFail = minutes;
        }
    }
}
