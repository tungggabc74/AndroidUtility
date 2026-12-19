using System;
using System.Threading;
using System.Threading.Tasks;
using AndroidUtility.Core.Models;

namespace AndroidUtility.Core.Interfaces
{
    public interface ILongRunningProcess : IDisposable
    {
        int? ProcessId { get; }
        bool IsRunning { get; }
        string FilePath { get; }
        string FormattedArguments { get; }

        event EventHandler<ProcessOutputEventArgs> OutputReceived;
        event EventHandler<ProcessOutputEventArgs> ErrorReceived;
        event EventHandler<ProcessExitedEventArgs> Exited;

        void Start();
        void Stop();
    }

    public interface IProcessRunner : IDisposable
    {
        Task<ProcessExecutionResult> ExecuteAsync(
            ProcessExecutionRequest request,
            CancellationToken cancellationToken = default(CancellationToken));

        ILongRunningProcess CreateLongRunningProcess(ProcessExecutionRequest request);

        void StopAllManagedProcesses();
    }
}
