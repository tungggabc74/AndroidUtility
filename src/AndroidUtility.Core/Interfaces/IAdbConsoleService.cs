using System;
using AndroidUtility.Core.Models;

namespace AndroidUtility.Core.Interfaces
{
    public interface IAdbConsoleService : IDisposable
    {
        bool IsRunning { get; }

        event EventHandler<ConsoleOutputEntry> OutputReceived;
        event EventHandler<ProcessExitedEventArgs> CommandFinished;

        AdbConsoleCommandPlan PlanCommand(string rawInput, string activeDeviceSerial);
        void ExecutePlan(AdbConsoleCommandPlan plan);
        void CancelRunningCommand();
    }
}
