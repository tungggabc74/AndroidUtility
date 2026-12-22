using System;
using AndroidUtility.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace AndroidUtility.App.Views
{
    public sealed partial class SettingsPage : Page
    {
        private SettingsViewModel _boundViewModel;

        public SettingsPage()
        {
            InitializeComponent();
            Loaded += OnPageLoaded;
            Unloaded += OnPageUnloaded;
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            DetachViewModel();
            DataContext = e.Parameter;
            if (e.Parameter is SettingsViewModel vm)
            {
                _boundViewModel = vm;
                _boundViewModel.ScrollToSectionRequested += OnScrollToSectionRequested;
            }
        }

        private void OnPageLoaded(object sender, RoutedEventArgs e)
        {
            if (_boundViewModel != null)
            {
                var target = _boundViewModel.ConsumePendingScrollTarget();
                if (target != SettingsSectionTarget.None)
                {
                    ScrollToSection(target);
                }
            }
        }

        private void OnPageUnloaded(object sender, RoutedEventArgs e)
        {
            DetachViewModel();
        }

        private void DetachViewModel()
        {
            if (_boundViewModel != null)
            {
                _boundViewModel.ScrollToSectionRequested -= OnScrollToSectionRequested;
                _boundViewModel = null;
            }
        }

        private void OnScrollToSectionRequested(object sender, SettingsSectionTarget target)
        {
            if (_boundViewModel != null)
            {
                _boundViewModel.ConsumePendingScrollTarget();
            }
            ScrollToSection(target);
        }

        private void ScrollToSection(SettingsSectionTarget target)
        {
            FrameworkElement element = null;
            switch (target)
            {
                case SettingsSectionTarget.Adb:
                    element = AdbSectionCard;
                    break;
                case SettingsSectionTarget.Bridge:
                    element = BridgeSectionCard;
                    break;
                case SettingsSectionTarget.Wireless:
                    element = WirelessSectionCard;
                    break;
                case SettingsSectionTarget.Scrcpy:
                    element = ScrcpySectionCard;
                    break;
                case SettingsSectionTarget.Preferences:
                    element = PreferencesSectionCard;
                    break;
            }

            if (element == null) return;

            // Defer slightly so visual tree measure/arrange completes before scrolling
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                try
                {
                    element.StartBringIntoView(new BringIntoViewOptions
                    {
                        AnimationDesired = true,
                        VerticalAlignmentRatio = 0.08
                    });
                }
                catch
                {
                }
            });
        }

        private void OnUseDetectedAdbClick(object sender, RoutedEventArgs e)
        {
            if (DataContext is SettingsViewModel vm && sender is Button btn && btn.Tag is string path)
            {
                vm.UseDetectedAdbCommand.Execute(path);
            }
        }

        private void OnForgetEndpointClick(object sender, RoutedEventArgs e)
        {
            if (DataContext is SettingsViewModel vm && sender is Button btn && btn.Tag is string endpoint)
            {
                vm.ForgetSavedEndpointCommand.Execute(endpoint);
            }
        }
    }
}
