using System;
using AndroidUtility.App.Infrastructure;
using AndroidUtility.App.ViewModels;
using AndroidUtility.Core.Services;
using Microsoft.UI.Xaml;

namespace AndroidUtility.App
{
    public partial class App : Application
    {
        private MainWindow _mainWindow;
        private MainViewModel _mainViewModel;

        public App()
        {
            InitializeComponent();
            UnhandledException += OnUnhandledException;
        }

        protected override void OnLaunched(LaunchActivatedEventArgs args)
        {
            var settingsService = new SettingsService();
            var processRunner = new ProcessRunner();
            var adbService = new AdbService(processRunner);
            var discoveryService = new DeviceDiscoveryService(adbService);
            var connectionManager = new DeviceConnectionManager(discoveryService);
            var deviceInfoService = new DeviceInfoService(adbService);
            var bridgeService = new AndroidBridgeService(adbService);
            var cacheService = new AppMetadataCacheService(settingsService.CacheDirectory);
            var appManagementService = new AppManagementService(adbService, bridgeService, cacheService);
            var appBackupService = new AppBackupService(adbService, appManagementService, settingsService.BackupsDirectory);
            var logcatService = new LogcatService(adbService);
            var scrcpyService = new ScrcpyService(processRunner, settingsService.ManagedToolsDirectory);
            var consoleService = new AdbConsoleService(adbService);
            var dialogService = new WinUiDialogService();
            var dispatcher = new UiDispatcher();

            _mainViewModel = new MainViewModel(
                processRunner,
                adbService,
                discoveryService,
                connectionManager,
                deviceInfoService,
                appManagementService,
                appBackupService,
                bridgeService,
                logcatService,
                scrcpyService,
                consoleService,
                settingsService,
                dialogService,
                dispatcher);

            _mainWindow = new MainWindow(_mainViewModel, dialogService);
            _mainWindow.Activate();
        }

        private void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
        {
            // Prevent silent crash on non-fatal UI exceptions
            e.Handled = true;
            _mainViewModel?.ShowBanner("Unexpected Error", e.Message, Microsoft.UI.Xaml.Controls.InfoBarSeverity.Error);
        }
    }
}
