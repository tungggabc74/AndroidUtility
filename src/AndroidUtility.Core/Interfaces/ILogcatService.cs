using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using AndroidUtility.Core.Models;

namespace AndroidUtility.Core.Interfaces
{
    public interface ILogcatService : IDisposable
    {
        bool IsStreaming { get; }
        string ActiveSerial { get; }

        event EventHandler<LogcatEntry> EntryReceived;
        event EventHandler<string> ErrorOccurred;
        event EventHandler<ProcessExitedEventArgs> StreamStopped;

        void Start(string deviceSerial);
        void Stop();

        Task<IDictionary<int, string>> GetProcessMapAsync(
            string deviceSerial,
            CancellationToken cancellationToken = default(CancellationToken));
    }
}
