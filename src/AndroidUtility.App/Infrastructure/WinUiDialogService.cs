using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AndroidUtility.Core.Models;
using AndroidUtility.Core.Parsing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace AndroidUtility.App.Infrastructure
{
    public enum WirelessDialogAction
    {
        Connect = 0,
        PairAndConnect = 1
    }

    public sealed class WirelessDialogResult
    {
        public WirelessDialogAction Action { get; set; }
        public string ConnectEndpoint { get; set; } = string.Empty;
        public string PairingEndpoint { get; set; } = string.Empty;
        public string PairingCode { get; set; } = string.Empty;
    }

    public interface IDialogService
    {
        Task<string> OpenFileAsync(string title, IReadOnlyList<string> fileExtensions);
        Task<IReadOnlyList<string>> OpenMultipleFilesAsync(string title, IReadOnlyList<string> fileExtensions);
        Task<string> SelectFolderAsync(string title);
        Task<string> SaveFileAsync(string title, string suggestedFileName, string fileTypeLabel, IReadOnlyList<string> fileExtensions);
        Task<bool> ConfirmAsync(string title, string message, string primaryButtonText = "Confirm", bool isDestructive = false);
        Task ShowInfoAsync(string title, string message);
        Task ShowErrorAsync(string title, string message);
        Task<string> PromptTextAsync(string title, string message, string placeholder, string primaryButtonText = "OK", string initialText = "");
        Task<WirelessDialogResult> PromptWirelessConnectionAsync(
            Func<CancellationToken, Task<IReadOnlyList<WirelessMdnsService>>> discoverServicesAsync);
        void CopyToClipboard(string text);
        Task<string> GetClipboardTextAsync();
    }

    public sealed class WinUiDialogService : IDialogService
    {
        private Window _window;

        public void AttachWindow(Window window)
        {
            _window = window;
        }

        private IntPtr GetHwnd()
        {
            return _window != null ? WindowNative.GetWindowHandle(_window) : IntPtr.Zero;
        }

        private XamlRoot GetXamlRoot()
        {
            return _window?.Content?.XamlRoot;
        }

        public async Task<string> OpenFileAsync(string title, IReadOnlyList<string> fileExtensions)
        {
            var picker = new FileOpenPicker
            {
                ViewMode = PickerViewMode.List,
                SuggestedStartLocation = PickerLocationId.Downloads
            };

            if (fileExtensions != null && fileExtensions.Count > 0)
            {
                foreach (var ext in fileExtensions)
                {
                    picker.FileTypeFilter.Add(ext.StartsWith(".") ? ext : "." + ext);
                }
            }
            else
            {
                picker.FileTypeFilter.Add("*");
            }

            InitializeWithWindow.Initialize(picker, GetHwnd());
            var file = await picker.PickSingleFileAsync();
            return file?.Path;
        }

        public async Task<IReadOnlyList<string>> OpenMultipleFilesAsync(string title, IReadOnlyList<string> fileExtensions)
        {
            var picker = new FileOpenPicker
            {
                ViewMode = PickerViewMode.List,
                SuggestedStartLocation = PickerLocationId.Downloads
            };

            if (fileExtensions != null && fileExtensions.Count > 0)
            {
                foreach (var ext in fileExtensions)
                {
                    picker.FileTypeFilter.Add(ext.StartsWith(".") ? ext : "." + ext);
                }
            }
            else
            {
                picker.FileTypeFilter.Add("*");
            }

            InitializeWithWindow.Initialize(picker, GetHwnd());
            var files = await picker.PickMultipleFilesAsync();
            return files != null ? files.Select(f => f.Path).ToList() : Array.Empty<string>();
        }

        public async Task<string> SelectFolderAsync(string title)
        {
            var picker = new FolderPicker
            {
                SuggestedStartLocation = PickerLocationId.ComputerFolder
            };
            picker.FileTypeFilter.Add("*");

            InitializeWithWindow.Initialize(picker, GetHwnd());
            var folder = await picker.PickSingleFolderAsync();
            return folder?.Path;
        }

        public async Task<string> SaveFileAsync(
            string title,
            string suggestedFileName,
            string fileTypeLabel,
            IReadOnlyList<string> fileExtensions)
        {
            var picker = new FileSavePicker
            {
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
                SuggestedFileName = suggestedFileName ?? string.Empty
            };

            var exts = (fileExtensions != null && fileExtensions.Count > 0)
                ? fileExtensions.Select(e => e.StartsWith(".") ? e : "." + e).ToList()
                : new List<string> { ".txt" };

            picker.FileTypeChoices.Add(string.IsNullOrWhiteSpace(fileTypeLabel) ? "Files" : fileTypeLabel, exts);

            InitializeWithWindow.Initialize(picker, GetHwnd());
            var file = await picker.PickSaveFileAsync();
            return file?.Path;
        }

        public async Task<bool> ConfirmAsync(string title, string message, string primaryButtonText = "Confirm", bool isDestructive = false)
        {
            var root = GetXamlRoot();
            if (root == null) return false;

            var dlg = new ContentDialog
            {
                XamlRoot = root,
                Title = title,
                Content = new TextBlock
                {
                    Text = message,
                    TextWrapping = TextWrapping.Wrap,
                    MaxWidth = 440
                },
                PrimaryButtonText = primaryButtonText,
                CloseButtonText = "Cancel",
                DefaultButton = isDestructive ? ContentDialogButton.Close : ContentDialogButton.Primary
            };

            var res = await dlg.ShowAsync();
            return res == ContentDialogResult.Primary;
        }

        public async Task ShowInfoAsync(string title, string message)
        {
            var root = GetXamlRoot();
            if (root == null) return;

            var dlg = new ContentDialog
            {
                XamlRoot = root,
                Title = title,
                Content = new TextBlock
                {
                    Text = message,
                    TextWrapping = TextWrapping.Wrap,
                    MaxWidth = 460
                },
                CloseButtonText = "OK",
                DefaultButton = ContentDialogButton.Close
            };

            await dlg.ShowAsync();
        }

        public Task ShowErrorAsync(string title, string message)
        {
            return ShowInfoAsync(title, message);
        }

        public async Task<string> PromptTextAsync(
            string title,
            string message,
            string placeholder,
            string primaryButtonText = "OK",
            string initialText = "")
        {
            var root = GetXamlRoot();
            if (root == null) return null;

            var panel = new StackPanel { Spacing = 10, MinWidth = 360 };
            if (!string.IsNullOrWhiteSpace(message))
            {
                panel.Children.Add(new TextBlock
                {
                    Text = message,
                    TextWrapping = TextWrapping.Wrap
                });
            }

            var inputBox = new TextBox
            {
                PlaceholderText = placeholder ?? string.Empty,
                Text = initialText ?? string.Empty
            };
            panel.Children.Add(inputBox);

            var dlg = new ContentDialog
            {
                XamlRoot = root,
                Title = title,
                Content = panel,
                PrimaryButtonText = primaryButtonText,
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Primary
            };

            var result = await dlg.ShowAsync();
            return result == ContentDialogResult.Primary ? inputBox.Text : null;
        }

        public async Task<WirelessDialogResult> PromptWirelessConnectionAsync(
            Func<CancellationToken, Task<IReadOnlyList<WirelessMdnsService>>> discoverServicesAsync)
        {
            var root = GetXamlRoot();
            if (root == null) return null;

            var discoveredServices = new List<WirelessMdnsService>();
            var scanCts = new CancellationTokenSource();

            var rootPanel = new StackPanel { Spacing = 12, Width = 460 };

            // Inline validation InfoBar
            var validationBar = new InfoBar
            {
                IsOpen = false,
                IsClosable = false,
                Severity = InfoBarSeverity.Error
            };
            rootPanel.Children.Add(validationBar);

            // Native Pivot for Connect vs Pair with Code (Android 11/12+)
            var connectEndpointBox = new TextBox
            {
                Header = "Device IP address & port",
                PlaceholderText = "192.168.1.50:5555 (or Android 11+ wireless port)"
            };
            AutomationProperties.SetName(connectEndpointBox, "Device IP and Port");

            var connectPanel = new StackPanel { Spacing = 8, Margin = new Thickness(0, 8, 0, 0) };
            connectPanel.Children.Add(new TextBlock
            {
                Text = "Connect to an already-paired Android 11+ device or an ADB TCP/IP device. Disconnecting later will never alter the device's wireless debugging setting.",
                TextWrapping = TextWrapping.Wrap,
                FontSize = 12,
                Opacity = 0.8
            });
            connectPanel.Children.Add(connectEndpointBox);

            var pairingEndpointBox = new TextBox
            {
                Header = "Pairing IP address & port",
                PlaceholderText = "192.168.1.50:37123"
            };
            AutomationProperties.SetName(pairingEndpointBox, "Pairing IP and Port");

            var pairingCodeBox = new TextBox
            {
                Header = "6-digit Wi-Fi pairing code",
                PlaceholderText = "123456",
                MaxLength = 12
            };
            AutomationProperties.SetName(pairingCodeBox, "Pairing Code");

            var optionalConnectBox = new TextBox
            {
                Header = "Connect IP & port after pairing (optional)",
                PlaceholderText = "Auto-detected via Wi-Fi mDNS if left blank"
            };
            AutomationProperties.SetName(optionalConnectBox, "Connect IP and Port Optional");

            var pairPanel = new StackPanel { Spacing = 8, Margin = new Thickness(0, 8, 0, 0) };
            pairPanel.Children.Add(new TextBlock
            {
                Text = "On Android 11 / 12+, open Developer options → Wireless debugging → Pair device with pairing code.",
                TextWrapping = TextWrapping.Wrap,
                FontSize = 12,
                Opacity = 0.8
            });
            pairPanel.Children.Add(pairingEndpointBox);
            pairPanel.Children.Add(pairingCodeBox);
            pairPanel.Children.Add(optionalConnectBox);

            var connectTab = new PivotItem { Header = "Connect", Content = connectPanel };
            AutomationProperties.SetName(connectTab, "Connect Mode Tab");

            var pairTab = new PivotItem { Header = "Pair with Code (Android 11+)", Content = pairPanel };
            AutomationProperties.SetName(pairTab, "Pair Mode Tab");

            var modePivot = new Pivot();
            modePivot.Items.Add(connectTab);
            modePivot.Items.Add(pairTab);
            rootPanel.Children.Add(modePivot);

            // Nearby Wi-Fi ADB services discovered via mDNS
            var mdnsHeaderGrid = new Grid();
            mdnsHeaderGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            mdnsHeaderGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var mdnsTitle = new TextBlock
            {
                Text = "Discovered on Wi-Fi (mDNS)",
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                FontSize = 12.5,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(mdnsTitle, 0);
            mdnsHeaderGrid.Children.Add(mdnsTitle);

            var rescanButton = new Button
            {
                Content = "Rescan",
                Padding = new Thickness(10, 4, 10, 4),
                FontSize = 12
            };
            AutomationProperties.SetName(rescanButton, "Rescan Wi-Fi Devices");
            Grid.SetColumn(rescanButton, 1);
            mdnsHeaderGrid.Children.Add(rescanButton);
            rootPanel.Children.Add(mdnsHeaderGrid);

            var mdnsStatusText = new TextBlock
            {
                Text = "Scanning local Wi-Fi for ADB devices...",
                FontSize = 12,
                Opacity = 0.75,
                TextWrapping = TextWrapping.Wrap
            };
            rootPanel.Children.Add(mdnsStatusText);

            var mdnsList = new ListView
            {
                MaxHeight = 140,
                SelectionMode = ListViewSelectionMode.None,
                IsItemClickEnabled = true,
                Visibility = Visibility.Collapsed
            };
            AutomationProperties.SetName(mdnsList, "Discovered Wi-Fi Devices");
            rootPanel.Children.Add(mdnsList);

            var dlg = new ContentDialog
            {
                XamlRoot = root,
                Title = "Connect Wireless Android Device",
                Content = rootPanel,
                PrimaryButtonText = "Connect",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Primary
            };

            modePivot.SelectionChanged += (s, e) =>
            {
                validationBar.IsOpen = false;
                dlg.PrimaryButtonText = modePivot.SelectedIndex == 1 ? "Pair & Connect" : "Connect";
            };

            mdnsList.ItemClick += (s, e) =>
            {
                if (!(e.ClickedItem is WirelessMdnsService svc)) return;
                validationBar.IsOpen = false;

                if (svc.ServiceType == WirelessMdnsServiceType.TlsPairing)
                {
                    modePivot.SelectedIndex = 1;
                    pairingEndpointBox.Text = svc.Endpoint;

                    // Auto-populate matching _adb-tls-connect._tcp endpoint for the same device if present
                    var matchingConnect = discoveredServices.FirstOrDefault(other =>
                        other.ServiceType == WirelessMdnsServiceType.TlsConnect &&
                        (string.Equals(other.ServiceName, svc.ServiceName, StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(other.Host, svc.Host, StringComparison.OrdinalIgnoreCase)));
                    if (matchingConnect != null)
                    {
                        optionalConnectBox.Text = matchingConnect.Endpoint;
                    }

                    pairingCodeBox.Focus(FocusState.Programmatic);
                }
                else
                {
                    modePivot.SelectedIndex = 0;
                    connectEndpointBox.Text = svc.Endpoint;
                    connectEndpointBox.Focus(FocusState.Programmatic);
                }
            };

            async Task RunMdnsScanAsync()
            {
                if (discoverServicesAsync == null)
                {
                    mdnsStatusText.Text = "Wi-Fi mDNS discovery is unavailable.";
                    return;
                }

                rescanButton.IsEnabled = false;
                mdnsStatusText.Text = "Scanning local Wi-Fi for ADB devices...";
                mdnsStatusText.Visibility = Visibility.Visible;

                try
                {
                    var found = await discoverServicesAsync(scanCts.Token);
                    if (scanCts.IsCancellationRequested) return;

                    discoveredServices.Clear();
                    mdnsList.Items.Clear();

                    if (found != null && found.Count > 0)
                    {
                        // Sort: Pairing first, then Wireless Debugging (TLS), then Legacy TCP/IP
                        var sorted = found
                            .OrderBy(f => f.ServiceType == WirelessMdnsServiceType.TlsPairing ? 0 :
                                          f.ServiceType == WirelessMdnsServiceType.TlsConnect ? 1 : 2)
                            .ThenBy(f => f.Endpoint, StringComparer.OrdinalIgnoreCase)
                            .ToList();

                        foreach (var item in sorted)
                        {
                            discoveredServices.Add(item);
                            mdnsList.Items.Add(item);
                        }

                        mdnsList.DisplayMemberPath = nameof(WirelessMdnsService.DisplaySummary);
                        mdnsList.Visibility = Visibility.Visible;
                        mdnsStatusText.Text = "Click a discovered service below to auto-fill its IP and port:";
                    }
                    else
                    {
                        mdnsList.Visibility = Visibility.Collapsed;
                        mdnsStatusText.Text = "No ADB mDNS services detected on this network. Enter the IP address and port manually above.";
                    }
                }
                catch (OperationCanceledException)
                {
                }
                catch
                {
                    mdnsList.Visibility = Visibility.Collapsed;
                    mdnsStatusText.Text = "Could not query Wi-Fi mDNS services. Enter the IP address and port manually above.";
                }
                finally
                {
                    if (!scanCts.IsCancellationRequested)
                    {
                        rescanButton.IsEnabled = true;
                    }
                }
            }

            rescanButton.Click += async (s, e) => await RunMdnsScanAsync();
            dlg.Opened += async (s, e) => await RunMdnsScanAsync();
            dlg.Closed += (s, e) =>
            {
                try { scanCts.Cancel(); } catch { }
                try { scanCts.Dispose(); } catch { }
            };

            dlg.PrimaryButtonClick += (s, args) =>
            {
                validationBar.IsOpen = false;
                if (modePivot.SelectedIndex == 0)
                {
                    if (string.IsNullOrWhiteSpace(connectEndpointBox.Text))
                    {
                        args.Cancel = true;
                        validationBar.Title = "Missing Endpoint";
                        validationBar.Message = "Enter a device IP address and port (for example, 192.168.1.50:5555).";
                        validationBar.IsOpen = true;
                    }
                }
                else
                {
                    var pairEp = (pairingEndpointBox.Text ?? string.Empty).Trim();
                    var pairCode = (pairingCodeBox.Text ?? string.Empty).Trim();
                    if (!AdbDeviceParser.TryParseHostAndPort(pairEp, out _, out _))
                    {
                        args.Cancel = true;
                        validationBar.Title = "Invalid Pairing Endpoint";
                        validationBar.Message = "Enter both IP address and pairing port shown on Android (for example, 192.168.1.50:37123).";
                        validationBar.IsOpen = true;
                    }
                    else if (string.IsNullOrWhiteSpace(pairCode))
                    {
                        args.Cancel = true;
                        validationBar.Title = "Missing Pairing Code";
                        validationBar.Message = "Enter the 6-digit Wi-Fi pairing code displayed on your Android device.";
                        validationBar.IsOpen = true;
                    }
                }
            };

            var dialogResult = await dlg.ShowAsync();
            if (dialogResult != ContentDialogResult.Primary)
            {
                return null;
            }

            if (modePivot.SelectedIndex == 1)
            {
                return new WirelessDialogResult
                {
                    Action = WirelessDialogAction.PairAndConnect,
                    PairingEndpoint = (pairingEndpointBox.Text ?? string.Empty).Trim(),
                    PairingCode = (pairingCodeBox.Text ?? string.Empty).Trim(),
                    ConnectEndpoint = (optionalConnectBox.Text ?? string.Empty).Trim()
                };
            }

            return new WirelessDialogResult
            {
                Action = WirelessDialogAction.Connect,
                ConnectEndpoint = (connectEndpointBox.Text ?? string.Empty).Trim()
            };
        }

        public void CopyToClipboard(string text)
        {
            if (text == null) return;
            try
            {
                var pkg = new DataPackage();
                pkg.SetText(text);
                Clipboard.SetContent(pkg);
            }
            catch
            {
            }
        }

        public async Task<string> GetClipboardTextAsync()
        {
            try
            {
                var view = Clipboard.GetContent();
                if (view != null && view.Contains(StandardDataFormats.Text))
                {
                    return await view.GetTextAsync();
                }
            }
            catch
            {
            }

            return string.Empty;
        }
    }
}
