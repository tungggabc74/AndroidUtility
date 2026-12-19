using System;
using System.IO;
using System.Linq;
using AndroidUtility.App.Infrastructure;
using AndroidUtility.App.ViewModels;
using AndroidUtility.App.Views;
using AndroidUtility.Core.Models;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Graphics;
using WinRT.Interop;

namespace AndroidUtility.App
{
    public sealed partial class MainWindow : Window
    {
        private readonly MainViewModel _viewModel;
        private readonly WinUiDialogService _dialogService;
        private AppWindow _appWindow;
        private bool _isInitialized;

        public MainWindow(MainViewModel viewModel, WinUiDialogService dialogService)
        {
            _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
            _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));

            InitializeComponent();

            RootGrid.DataContext = _viewModel;
            _dialogService.AttachWindow(this);
            _viewModel.AttachDispatcher(DispatcherQueue);

            ConfigureWindowAndTitleBar();

            _viewModel.AppearanceChanged += OnAppearanceChanged;
            _viewModel.NavigationRequested += OnNavigationRequested;
            Closed += OnWindowClosed;

            RootGrid.Loaded += OnRootLoaded;
        }

        private void ConfigureWindowAndTitleBar()
        {
            ExtendsContentIntoTitleBar = true;
            SetTitleBar(AppTitleBar);

            var hwnd = WindowNative.GetWindowHandle(this);
            var windowId = Win32Interop.GetWindowIdFromWindow(hwnd);
            _appWindow = AppWindow.GetFromWindowId(windowId);

            var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico");
            if (File.Exists(iconPath))
            {
                _appWindow.SetIcon(iconPath);
            }

            RestoreWindowGeometry();
        }

        private void RestoreWindowGeometry()
        {
            var s = _viewModel.CurrentSettings;
            if (_appWindow == null || s == null) return;

            var width = (int)Math.Max(980, Math.Min(3840, s.WindowWidth));
            var height = (int)Math.Max(660, Math.Min(2160, s.WindowHeight));
            _appWindow.Resize(new SizeInt32(width, height));

            if (s.WindowLeft.HasValue && s.WindowTop.HasValue &&
                s.WindowLeft.Value >= -50 && s.WindowTop.Value >= -50)
            {
                _appWindow.Move(new PointInt32((int)s.WindowLeft.Value, (int)s.WindowTop.Value));
            }

            if (s.IsWindowMaximized && _appWindow.Presenter is OverlappedPresenter presenter)
            {
                presenter.Maximize();
            }
        }

        private async void OnRootLoaded(object sender, RoutedEventArgs e)
        {
            if (_isInitialized) return;
            _isInitialized = true;

            ApplyAppearance(_viewModel.CurrentSettings.AppearanceMode);
            NavigateToSection(NavigationSection.Dashboard);
            await _viewModel.InitializeAsync();
        }

        private void OnAppearanceChanged(object sender, AppAppearanceMode mode)
        {
            ApplyAppearance(mode);
        }

        private void ApplyAppearance(AppAppearanceMode mode)
        {
            ElementTheme theme;
            switch (mode)
            {
                case AppAppearanceMode.Light:
                    theme = ElementTheme.Light;
                    break;
                case AppAppearanceMode.Dark:
                    theme = ElementTheme.Dark;
                    break;
                default:
                    theme = ElementTheme.Default;
                    break;
            }

            RootGrid.RequestedTheme = theme;
        }

        private void OnNavigationRequested(object sender, NavigationSection section)
        {
            NavigateToSection(section);
        }

        private void OnNavigationSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
        {
            if (args.IsSettingsSelected)
            {
                NavigateToSection(NavigationSection.Settings);
                return;
            }

            if (args.SelectedItem is NavigationViewItem item && item.Tag is string tag)
            {
                if (Enum.TryParse<NavigationSection>(tag, out var section))
                {
                    NavigateToSection(section);
                }
            }
        }

        private void NavigateToSection(NavigationSection section)
        {
            // Keep NavigationView selection synced
            if (section == NavigationSection.Settings)
            {
                if (!ReferenceEquals(MainNavView.SelectedItem, MainNavView.SettingsItem))
                {
                    MainNavView.SelectedItem = MainNavView.SettingsItem;
                }
            }
            else
            {
                var targetTag = section.ToString();
                var matchingItem = MainNavView.MenuItems
                    .OfType<NavigationViewItem>()
                    .FirstOrDefault(i => string.Equals(i.Tag as string, targetTag, StringComparison.Ordinal));
                if (matchingItem != null && !ReferenceEquals(MainNavView.SelectedItem, matchingItem))
                {
                    MainNavView.SelectedItem = matchingItem;
                }
            }

            Type pageType;
            object parameter;
            switch (section)
            {
                case NavigationSection.DeviceInfo:
                    pageType = typeof(DeviceInfoPage);
                    parameter = _viewModel.Dashboard;
                    break;
                case NavigationSection.Applications:
                    pageType = typeof(ApplicationsPage);
                    parameter = _viewModel.Applications;
                    break;
                case NavigationSection.Mirroring:
                    pageType = typeof(MirroringPage);
                    parameter = _viewModel.Mirroring;
                    break;
                case NavigationSection.Logcat:
                    pageType = typeof(LogcatPage);
                    parameter = _viewModel.Logcat;
                    break;
                case NavigationSection.Console:
                    pageType = typeof(AdbConsolePage);
                    parameter = _viewModel.Console;
                    break;
                case NavigationSection.Settings:
                    pageType = typeof(SettingsPage);
                    parameter = _viewModel.Settings;
                    break;
                default:
                    pageType = typeof(DashboardPage);
                    parameter = _viewModel.Dashboard;
                    break;
            }

            if (ContentFrame.CurrentSourcePageType != pageType)
            {
                ContentFrame.Navigate(pageType, parameter);
            }
        }

        private void OnWindowClosed(object sender, WindowEventArgs args)
        {
            try
            {
                if (_appWindow != null)
                {
                    var isMax = _appWindow.Presenter is OverlappedPresenter p && p.State == OverlappedPresenterState.Maximized;
                    _viewModel.SaveWindowGeometry(
                        _appWindow.Size.Width,
                        _appWindow.Size.Height,
                        _appWindow.Position.X,
                        _appWindow.Position.Y,
                        isMax);
                }
            }
            catch
            {
            }

            _viewModel.Shutdown();
        }
    }
}
