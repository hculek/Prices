using DocumentFormat.OpenXml.Office2016.Drawing.ChartDrawing;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Prices.WindowsService.Helpers
{
    public static class ProductHelpers
    {
        public static decimal ToDecimal(string input, bool normalize = false)
        {
            if (normalize)
            {
                input = ChangeDecimalSeparator(input);
            }

            return decimal.Parse(input, CultureInfo.InvariantCulture);
        }

        public static decimal ExtractDecimal(string input, bool normalize = false)
        {
            input = Regex.Match(input, @"\d+(\.\d+)?").Value;

            if (normalize)
            {
                input = ChangeDecimalSeparator(input);
            }

            return Decimal.Parse(input, CultureInfo.InvariantCulture);
        }


        public static double ToDouble(string input, bool normalize = false)
        {
            if (normalize)
            {
                input = ChangeDecimalSeparator(input);
            }

            return Double.Parse(input, CultureInfo.InvariantCulture);
        }

        public static double ExtractDouble(string input, bool normalize = false)
        {
            if (normalize)
            {
                input = ChangeDecimalSeparator(input);
            }

            input = Regex.Match(input, @"\d+(\.\d+)?").Value;

            return Double.Parse(input, CultureInfo.InvariantCulture);
        }

        public static string ChangeDecimalSeparator(string input)
        {
            return input.Replace(',', '.');
        }

        public static DateTime getLastUpdate(string date, string dateFormat) 
        {
            return DateTime.ParseExact(date, dateFormat, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal | DateTimeStyles.AdjustToUniversal)
                   + DateTime.Now.TimeOfDay;
        }

        public static DateTime TodayAsLastUpdate()
        {
            return DateTime.UtcNow;
        }
    }
}
