using System.Windows;
using Idm.App.ViewModels;

namespace Idm.App.Views;

/// <summary>
/// Details of one download: header, three tabs, measure cards, progress, segments, and commands.
/// Hide keeps the transfer running. Close and Cancel leave the row and the file in place.
/// This window does not open a connection.
/// </summary>
public partial class DownloadDetailsWindow : Window
{
    /// <summary>Creates the window bound to <paramref name="viewModel"/>.</summary>
    public DownloadDetailsWindow(DownloadDetailsViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        InitializeComponent();
        DataContext = viewModel;
        Closed += (_, _) => viewModel.Release();
    }

    /// <summary>Identity of the download this window was opened for.</summary>
    public Guid JobId => ((DownloadDetailsViewModel)DataContext).JobId;

    private void OnMinimize(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }

    private void OnClose(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void OnHide(object sender, RoutedEventArgs e)
    {
        Hide();
    }

    private void OnCancel(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
