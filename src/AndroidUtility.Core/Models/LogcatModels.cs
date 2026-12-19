using System;

namespace AndroidUtility.Core.Models
{
    public enum LogcatLevel
    {
        Unknown = 0,
        Verbose = 1,
        Debug = 2,
        Info = 3,
        Warning = 4,
        Error = 5,
        Fatal = 6,
        Silent = 7
    }

    public sealed class LogcatEntry
    {
        public long SequenceId { get; set; }
        public string TimestampText { get; set; } = string.Empty;
        public DateTime? Timestamp { get; set; }
        public int? Pid { get; set; }
        public int? Tid { get; set; }
        public LogcatLevel Level { get; set; } = LogcatLevel.Unknown;
        public string Tag { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;
        public string PackageName { get; set; } = string.Empty;
        public string RawLine { get; set; } = string.Empty;

        public string LevelCode
        {
            get
            {
                switch (Level)
                {
                    case LogcatLevel.Verbose: return "V";
                    case LogcatLevel.Debug: return "D";
                    case LogcatLevel.Info: return "I";
                    case LogcatLevel.Warning: return "W";
                    case LogcatLevel.Error: return "E";
                    case LogcatLevel.Fatal: return "F";
                    case LogcatLevel.Silent: return "S";
                    default: return "?";
                }
            }
        }

        public string PidText
        {
            get { return Pid.HasValue ? Pid.Value.ToString() : string.Empty; }
        }

        public string TidText
        {
            get { return Tid.HasValue ? Tid.Value.ToString() : string.Empty; }
        }

        public string FormatForExport()
        {
            if (string.IsNullOrEmpty(TimestampText) && !Pid.HasValue && string.IsNullOrEmpty(Tag))
            {
                return RawLine;
            }

            var pkgPart = string.IsNullOrWhiteSpace(PackageName) ? string.Empty : " [" + PackageName + "]";
            return string.Format("{0} {1,5} {2,5} {3} {4}{5}: {6}",
                TimestampText,
                PidText,
                TidText,
                LevelCode,
                Tag,
                pkgPart,
                Message);
        }
    }

    public sealed class LogcatFilter
    {
        public string SearchText { get; set; } = string.Empty;
        public bool CaseSensitive { get; set; }
        public LogcatLevel MinimumLevel { get; set; } = LogcatLevel.Verbose;
        public string TagFilter { get; set; } = string.Empty;
        public string PidFilter { get; set; } = string.Empty;
        public string PackageFilter { get; set; } = string.Empty;

        public bool Matches(LogcatEntry entry)
        {
            if (entry == null)
            {
                return false;
            }

            if (entry.Level != LogcatLevel.Unknown && entry.Level < MinimumLevel)
            {
                return false;
            }

            var comparison = CaseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

            if (!string.IsNullOrWhiteSpace(TagFilter))
            {
                if (string.IsNullOrEmpty(entry.Tag) || entry.Tag.IndexOf(TagFilter.Trim(), comparison) < 0)
                {
                    return false;
                }
            }

            if (!string.IsNullOrWhiteSpace(PidFilter))
            {
                var pidQuery = PidFilter.Trim();
                if (!entry.Pid.HasValue || entry.Pid.Value.ToString().IndexOf(pidQuery, StringComparison.Ordinal) < 0)
                {
                    return false;
                }
            }

            if (!string.IsNullOrWhiteSpace(PackageFilter))
            {
                var pkgQuery = PackageFilter.Trim();
                var matchesPackage = !string.IsNullOrEmpty(entry.PackageName) &&
                                     entry.PackageName.IndexOf(pkgQuery, StringComparison.OrdinalIgnoreCase) >= 0;
                var matchesTag = !string.IsNullOrEmpty(entry.Tag) &&
                                 entry.Tag.IndexOf(pkgQuery, StringComparison.OrdinalIgnoreCase) >= 0;
                if (!matchesPackage && !matchesTag)
                {
                    return false;
                }
            }

            if (!string.IsNullOrWhiteSpace(SearchText))
            {
                var q = SearchText.Trim();
                var inMessage = !string.IsNullOrEmpty(entry.Message) && entry.Message.IndexOf(q, comparison) >= 0;
                var inTag = !string.IsNullOrEmpty(entry.Tag) && entry.Tag.IndexOf(q, comparison) >= 0;
                var inPkg = !string.IsNullOrEmpty(entry.PackageName) && entry.PackageName.IndexOf(q, comparison) >= 0;
                var inRaw = !string.IsNullOrEmpty(entry.RawLine) && entry.RawLine.IndexOf(q, comparison) >= 0;
                if (!inMessage && !inTag && !inPkg && !inRaw)
                {
                    return false;
                }
            }

            return true;
        }
    }
}
