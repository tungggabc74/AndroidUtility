using System;
using System.Collections.Generic;

namespace AndroidUtility.Core.Models
{
    public enum AdbCommandScope
    {
        Device = 0,
        Host = 1,
        Invalid = 2,
        InteractiveUnsupported = 3
    }

    public sealed class AdbConsoleCommandPlan
    {
        public AdbCommandScope Scope { get; set; }
        public List<string> EffectiveArguments { get; set; } = new List<string>();
        public string TargetSerial { get; set; } = string.Empty;
        public string DisplayCommand { get; set; } = string.Empty;
        public string Explanation { get; set; } = string.Empty;

        public bool CanExecute
        {
            get { return Scope == AdbCommandScope.Device || Scope == AdbCommandScope.Host; }
        }
    }

    public enum ConsoleEntryKind
    {
        Command = 0,
        StdOut = 1,
        StdErr = 2,
        System = 3,
        Warning = 4
    }

    public sealed class ConsoleOutputEntry
    {
        public DateTime Timestamp { get; set; }
        public string Text { get; set; }
        public ConsoleEntryKind Kind { get; set; }

        public ConsoleOutputEntry(string text, ConsoleEntryKind kind)
        {
            Timestamp = DateTime.Now;
            Text = text ?? string.Empty;
            Kind = kind;
        }
    }
}
