using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using AndroidUtility.Core.Models;

namespace AndroidUtility.Core.Parsing
{
    public static class ScrcpyOutputParser
    {
        private static readonly Regex VersionRegex = new Regex(@"scrcpy\s+v?(\d+\.\d+(?:\.\d+)?)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex FlagRegex = new Regex(@"(--[a-z0-9][a-z0-9\-]*)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        public static ScrcpyCapabilities ParseCapabilities(string versionOutput, string helpOutput)
        {
            var caps = new ScrcpyCapabilities();

            if (!string.IsNullOrWhiteSpace(versionOutput))
            {
                var firstLine = versionOutput.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)[0].Trim();
                caps.VersionText = firstLine;

                var m = VersionRegex.Match(versionOutput);
                if (m.Success)
                {
                    caps.VersionText = "scrcpy " + m.Groups[1].Value;
                    Version parsed;
                    if (Version.TryParse(m.Groups[1].Value, out parsed))
                    {
                        caps.ParsedVersion = parsed;
                    }
                }
            }

            if (!string.IsNullOrWhiteSpace(helpOutput))
            {
                foreach (Match match in FlagRegex.Matches(helpOutput))
                {
                    caps.SupportedFlags.Add(match.Groups[1].Value.ToLowerInvariant());
                }
            }

            // If help output was unavailable (e.g. partial probe), infer baseline capabilities from version
            if (caps.SupportedFlags.Count == 0 && caps.ParsedVersion != null)
            {
                caps.SupportedFlags.Add("--window-title");
                caps.SupportedFlags.Add("--max-size");
                caps.SupportedFlags.Add("--max-fps");
                caps.SupportedFlags.Add("--record");
                caps.SupportedFlags.Add("--stay-awake");
                caps.SupportedFlags.Add("--turn-screen-off");
                caps.SupportedFlags.Add("--always-on-top");
                caps.SupportedFlags.Add("--fullscreen");
                caps.SupportedFlags.Add("--window-borderless");
                caps.SupportedFlags.Add("--no-control");

                if (caps.ParsedVersion.Major >= 2)
                {
                    caps.SupportedFlags.Add("--no-audio");
                    caps.SupportedFlags.Add("--audio-source");
                    caps.SupportedFlags.Add("--no-window");
                    caps.SupportedFlags.Add("--display-orientation");
                    caps.SupportedFlags.Add("--display-id");
                }
                else
                {
                    caps.SupportedFlags.Add("--no-display");
                    caps.SupportedFlags.Add("--rotation");
                    caps.SupportedFlags.Add("--display");
                }

                if (caps.ParsedVersion.Major >= 3)
                {
                    caps.SupportedFlags.Add("--capture-orientation");
                }
            }

            return caps;
        }
    }
}
