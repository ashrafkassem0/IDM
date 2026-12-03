using System.ComponentModel;
using System.Windows;
using Idm.App.ViewModels;

namespace Idm.App.Views;

/// <summary>
/// Download file info dialog. The fields and actions bind to <see cref="DownloadInfoViewModel"/>.
/// Closing the dialog cancels it. This window does not open a connection.
/// </summary>
public partial class DownloadInfoWindow : Window
{
    /// <summary>Creates the dialog bound to <paramref name="viewModel"/>.</summary>
    public DownloadInfoWindow(DownloadInfoViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        InitializeComponent();
        DataContext = viewModel;
        viewModel.CloseRequested += OnCloseRequested;
        Loaded += OnLoaded;
        Closing += OnClosing;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is DownloadInfoViewModel viewModel)
        {
            viewModel.Open();
        }
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (DataContext is DownloadInfoViewModel viewModel)
        {
            viewModel.Cancel();
        }
    }

    private void OnCloseRequested()
    {
        if (!Dispatcher.CheckAccess())
        {
            _ = Dispatcher.InvokeAsync(Close);
            return;
        }

        Close();
    }
}
