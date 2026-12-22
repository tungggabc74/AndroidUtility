using System;
using System.Linq;
using AndroidUtility.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Windows.ApplicationModel.DataTransfer;

namespace AndroidUtility.App.Views
{
    public sealed partial class ApplicationsPage : Page
    {
        public ApplicationsPage()
        {
            InitializeComponent();
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            DataContext = e.Parameter;
            SyncSelectionMode();
        }

        private void OnMultiSelectModeChanged(object sender, RoutedEventArgs e)
        {
            SyncSelectionMode();
        }

        private void SyncSelectionMode()
        {
            if (DataContext is ApplicationsViewModel vm)
            {
                AppsListView.SelectionMode = vm.IsMultiSelectMode
                    ? ListViewSelectionMode.Multiple
                    : ListViewSelectionMode.Single;
                vm.SetMultiSelectedApplications(AppsListView.SelectedItems.OfType<ApplicationItemViewModel>());
            }
        }

        private void OnAppsSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (DataContext is ApplicationsViewModel vm && vm.IsMultiSelectMode)
            {
                vm.SetMultiSelectedApplications(AppsListView.SelectedItems.OfType<ApplicationItemViewModel>());
            }
        }

        private void OnSelectAllVisibleClick(object sender, RoutedEventArgs e)
        {
            if (AppsListView.SelectionMode == ListViewSelectionMode.Multiple)
            {
                AppsListView.SelectAll();
            }
        }

        private void OnClearMultiSelectionClick(object sender, RoutedEventArgs e)
        {
            AppsListView.SelectedItems.Clear();
            if (DataContext is ApplicationsViewModel vm)
            {
                vm.SetMultiSelectedApplications(Array.Empty<ApplicationItemViewModel>());
            }
        }

        private void OnDragOver(object sender, DragEventArgs e)
        {
            if (DataContext is ApplicationsViewModel vm && vm.IsDeviceOnline &&
                e.DataView.Contains(StandardDataFormats.StorageItems))
            {
                e.AcceptedOperation = DataPackageOperation.Copy;
                e.DragUIOverride.Caption = "Install APK on " + (vm.ActiveDevice?.DisplayName ?? "device");
                e.DragUIOverride.IsGlyphVisible = true;
                DropOverlay.Visibility = Visibility.Visible;
                e.Handled = true;
            }
        }

        private void OnDragLeave(object sender, DragEventArgs e)
        {
            DropOverlay.Visibility = Visibility.Collapsed;
        }

        private async void OnDrop(object sender, DragEventArgs e)
        {
            DropOverlay.Visibility = Visibility.Collapsed;
            if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;

            e.Handled = true;
            var deferral = e.GetDeferral();
            try
            {
                var items = await e.DataView.GetStorageItemsAsync();
                var paths = items.Select(i => i.Path).Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
                if (DataContext is ApplicationsViewModel vm && paths.Count > 0)
                {
                    await vm.HandleDroppedFilesAsync(paths);
                }
            }
            finally
            {
                deferral.Complete();
            }
        }
    }
}
