using System;
using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using AndroidUtility.Core.Models;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage.Streams;
using Windows.UI;

namespace AndroidUtility.App.Converters
{
    public sealed class BoolToVisibilityConverter : IValueConverter
    {
        public bool Invert { get; set; }

        public object Convert(object value, Type targetType, object parameter, string language)
        {
            var flag = value is bool b && b;
            if (Invert) flag = !flag;
            return flag ? Visibility.Visible : Visibility.Collapsed;
        }

        public object ConvertBack(object value, Type targetType, object parameter, string language)
        {
            var vis = value is Visibility v && v == Visibility.Visible;
            return Invert ? !vis : vis;
        }
    }

    public sealed class NullOrEmptyToVisibilityConverter : IValueConverter
    {
        public bool Invert { get; set; }

        public object Convert(object value, Type targetType, object parameter, string language)
        {
            var isEmpty = value == null || (value is string s && string.IsNullOrWhiteSpace(s));
            if (Invert) return isEmpty ? Visibility.Visible : Visibility.Collapsed;
            return isEmpty ? Visibility.Collapsed : Visibility.Visible;
        }

        public object ConvertBack(object value, Type targetType, object parameter, string language)
        {
            throw new NotSupportedException();
        }
    }

    public sealed class DeviceStateToBrushConverter : IValueConverter
    {
        private static readonly SolidColorBrush ConnectedBrush = new SolidColorBrush(Color.FromArgb(255, 16, 185, 129));
        private static readonly SolidColorBrush TransitionalBrush = new SolidColorBrush(Color.FromArgb(255, 59, 130, 246));
        private static readonly SolidColorBrush WarningBrush = new SolidColorBrush(Color.FromArgb(255, 245, 158, 11));
        private static readonly SolidColorBrush ErrorBrush = new SolidColorBrush(Color.FromArgb(255, 239, 68, 68));
        private static readonly SolidColorBrush NeutralBrush = new SolidColorBrush(Color.FromArgb(255, 138, 146, 158));

        public object Convert(object value, Type targetType, object parameter, string language)
        {
            if (!(value is DeviceConnectionState state)) return NeutralBrush;

            switch (state)
            {
                case DeviceConnectionState.Connected:
                    return ConnectedBrush;
                case DeviceConnectionState.Connecting:
                case DeviceConnectionState.Disconnecting:
                case DeviceConnectionState.Recovery:
                case DeviceConnectionState.Sideload:
                case DeviceConnectionState.Bootloader:
                    return TransitionalBrush;
                case DeviceConnectionState.Unauthorized:
                case DeviceConnectionState.Authorizing:
                case DeviceConnectionState.Offline:
                    return WarningBrush;
                case DeviceConnectionState.ConnectionFailed:
                case DeviceConnectionState.NoPermissions:
                    return ErrorBrush;
                default:
                    return NeutralBrush;
            }
        }

        public object ConvertBack(object value, Type targetType, object parameter, string language)
        {
            throw new NotSupportedException();
        }
    }

    public sealed class LogLevelToBrushConverter : IValueConverter
    {
        private static readonly SolidColorBrush VerboseBrush = new SolidColorBrush(Color.FromArgb(255, 142, 152, 164));
        private static readonly SolidColorBrush DebugBrush = new SolidColorBrush(Color.FromArgb(255, 74, 158, 255));
        private static readonly SolidColorBrush InfoBrush = new SolidColorBrush(Color.FromArgb(255, 46, 184, 114));
        private static readonly SolidColorBrush WarningBrush = new SolidColorBrush(Color.FromArgb(255, 230, 158, 28));
        private static readonly SolidColorBrush ErrorBrush = new SolidColorBrush(Color.FromArgb(255, 235, 77, 75));
        private static readonly SolidColorBrush FatalBrush = new SolidColorBrush(Color.FromArgb(255, 214, 27, 96));

        public object Convert(object value, Type targetType, object parameter, string language)
        {
            if (!(value is LogcatLevel level)) return VerboseBrush;

            switch (level)
            {
                case LogcatLevel.Debug: return DebugBrush;
                case LogcatLevel.Info: return InfoBrush;
                case LogcatLevel.Warning: return WarningBrush;
                case LogcatLevel.Error: return ErrorBrush;
                case LogcatLevel.Fatal: return FatalBrush;
                default: return VerboseBrush;
            }
        }

        public object ConvertBack(object value, Type targetType, object parameter, string language)
        {
            throw new NotSupportedException();
        }
    }

    public sealed class ConsoleKindToBrushConverter : IValueConverter
    {
        private static readonly SolidColorBrush CommandBrush = new SolidColorBrush(Color.FromArgb(255, 74, 158, 255));
        private static readonly SolidColorBrush ErrorBrush = new SolidColorBrush(Color.FromArgb(255, 239, 83, 80));
        private static readonly SolidColorBrush WarningBrush = new SolidColorBrush(Color.FromArgb(255, 240, 173, 78));
        private static readonly SolidColorBrush SystemBrush = new SolidColorBrush(Color.FromArgb(255, 138, 148, 160));

        public object Convert(object value, Type targetType, object parameter, string language)
        {
            if (!(value is ConsoleEntryKind kind)) return SystemBrush;

            switch (kind)
            {
                case ConsoleEntryKind.Command: return CommandBrush;
                case ConsoleEntryKind.StdErr: return ErrorBrush;
                case ConsoleEntryKind.Warning: return WarningBrush;
                case ConsoleEntryKind.System: return SystemBrush;
                default:
                    if (Application.Current != null &&
                        Application.Current.Resources.TryGetValue("TextFillColorPrimaryBrush", out var brush))
                    {
                        return brush;
                    }
                    return new SolidColorBrush(Colors.Gray);
            }
        }

        public object ConvertBack(object value, Type targetType, object parameter, string language)
        {
            throw new NotSupportedException();
        }
    }

    public sealed class BytesToBitmapImageConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language)
        {
            var bytes = value as byte[];
            if (bytes == null || bytes.Length == 0)
            {
                return null;
            }

            try
            {
                var bitmap = new BitmapImage();
                using (var stream = new InMemoryRandomAccessStream())
                {
                    using (var writer = new DataWriter(stream.GetOutputStreamAt(0)))
                    {
                        writer.WriteBytes(bytes);
                        writer.StoreAsync().AsTask().GetAwaiter().GetResult();
                        writer.DetachStream();
                    }
                    stream.Seek(0);
                    bitmap.SetSource(stream);
                }
                return bitmap;
            }
            catch
            {
                return null;
            }
        }

        public object ConvertBack(object value, Type targetType, object parameter, string language)
        {
            throw new NotSupportedException();
        }
    }
}
