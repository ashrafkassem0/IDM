using System.Windows;
using Idm.App.ViewModels;

namespace Idm.App.Views;

/// <summary>
/// Add URL dialog. The add button checks the address, then the owner opens the file-info dialog or saves silently.
/// This window does not write SQLite and does not open a connection.
/// </summary>
public partial class AddUrlWindow : Window
{
    /// <summary>Creates the dialog bound to <paramref name="viewModel"/>.</summary>
    public AddUrlWindow(AddUrlViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        InitializeComponent();
        DataContext = viewModel;
        viewModel.CloseRequested += OnCloseRequested;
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
