using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using AndroidUtility.Core.Models;

namespace AndroidUtility.Core.Interfaces
{
    public interface IAdbService
    {
        string ConfiguredAdbPath { get; }
        string ResolvedAdbPath { get; }

        void SetConfiguredAdbPath(string path);

        IReadOnlyList<string> DetectLocalAdbInstallations();

        Task<AdbEnvironmentInfo> ValidateAdbAsync(
            string explicitPath = null,
            CancellationToken cancellationToken = default(CancellationToken));

        Task<ProcessExecutionResult> ExecuteHostCommandAsync(
            IReadOnlyList<string> arguments,
            TimeSpan? timeout = null,
            CancellationToken cancellationToken = default(CancellationToken));

        Task<ProcessExecutionResult> ExecuteDeviceCommandAsync(
            string deviceSerial,
            IReadOnlyList<string> arguments,
            TimeSpan? timeout = null,
            CancellationToken cancellationToken = default(CancellationToken));

        ILongRunningProcess CreateHostProcess(IReadOnlyList<string> arguments);

        ILongRunningProcess CreateDeviceProcess(string deviceSerial, IReadOnlyList<string> arguments);
    }
}
