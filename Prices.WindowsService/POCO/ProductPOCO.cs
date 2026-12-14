using System.Globalization;
using System.Text.RegularExpressions;

namespace Prices.WindowsService.POCO
{
    public class ProductPOCO
    {
        public int retailerID { get; set; }
        public int unitID { get; set; }
        public string productName { get; set;}
        public double measureValue { get; set;}
        public string measureUnit { get; set; }
        public decimal price { get; set; }
        public decimal pricePerMeasure { get; set; }
        public string barcode { get; set; }
        public DateTime lastUpdate { get; set; }
    }
}
