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

    public sealed class ConfirmCheckboxResult
    {
        public bool Confirmed { get; set; }
        public bool IsChecked { get; set; }
    }

    public sealed class DisplayEditDialogResult
    {
        public bool ApplyRequested { get; set; }
        public bool ResetResolution { get; set; }
        public bool ResetDensity { get; set; }
        public int? Width { get; set; }
        public int? Height { get; set; }
        public int? DensityDpi { get; set; }
    }

    public interface IDialogService
    {
        Task<string> OpenFileAsync(string title, IReadOnlyList<string> fileExtensions);
        Task<IReadOnlyList<string>> OpenMultipleFilesAsync(string title, IReadOnlyList<string> fileExtensions);
        Task<string> SelectFolderAsync(string title);
        Task<string> SaveFileAsync(string title, string suggestedFileName, string fileTypeLabel, IReadOnlyList<string> fileExtensions);
        Task<bool> ConfirmAsync(string title, string message, string primaryButtonText = "Confirm", bool isDestructive = false);
        Task<ConfirmCheckboxResult> ConfirmWithCheckboxAsync(
            string title,
            string message,
            string checkboxLabel,
            bool defaultChecked = true,
            string primaryButtonText = "Confirm",
            bool isDestructive = false);
        Task ShowInfoAsync(string title, string message);
        Task ShowErrorAsync(string title, string message);
        Task<string> PromptTextAsync(string title, string message, string placeholder, string primaryButtonText = "OK", string initialText = "");
        Task<WirelessDialogResult> PromptWirelessConnectionAsync(
            Func<CancellationToken, Task<IReadOnlyList<WirelessMdnsService>>> discoverServicesAsync);
        Task<DisplayEditDialogResult> PromptDisplayEditAsync(DisplayInfo currentDisplay);
        Task ShowDeviceBackupsDialogAsync(
            string deviceDisplayName,
            string deviceStableId,
            string backupsFolder,
            Func<IReadOnlyList<AppBackupRecord>> loadBackups,
            Func<CancellationToken, Task<IReadOnlyList<string>>> loadUninstalledSystemPackages,
            Func<AppBackupRecord, Task<AppOperationResult>> restoreBackupAsync,
            Func<string, Task<AppOperationResult>> restoreSystemPackageAsync,
            Func<AppBackupRecord, bool> deleteBackup);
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

        public async Task<ConfirmCheckboxResult> ConfirmWithCheckboxAsync(
            string title,
            string message,
            string checkboxLabel,
            bool defaultChecked = true,
            string primaryButtonText = "Confirm",
            bool isDestructive = false)
        {
            var root = GetXamlRoot();
            if (root == null) return new ConfirmCheckboxResult();

            var panel = new StackPanel { Spacing = 12, MaxWidth = 460 };
            panel.Children.Add(new TextBlock
            {
                Text = message,
                TextWrapping = TextWrapping.Wrap
            });

            var check = new CheckBox
            {
                Content = checkboxLabel,
                IsChecked = defaultChecked
            };
            panel.Children.Add(check);

            var dlg = new ContentDialog
            {
                XamlRoot = root,
                Title = title,
                Content = panel,
                PrimaryButtonText = primaryButtonText,
                CloseButtonText = "Cancel",
                DefaultButton = isDestructive ? ContentDialogButton.Close : ContentDialogButton.Primary
            };

            var res = await dlg.ShowAsync();
            return new ConfirmCheckboxResult
            {
                Confirmed = res == ContentDialogResult.Primary,
                IsChecked = check.IsChecked == true
            };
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

        public async Task<DisplayEditDialogResult> PromptDisplayEditAsync(DisplayInfo currentDisplay)
        {
            var root = GetXamlRoot();
            if (root == null) return null;

            var disp = currentDisplay ?? new DisplayInfo();
            var rootPanel = new StackPanel { Spacing = 12, Width = 440 };

            var validationBar = new InfoBar
            {
                IsOpen = false,
                IsClosable = false,
                Severity = InfoBarSeverity.Error
            };
            rootPanel.Children.Add(validationBar);

            rootPanel.Children.Add(new TextBlock
            {
                Text = "Safely override display resolution (wm size) or density (wm density). You can restore physical defaults at any time.",
                TextWrapping = TextWrapping.Wrap,
                FontSize = 12,
                Opacity = 0.8
            });

            rootPanel.Children.Add(new TextBlock
            {
                Text = "Current: " + disp.ScreenResolution + "  •  " + disp.DisplayDensity,
                FontSize = 12,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap
            });

            var presets = new[]
            {
                "Custom",
                "1280 x 720 (720p Landscape)",
                "1920 x 1080 (1080p Landscape)",
                "1080 x 1920 (1080p Portrait)",
                "1080 x 2400 (FHD+ Portrait)",
                "720 x 1280 (720p Portrait)"
            };
            var presetCombo = new ComboBox
            {
                Header = "Resolution Preset",
                ItemsSource = presets,
                SelectedIndex = 0,
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            rootPanel.Children.Add(presetCombo);

            var sizeGrid = new Grid { ColumnSpacing = 10 };
            sizeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            sizeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var widthBox = new TextBox
            {
                Header = "Width (px)",
                PlaceholderText = "e.g. 1920",
                Text = disp.EffectiveWidth.HasValue ? disp.EffectiveWidth.Value.ToString() : string.Empty
            };
            AutomationProperties.SetName(widthBox, "Display Width");
            Grid.SetColumn(widthBox, 0);
            sizeGrid.Children.Add(widthBox);

            var heightBox = new TextBox
            {
                Header = "Height (px)",
                PlaceholderText = "e.g. 1080",
                Text = disp.EffectiveHeight.HasValue ? disp.EffectiveHeight.Value.ToString() : string.Empty
            };
            AutomationProperties.SetName(heightBox, "Display Height");
            Grid.SetColumn(heightBox, 1);
            sizeGrid.Children.Add(heightBox);
            rootPanel.Children.Add(sizeGrid);

            var resetResCheck = new CheckBox { Content = "Reset resolution to physical default (wm size reset)" };
            rootPanel.Children.Add(resetResCheck);

            var dpiBox = new TextBox
            {
                Header = "Display Density (DPI)",
                PlaceholderText = "e.g. 240 or 420 (72–960)",
                Text = disp.EffectiveDensity.HasValue ? disp.EffectiveDensity.Value.ToString() : string.Empty
            };
            AutomationProperties.SetName(dpiBox, "Display Density");
            rootPanel.Children.Add(dpiBox);

            var resetDpiCheck = new CheckBox { Content = "Reset density to physical default (wm density reset)" };
            rootPanel.Children.Add(resetDpiCheck);

            presetCombo.SelectionChanged += (s, e) =>
            {
                var sel = presetCombo.SelectedItem as string ?? string.Empty;
                if (sel.StartsWith("1280 x 720")) { widthBox.Text = "1280"; heightBox.Text = "720"; resetResCheck.IsChecked = false; }
                else if (sel.StartsWith("1920 x 1080")) { widthBox.Text = "1920"; heightBox.Text = "1080"; resetResCheck.IsChecked = false; }
                else if (sel.StartsWith("1080 x 1920")) { widthBox.Text = "1080"; heightBox.Text = "1920"; resetResCheck.IsChecked = false; }
                else if (sel.StartsWith("1080 x 2400")) { widthBox.Text = "1080"; heightBox.Text = "2400"; resetResCheck.IsChecked = false; }
                else if (sel.StartsWith("720 x 1280")) { widthBox.Text = "720"; heightBox.Text = "1280"; resetResCheck.IsChecked = false; }
            };

            resetResCheck.Checked += (s, e) => { widthBox.IsEnabled = false; heightBox.IsEnabled = false; presetCombo.IsEnabled = false; };
            resetResCheck.Unchecked += (s, e) => { widthBox.IsEnabled = true; heightBox.IsEnabled = true; presetCombo.IsEnabled = true; };
            resetDpiCheck.Checked += (s, e) => { dpiBox.IsEnabled = false; };
            resetDpiCheck.Unchecked += (s, e) => { dpiBox.IsEnabled = true; };

            var dlg = new ContentDialog
            {
                XamlRoot = root,
                Title = "Edit Display Settings",
                Content = rootPanel,
                PrimaryButtonText = "Apply",
                SecondaryButtonText = "Reset Both",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Primary
            };

            DisplayEditDialogResult parsedResult = null;
            dlg.PrimaryButtonClick += (s, args) =>
            {
                validationBar.IsOpen = false;
                var result = new DisplayEditDialogResult
                {
                    ApplyRequested = true,
                    ResetResolution = resetResCheck.IsChecked == true,
                    ResetDensity = resetDpiCheck.IsChecked == true
                };

                if (!result.ResetResolution)
                {
                    var wText = (widthBox.Text ?? string.Empty).Trim();
                    var hText = (heightBox.Text ?? string.Empty).Trim();
                    if (!string.IsNullOrEmpty(wText) || !string.IsNullOrEmpty(hText))
                    {
                        if (!int.TryParse(wText, out var w) || !int.TryParse(hText, out var h) ||
                            w < 240 || w > 7680 || h < 240 || h > 7680)
                        {
                            args.Cancel = true;
                            validationBar.Title = "Invalid Resolution";
                            validationBar.Message = "Width and height must both be whole numbers between 240 and 7680 px.";
                            validationBar.IsOpen = true;
                            return;
                        }
                        result.Width = w;
                        result.Height = h;
                    }
                }

                if (!result.ResetDensity)
                {
                    var dText = (dpiBox.Text ?? string.Empty).Trim();
                    if (!string.IsNullOrEmpty(dText))
                    {
                        if (!int.TryParse(dText, out var d) || d < 72 || d > 960)
                        {
                            args.Cancel = true;
                            validationBar.Title = "Invalid Density";
                            validationBar.Message = "Display density must be a whole number between 72 and 960 dpi.";
                            validationBar.IsOpen = true;
                            return;
                        }
                        result.DensityDpi = d;
                    }
                }

                parsedResult = result;
            };

            var dialogOutcome = await dlg.ShowAsync();
            if (dialogOutcome == ContentDialogResult.Secondary)
            {
                return new DisplayEditDialogResult
                {
                    ApplyRequested = true,
                    ResetResolution = true,
                    ResetDensity = true
                };
            }

            return dialogOutcome == ContentDialogResult.Primary ? parsedResult : null;
        }

        public async Task ShowDeviceBackupsDialogAsync(
            string deviceDisplayName,
            string deviceStableId,
            string backupsFolder,
            Func<IReadOnlyList<AppBackupRecord>> loadBackups,
            Func<CancellationToken, Task<IReadOnlyList<string>>> loadUninstalledSystemPackages,
            Func<AppBackupRecord, Task<AppOperationResult>> restoreBackupAsync,
            Func<string, Task<AppOperationResult>> restoreSystemPackageAsync,
            Func<AppBackupRecord, bool> deleteBackup)
        {
            var root = GetXamlRoot();
            if (root == null) return;

            var cts = new CancellationTokenSource();
            var rootPanel = new StackPanel { Spacing = 10, Width = 540 };

            rootPanel.Children.Add(new TextBlock
            {
                Text = string.Format("Bound strictly to {0} ({1}). Backups from other devices are never shown or mixed here.", deviceDisplayName, deviceStableId),
                TextWrapping = TextWrapping.Wrap,
                FontSize = 12,
                Opacity = 0.8
            });

            var statusBar = new InfoBar { IsOpen = false, IsClosable = true };
            rootPanel.Children.Add(statusBar);

            var busyBar = new ProgressBar { IsIndeterminate = true, Visibility = Visibility.Collapsed };
            rootPanel.Children.Add(busyBar);

            // Tab 1: Saved Backups (This Device)
            var backupsList = new ListView
            {
                Height = 250,
                SelectionMode = ListViewSelectionMode.Single
            };
            AutomationProperties.SetName(backupsList, "Device Backups List");

            var backupsEmptyText = new TextBlock
            {
                Text = "No app backups saved for this device yet. Use Backup or check 'Back up before uninstalling' on any app.",
                TextWrapping = TextWrapping.Wrap,
                FontSize = 12,
                Opacity = 0.75,
                Visibility = Visibility.Collapsed
            };

            var restoreBackupBtn = new Button { Content = "Restore to Device", IsEnabled = false };
            var deleteBackupBtn = new Button { Content = "Delete Backup", IsEnabled = false };
            var openFolderBtn = new Button { Content = "Open Backups Folder" };

            var backupsBtnRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            backupsBtnRow.Children.Add(restoreBackupBtn);
            backupsBtnRow.Children.Add(deleteBackupBtn);
            backupsBtnRow.Children.Add(openFolderBtn);

            var backupsPanel = new StackPanel { Spacing = 8, Margin = new Thickness(0, 8, 0, 0) };
            backupsPanel.Children.Add(backupsEmptyText);
            backupsPanel.Children.Add(backupsList);
            backupsPanel.Children.Add(backupsBtnRow);

            // Tab 2: Uninstalled System Apps (User 0)
            var uninstalledList = new ListView
            {
                Height = 250,
                SelectionMode = ListViewSelectionMode.Single
            };
            AutomationProperties.SetName(uninstalledList, "Uninstalled System Apps List");

            var uninstalledInfoText = new TextBlock
            {
                Text = "Scanning system packages uninstalled for user 0...",
                TextWrapping = TextWrapping.Wrap,
                FontSize = 12,
                Opacity = 0.75
            };

            var restoreSysBtn = new Button { Content = "Restore System App (install-existing)", IsEnabled = false };
            var rescanSysBtn = new Button { Content = "Refresh" };
            var sysBtnRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            sysBtnRow.Children.Add(restoreSysBtn);
            sysBtnRow.Children.Add(rescanSysBtn);

            var sysPanel = new StackPanel { Spacing = 8, Margin = new Thickness(0, 8, 0, 0) };
            sysPanel.Children.Add(uninstalledInfoText);
            sysPanel.Children.Add(uninstalledList);
            sysPanel.Children.Add(sysBtnRow);

            var pivot = new Pivot();
            pivot.Items.Add(new PivotItem { Header = "Saved Backups", Content = backupsPanel });
            pivot.Items.Add(new PivotItem { Header = "Force-Uninstalled System Apps", Content = sysPanel });
            rootPanel.Children.Add(pivot);

            var currentBackups = new List<AppBackupRecord>();

            void ReloadBackupsList()
            {
                currentBackups.Clear();
                backupsList.Items.Clear();
                var loaded = loadBackups?.Invoke() ?? Array.Empty<AppBackupRecord>();
                foreach (var b in loaded)
                {
                    currentBackups.Add(b);
                    var sp = new StackPanel { Spacing = 2, Margin = new Thickness(0, 4, 0, 4) };
                    sp.Children.Add(new TextBlock
                    {
                        Text = b.DisplayTitle + "  (" + b.VersionName + ")",
                        FontWeight = Microsoft.UI.Text.FontWeights.SemiBold
                    });
                    sp.Children.Add(new TextBlock
                    {
                        Text = b.PackageName + "  •  " + b.BackupTypeDisplay,
                        FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Consolas"),
                        FontSize = 11.5,
                        Opacity = 0.8
                    });
                    sp.Children.Add(new TextBlock
                    {
                        Text = b.BackedUpAtLocalDisplay + "  •  " + b.RestoreMethodSummary,
                        FontSize = 11,
                        Opacity = 0.7
                    });
                    backupsList.Items.Add(sp);
                }

                backupsEmptyText.Visibility = currentBackups.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                backupsList.Visibility = currentBackups.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
                restoreBackupBtn.IsEnabled = false;
                deleteBackupBtn.IsEnabled = false;
            }

            async Task ReloadUninstalledSystemAsync()
            {
                uninstalledList.Items.Clear();
                restoreSysBtn.IsEnabled = false;
                uninstalledInfoText.Text = "Scanning system packages uninstalled for user 0...";
                try
                {
                    var pkgs = await loadUninstalledSystemPackages(cts.Token);
                    if (cts.IsCancellationRequested) return;
                    foreach (var p in pkgs)
                    {
                        uninstalledList.Items.Add(p);
                    }
                    uninstalledInfoText.Text = pkgs.Count == 0
                        ? "No force-uninstalled system packages detected on this device."
                        : string.Format("{0} system package(s) uninstalled for user 0 can be restored via install-existing:", pkgs.Count);
                }
                catch (OperationCanceledException)
                {
                }
                catch (Exception ex)
                {
                    uninstalledInfoText.Text = "Could not query uninstalled system packages: " + ex.Message;
                }
            }

            backupsList.SelectionChanged += (s, e) =>
            {
                var hasSel = backupsList.SelectedIndex >= 0 && backupsList.SelectedIndex < currentBackups.Count;
                restoreBackupBtn.IsEnabled = hasSel;
                deleteBackupBtn.IsEnabled = hasSel;
            };

            uninstalledList.SelectionChanged += (s, e) =>
            {
                restoreSysBtn.IsEnabled = uninstalledList.SelectedItem is string;
            };

            restoreBackupBtn.Click += async (s, e) =>
            {
                var idx = backupsList.SelectedIndex;
                if (idx < 0 || idx >= currentBackups.Count) return;
                var rec = currentBackups[idx];
                busyBar.Visibility = Visibility.Visible;
                restoreBackupBtn.IsEnabled = false;
                deleteBackupBtn.IsEnabled = false;
                try
                {
                    var res = await restoreBackupAsync(rec);
                    statusBar.Title = res.Success ? "Restore Succeeded" : "Restore Failed";
                    statusBar.Message = res.Success ? res.Summary : res.Details;
                    statusBar.Severity = res.Success ? InfoBarSeverity.Success : InfoBarSeverity.Error;
                    statusBar.IsOpen = true;
                    if (res.Success) await ReloadUninstalledSystemAsync();
                }
                finally
                {
                    busyBar.Visibility = Visibility.Collapsed;
                    var hasSel = backupsList.SelectedIndex >= 0 && backupsList.SelectedIndex < currentBackups.Count;
                    restoreBackupBtn.IsEnabled = hasSel;
                    deleteBackupBtn.IsEnabled = hasSel;
                }
            };

            deleteBackupBtn.Click += (s, e) =>
            {
                var idx = backupsList.SelectedIndex;
                if (idx < 0 || idx >= currentBackups.Count) return;
                var rec = currentBackups[idx];
                if (deleteBackup(rec))
                {
                    statusBar.Title = "Backup Deleted";
                    statusBar.Message = "Removed backup for " + rec.DisplayTitle + ".";
                    statusBar.Severity = InfoBarSeverity.Informational;
                    statusBar.IsOpen = true;
                    ReloadBackupsList();
                }
            };

            openFolderBtn.Click += (s, e) =>
            {
                try
                {
                    if (!string.IsNullOrWhiteSpace(backupsFolder))
                    {
                        System.IO.Directory.CreateDirectory(backupsFolder);
                        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(backupsFolder) { UseShellExecute = true });
                    }
                }
                catch
                {
                }
            };

            restoreSysBtn.Click += async (s, e) =>
            {
                if (!(uninstalledList.SelectedItem is string pkg)) return;
                busyBar.Visibility = Visibility.Visible;
                restoreSysBtn.IsEnabled = false;
                try
                {
                    var res = await restoreSystemPackageAsync(pkg);
                    statusBar.Title = res.Success ? "System App Restored" : "Restore Failed";
                    statusBar.Message = res.Success ? res.Summary : res.Details;
                    statusBar.Severity = res.Success ? InfoBarSeverity.Success : InfoBarSeverity.Error;
                    statusBar.IsOpen = true;
                    if (res.Success) await ReloadUninstalledSystemAsync();
                }
                finally
                {
                    busyBar.Visibility = Visibility.Collapsed;
                    restoreSysBtn.IsEnabled = uninstalledList.SelectedItem is string;
                }
            };

            rescanSysBtn.Click += async (s, e) => await ReloadUninstalledSystemAsync();

            var dlg = new ContentDialog
            {
                XamlRoot = root,
                Title = "Backups & Restore — " + deviceDisplayName,
                Content = rootPanel,
                CloseButtonText = "Close",
                DefaultButton = ContentDialogButton.Close
            };

            dlg.Opened += async (s, e) =>
            {
                ReloadBackupsList();
                await ReloadUninstalledSystemAsync();
            };

            dlg.Closed += (s, e) =>
            {
                try { cts.Cancel(); } catch { }
                try { cts.Dispose(); } catch { }
            };

            await dlg.ShowAsync();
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
