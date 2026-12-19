using System;
using AndroidUtility.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using Windows.System;

namespace AndroidUtility.App.Views
{
    public sealed partial class AdbConsolePage : Page
    {
        private AdbConsoleViewModel _vm;

        public AdbConsolePage()
        {
            InitializeComponent();
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            if (_vm != null) _vm.ScrollToEndRequested -= OnScrollToEndRequested;
            _vm = e.Parameter as AdbConsoleViewModel;
            DataContext = _vm;
            if (_vm != null) _vm.ScrollToEndRequested += OnScrollToEndRequested;
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            base.OnNavigatedFrom(e);
            if (_vm != null) _vm.ScrollToEndRequested -= OnScrollToEndRequested;
        }

        private void OnScrollToEndRequested(object sender, EventArgs e)
        {
            if (ConsoleListView.Items.Count > 0)
            {
                ConsoleListView.ScrollIntoView(ConsoleListView.Items[ConsoleListView.Items.Count - 1]);
            }
        }

        private void OnQuickCommandClick(object sender, RoutedEventArgs e)
        {
            if (_vm != null && sender is Button btn && btn.Content is string cmd)
            {
                _vm.RunQuickCommand.Execute(cmd);
            }
        }

        private void OnCommandInputKeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (_vm == null) return;

            if (e.Key == VirtualKey.Enter)
            {
                e.Handled = true;
                if (_vm.ExecuteCommand.CanExecute(null))
                {
                    _vm.ExecuteCommand.Execute(null);
                }
            }
            else if (e.Key == VirtualKey.Up)
            {
                e.Handled = true;
                _vm.NavigateHistoryUp();
                CommandTextBox.SelectionStart = CommandTextBox.Text.Length;
            }
            else if (e.Key == VirtualKey.Down)
            {
                e.Handled = true;
                _vm.NavigateHistoryDown();
                CommandTextBox.SelectionStart = CommandTextBox.Text.Length;
            }
        }
    }
}
