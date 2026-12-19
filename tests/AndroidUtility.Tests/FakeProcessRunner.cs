using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using AndroidUtility.Core.Interfaces;
using AndroidUtility.Core.Models;
using AndroidUtility.Core.Utilities;

namespace AndroidUtility.Tests
{
    internal sealed class FakeLongRunningProcess : ILongRunningProcess
    {
        public int? ProcessId { get; private set; }
        public bool IsRunning { get; private set; }
        public string FilePath { get; }
        public string FormattedArguments { get; }
        public ProcessExecutionRequest Request { get; }
        public bool WasStarted { get; private set; }
        public bool WasStopped { get; private set; }

        public event EventHandler<ProcessOutputEventArgs> OutputReceived;
        public event EventHandler<ProcessOutputEventArgs> ErrorReceived;
        public event EventHandler<ProcessExitedEventArgs> Exited;

        public FakeLongRunningProcess(ProcessExecutionRequest request)
        {
            Request = request;
            FilePath = request.FilePath;
            FormattedArguments = ProcessArgumentBuilder.Build(request.Arguments);
        }

        public void Start()
        {
            WasStarted = true;
            IsRunning = true;
            ProcessId = 4242;
        }

        public void Stop()
        {
            WasStopped = true;
            IsRunning = false;
            ProcessId = null;
        }

        public void EmitOutput(string line)
        {
            var h = OutputReceived;
            if (h != null) h(this, new ProcessOutputEventArgs(line, false));
        }

        public void EmitError(string line)
        {
            var h = ErrorReceived;
            if (h != null) h(this, new ProcessOutputEventArgs(line, true));
        }

        public void EmitExited(int exitCode)
        {
            IsRunning = false;
            ProcessId = null;
            var h = Exited;
            if (h != null) h(this, new ProcessExitedEventArgs(exitCode, TimeSpan.FromMilliseconds(50)));
        }

        public void Dispose()
        {
            Stop();
        }
    }

    internal sealed class FakeProcessRunner : IProcessRunner
    {
        private readonly Func<ProcessExecutionRequest, CancellationToken, Task<ProcessExecutionResult>> _handler;

        public List<ProcessExecutionRequest> RecordedRequests { get; } = new List<ProcessExecutionRequest>();
        public List<FakeLongRunningProcess> CreatedLongRunning { get; } = new List<FakeLongRunningProcess>();

        public FakeProcessRunner(Func<ProcessExecutionRequest, ProcessExecutionResult> syncHandler)
            : this((req, ct) => Task.FromResult(syncHandler(req)))
        {
        }

        public FakeProcessRunner(Func<ProcessExecutionRequest, CancellationToken, Task<ProcessExecutionResult>> asyncHandler)
        {
            _handler = asyncHandler ?? throw new ArgumentNullException(nameof(asyncHandler));
        }

        public Task<ProcessExecutionResult> ExecuteAsync(
            ProcessExecutionRequest request,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            RecordedRequests.Add(request);
            return _handler(request, cancellationToken);
        }

        public ILongRunningProcess CreateLongRunningProcess(ProcessExecutionRequest request)
        {
            RecordedRequests.Add(request);
            var proc = new FakeLongRunningProcess(request);
            CreatedLongRunning.Add(proc);
            return proc;
        }

        public void StopAllManagedProcesses()
        {
            foreach (var p in CreatedLongRunning)
            {
                p.Stop();
            }
        }

        public void Dispose()
        {
            StopAllManagedProcesses();
        }
    }
}
