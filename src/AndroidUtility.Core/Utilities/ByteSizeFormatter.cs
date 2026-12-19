using System;
using System.Globalization;
using AndroidUtility.Core.Models;

namespace AndroidUtility.Core.Utilities
{
    public static class ByteSizeFormatter
    {
        private static readonly string[] Units = { "B", "KB", "MB", "GB", "TB" };

        public static string FormatBytes(long bytes)
        {
            if (bytes < 0)
            {
                return AppConstants.Unavailable;
            }

            double value = bytes;
            var unitIndex = 0;
            while (value >= 1024.0 && unitIndex < Units.Length - 1)
            {
                value /= 1024.0;
                unitIndex++;
            }

            if (unitIndex == 0)
            {
                return bytes.ToString(CultureInfo.InvariantCulture) + " B";
            }

            return value.ToString(value >= 100 ? "0.0" : "0.00", CultureInfo.InvariantCulture) + " " + Units[unitIndex];
        }

        public static string FormatKilobytes(long kilobytes)
        {
            if (kilobytes < 0)
            {
                return AppConstants.Unavailable;
            }

            return FormatBytes(kilobytes * 1024L);
        }
    }
}
