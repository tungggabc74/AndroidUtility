using System;
using System.Collections.Generic;
using AndroidUtility.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace AndroidUtility.App.Views
{
    public sealed partial class LogcatPage : Page
    {
        private LogcatViewModel _vm;

        public LogcatPage()
        {
            InitializeComponent();
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            if (_vm != null) _vm.ScrollToEndRequested -= OnScrollToEndRequested;
            _vm = e.Parameter as LogcatViewModel;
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
            if (LogListView.Items.Count > 0)
            {
                LogListView.ScrollIntoView(LogListView.Items[LogListView.Items.Count - 1]);
            }
        }

        private void OnCopySelectedClick(object sender, RoutedEventArgs e)
        {
            if (_vm != null && LogListView.SelectedItems != null && LogListView.SelectedItems.Count > 0)
            {
                _vm.CopySelectedEntries(new List<object>(LogListView.SelectedItems));
            }
        }
    }
}
