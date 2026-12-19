using AndroidUtility.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace AndroidUtility.App.Views
{
    public sealed partial class SettingsPage : Page
    {
        public SettingsPage()
        {
            InitializeComponent();
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            DataContext = e.Parameter;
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
