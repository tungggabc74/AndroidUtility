using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using AndroidUtility.Core.Models;

namespace AndroidUtility.Core.Parsing
{
    public static class LogcatLineParser
    {
        // Matches:
        // 12-20 02:15:30.123  1234  5678 I ActivityManager: Displayed com.example/.MainActivity
        // 2026-12-20 02:15:30.123  1234  5678 D My Tag : Message text
        private static readonly Regex ThreadTimeRegex = new Regex(
            @"^(?<date>(?:\d{4}-)?\d{2}-\d{2}\s+\d{2}:\d{2}:\d{2}\.\d{3,6})\s+(?<pid>\d+)\s+(?<tid>\d+)\s+(?<level>[VDIWEFS])\s+(?<tag>[^:]*?)\s*:\s?(?<msg>.*)$",
            RegexOptions.Compiled);

        // Fallback brief format: I/ActivityManager( 1234): message
        private static readonly Regex BriefRegex = new Regex(
            @"^(?<level>[VDIWEFS])/(?<tag>[^\(]+)\(\s*(?<pid>\d+)\):\s?(?<msg>.*)$",
            RegexOptions.Compiled);

        public static LogcatEntry ParseLine(string line, long sequenceId, IDictionary<int, string> pidToPackage = null)
        {
            var raw = line ?? string.Empty;
            var entry = new LogcatEntry
            {
                SequenceId = sequenceId,
                RawLine = raw
            };

            if (string.IsNullOrWhiteSpace(raw))
            {
                entry.Message = string.Empty;
                return entry;
            }

            var match = ThreadTimeRegex.Match(raw);
            if (match.Success)
            {
                entry.TimestampText = match.Groups["date"].Value.Trim();
                entry.Timestamp = TryParseTimestamp(entry.TimestampText);

                int pid;
                if (int.TryParse(match.Groups["pid"].Value, out pid))
                {
                    entry.Pid = pid;
                    if (pidToPackage != null && pidToPackage.TryGetValue(pid, out var pkg))
                    {
                        entry.PackageName = pkg;
                    }
                }

                int tid;
                if (int.TryParse(match.Groups["tid"].Value, out tid))
                {
                    entry.Tid = tid;
                }

                entry.Level = ParseLevel(match.Groups["level"].Value);
                entry.Tag = match.Groups["tag"].Value.Trim();
                entry.Message = match.Groups["msg"].Value;
                return entry;
            }

            var briefMatch = BriefRegex.Match(raw);
            if (briefMatch.Success)
            {
                entry.Level = ParseLevel(briefMatch.Groups["level"].Value);
                entry.Tag = briefMatch.Groups["tag"].Value.Trim();
                int pid;
                if (int.TryParse(briefMatch.Groups["pid"].Value, out pid))
                {
                    entry.Pid = pid;
                    if (pidToPackage != null && pidToPackage.TryGetValue(pid, out var pkg))
                    {
                        entry.PackageName = pkg;
                    }
                }
                entry.Message = briefMatch.Groups["msg"].Value;
                return entry;
            }

            // System marker lines like "--------- beginning of main" or continuation lines
            entry.Level = raw.StartsWith("---------", StringComparison.Ordinal)
                ? LogcatLevel.Info
                : LogcatLevel.Unknown;
            entry.Tag = raw.StartsWith("---------", StringComparison.Ordinal) ? "logcat" : string.Empty;
            entry.Message = raw;
            return entry;
        }

        public static LogcatLevel ParseLevel(string levelChar)
        {
            if (string.IsNullOrWhiteSpace(levelChar))
            {
                return LogcatLevel.Unknown;
            }

            switch (char.ToUpperInvariant(levelChar.Trim()[0]))
            {
                case 'V': return LogcatLevel.Verbose;
                case 'D': return LogcatLevel.Debug;
                case 'I': return LogcatLevel.Info;
                case 'W': return LogcatLevel.Warning;
                case 'E': return LogcatLevel.Error;
                case 'F':
                case 'A': return LogcatLevel.Fatal;
                case 'S': return LogcatLevel.Silent;
                default: return LogcatLevel.Unknown;
            }
        }

        public static IDictionary<int, string> ParseProcessTable(string psOutput)
        {
            var map = new Dictionary<int, string>();
            if (string.IsNullOrWhiteSpace(psOutput))
            {
                return map;
            }

            var lines = psOutput.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var rawLine in lines)
            {
                var line = rawLine.Trim();
                if (string.IsNullOrEmpty(line) || line.StartsWith("USER", StringComparison.OrdinalIgnoreCase) ||
                    line.StartsWith("PID", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var parts = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2)
                {
                    continue;
                }

                // Format 1: "PID ARGS..." or "PID NAME" (from ps -A -o PID,ARGS / PID,NAME)
                int pid;
                if (int.TryParse(parts[0], out pid))
                {
                    var name = parts[1].Trim();
                    var slashIdx = name.LastIndexOf('/');
                    if (slashIdx >= 0 && slashIdx < name.Length - 1)
                    {
                        name = name.Substring(slashIdx + 1);
                    }
                    if (!string.IsNullOrWhiteSpace(name))
                    {
                        map[pid] = name;
                    }
                    continue;
                }

                // Format 2: "USER PID PPID ... NAME" (standard Android ps)
                if (parts.Length >= 3 && int.TryParse(parts[1], out pid))
                {
                    var name = parts[parts.Length - 1];
                    if (!string.IsNullOrWhiteSpace(name))
                    {
                        map[pid] = name;
                    }
                }
            }

            return map;
        }

        private static DateTime? TryParseTimestamp(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return null;
            }

            DateTime dt;
            if (DateTime.TryParseExact(text, "yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture, DateTimeStyles.None, out dt))
            {
                return dt;
            }

            if (DateTime.TryParseExact(DateTime.Now.Year + "-" + text, "yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture, DateTimeStyles.None, out dt))
            {
                return dt;
            }

            return null;
        }
    }
}
