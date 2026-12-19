using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using AndroidUtility.Core.Models;

namespace AndroidUtility.Core.Utilities
{
    public sealed class DeviceSessionSnapshot
    {
        public long Generation { get; }
        public AndroidDevice Device { get; }
        public CancellationToken CancellationToken { get; }

        public DeviceSessionSnapshot(long generation, AndroidDevice device, CancellationToken cancellationToken)
        {
            Generation = generation;
            Device = device;
            CancellationToken = cancellationToken;
        }

        public string Serial
        {
            get { return Device != null ? Device.Serial : string.Empty; }
        }
    }

    public sealed class DeviceSessionChangedEventArgs : EventArgs
    {
        public DeviceSessionSnapshot PreviousSession { get; }
        public DeviceSessionSnapshot NewSession { get; }
        public bool SerialChanged { get; }

        public DeviceSessionChangedEventArgs(
            DeviceSessionSnapshot previousSession,
            DeviceSessionSnapshot newSession,
            bool serialChanged)
        {
            PreviousSession = previousSession;
            NewSession = newSession;
            SerialChanged = serialChanged;
        }
    }

    /// <summary>
    /// Enforces a single active Android device session at a time, cancelling in-flight operations
    /// and advancing a monotonic session generation whenever the active device switches, disconnects,
    /// or becomes unavailable.
    /// </summary>
    public sealed class DeviceSessionManager : IDisposable
    {
        private readonly object _syncLock = new object();
        private long _generation;
        private AndroidDevice _activeDevice;
        private CancellationTokenSource _sessionCts = new CancellationTokenSource();
        private bool _disposed;

        public event EventHandler<DeviceSessionChangedEventArgs> SessionChanged;

        public DeviceSessionSnapshot CurrentSession
        {
            get
            {
                lock (_syncLock)
                {
                    return new DeviceSessionSnapshot(_generation, _activeDevice, _sessionCts.Token);
                }
            }
        }

        public AndroidDevice ActiveDevice
        {
            get
            {
                lock (_syncLock)
                {
                    return _activeDevice;
                }
            }
        }

        public string ActiveSerial
        {
            get
            {
                lock (_syncLock)
                {
                    return _activeDevice != null ? _activeDevice.Serial : string.Empty;
                }
            }
        }

        public long CurrentGeneration
        {
            get
            {
                lock (_syncLock)
                {
                    return _generation;
                }
            }
        }

        public bool IsCurrentSession(long generation, string serial)
        {
            lock (_syncLock)
            {
                if (_generation != generation)
                {
                    return false;
                }

                if (_activeDevice == null)
                {
                    return string.IsNullOrEmpty(serial);
                }

                return string.Equals(_activeDevice.Serial, serial, StringComparison.Ordinal);
            }
        }

        public DeviceSessionSnapshot SelectDevice(AndroidDevice device)
        {
            DeviceSessionSnapshot previous;
            DeviceSessionSnapshot next;
            bool serialChanged;
            CancellationTokenSource oldCts = null;

            lock (_syncLock)
            {
                if (_disposed)
                {
                    throw new ObjectDisposedException(nameof(DeviceSessionManager));
                }

                var oldSerial = _activeDevice != null ? _activeDevice.Serial : string.Empty;
                var newSerial = device != null ? device.Serial : string.Empty;
                var oldOnline = _activeDevice != null && _activeDevice.IsOnline;
                var newOnline = device != null && device.IsOnline;

                serialChanged = !string.Equals(oldSerial, newSerial, StringComparison.Ordinal);
                var availabilityChanged = !serialChanged && (oldOnline != newOnline);

                if (!serialChanged && !availabilityChanged)
                {
                    _activeDevice = device;
                    return new DeviceSessionSnapshot(_generation, _activeDevice, _sessionCts.Token);
                }

                previous = new DeviceSessionSnapshot(_generation, _activeDevice, _sessionCts.Token);
                oldCts = _sessionCts;
                _generation++;
                _activeDevice = device;
                _sessionCts = new CancellationTokenSource();
                next = new DeviceSessionSnapshot(_generation, _activeDevice, _sessionCts.Token);
            }

            SafeCancelAndDispose(oldCts);

            var handler = SessionChanged;
            if (handler != null)
            {
                handler(this, new DeviceSessionChangedEventArgs(previous, next, serialChanged));
            }

            return next;
        }

        public DeviceSessionSnapshot ClearSelection()
        {
            return SelectDevice(null);
        }

        public DeviceSessionSnapshot ReconcileDevices(IReadOnlyList<AndroidDevice> discoveredDevices, bool autoSelectFirstIfNone = true)
        {
            var list = discoveredDevices ?? Array.Empty<AndroidDevice>();
            var currentSerial = ActiveSerial;

            if (!string.IsNullOrEmpty(currentSerial))
            {
                var matching = list.FirstOrDefault(d => string.Equals(d.Serial, currentSerial, StringComparison.Ordinal));
                if (matching != null)
                {
                    if (matching.IsExplicitlyDisconnected)
                    {
                        // Active device was explicitly disconnected -> remove from active session
                        return SelectDevice(null);
                    }

                    return SelectDevice(matching);
                }

                return SelectDevice(null);
            }

            if (autoSelectFirstIfNone && list.Count > 0)
            {
                // Never auto-select an explicitly disconnected or failed/offline device
                var preferred = list.FirstOrDefault(d => d.IsOnline);
                if (preferred != null)
                {
                    return SelectDevice(preferred);
                }
            }

            return CurrentSession;
        }

        private static void SafeCancelAndDispose(CancellationTokenSource cts)
        {
            if (cts == null) return;
            try { cts.Cancel(); } catch (ObjectDisposedException) { }
            try { cts.Dispose(); } catch (ObjectDisposedException) { }
        }

        public void Dispose()
        {
            CancellationTokenSource ctsToDispose;
            lock (_syncLock)
            {
                if (_disposed) return;
                _disposed = true;
                ctsToDispose = _sessionCts;
                _sessionCts = null;
            }

            SafeCancelAndDispose(ctsToDispose);
        }
    }
}
