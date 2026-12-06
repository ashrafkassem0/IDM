using System.Windows;
using System.Windows.Input;
using Idm.App.ViewModels;

namespace Idm.App.Views;

/// <summary>
/// Review of addresses imported from a text file.
/// The user can edit or delete a line, choose a queue, then confirm. Cancel writes nothing.
/// This window does not write SQLite and does not open a connection.
/// </summary>
public partial class ImportUrlsWindow : Window
{
    private readonly ImportUrlsViewModel _viewModel;

    /// <summary>Creates the dialog bound to <paramref name="viewModel"/>.</summary>
    public ImportUrlsWindow(ImportUrlsViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        viewModel.CloseRequested += OnCloseRequested;
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape)
        {
            return;
        }

        _viewModel.CancelCommand.Execute(null);
        e.Handled = true;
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
