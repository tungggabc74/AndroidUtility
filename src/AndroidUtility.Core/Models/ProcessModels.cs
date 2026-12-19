using System;
using System.Collections.Generic;

namespace AndroidUtility.Core.Models
{
    public sealed class ProcessExecutionRequest
    {
        public string FilePath { get; set; }
        public IReadOnlyList<string> Arguments { get; set; }
        public string WorkingDirectory { get; set; }
        public TimeSpan? Timeout { get; set; }
        public IDictionary<string, string> EnvironmentVariables { get; set; }

        public ProcessExecutionRequest(string filePath, IReadOnlyList<string> arguments)
        {
            FilePath = filePath;
            Arguments = arguments ?? Array.Empty<string>();
        }
    }

    public sealed class ProcessExecutionResult
    {
        public string FilePath { get; set; }
        public string FormattedArguments { get; set; }
        public int ExitCode { get; set; }
        public string StandardOutput { get; set; }
        public string StandardError { get; set; }
        public TimeSpan Duration { get; set; }
        public bool TimedOut { get; set; }
        public bool Cancelled { get; set; }
        public bool StartFailed { get; set; }
        public string StartErrorMessage { get; set; }

        public bool IsSuccess
        {
            get { return !StartFailed && !TimedOut && !Cancelled && ExitCode == 0; }
        }

        public string CombinedError
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(StartErrorMessage))
                {
                    return StartErrorMessage;
                }

                if (TimedOut)
                {
                    return "The operation timed out after " + Duration.TotalSeconds.ToString("0.0") + " seconds.";
                }

                if (Cancelled)
                {
                    return "The operation was cancelled.";
                }

                if (!string.IsNullOrWhiteSpace(StandardError))
                {
                    return StandardError.Trim();
                }

                if (!string.IsNullOrWhiteSpace(StandardOutput) && ExitCode != 0)
                {
                    return StandardOutput.Trim();
                }

                return ExitCode == 0 ? string.Empty : "Process exited with code " + ExitCode + ".";
            }
        }
    }

    public sealed class ProcessOutputEventArgs : EventArgs
    {
        public string Line { get; }
        public bool IsError { get; }
        public DateTime Timestamp { get; }

        public ProcessOutputEventArgs(string line, bool isError)
        {
            Line = line ?? string.Empty;
            IsError = isError;
            Timestamp = DateTime.Now;
        }
    }

    public sealed class ProcessExitedEventArgs : EventArgs
    {
        public int ExitCode { get; }
        public TimeSpan Duration { get; }

        public ProcessExitedEventArgs(int exitCode, TimeSpan duration)
        {
            ExitCode = exitCode;
            Duration = duration;
        }
    }
}
