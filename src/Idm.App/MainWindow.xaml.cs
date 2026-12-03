using System.Windows;
using Idm.App.ViewModels;
using Idm.App.Views;

namespace Idm.App;

/// <summary>
/// Main window. Its data context is a <see cref="MainViewModel"/>.
/// </summary>
public partial class MainWindow : Window
{
    private MainViewModel? _viewModel;

    /// <summary>Creates the window with an empty data context.</summary>
    public MainWindow()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    /// <summary>Creates the window and binds it to <paramref name="viewModel"/>.</summary>
    public MainWindow(MainViewModel viewModel)
        : this()
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        DataContext = viewModel;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.Commands.ShowFileInfo = null;
        }

        _viewModel = e.NewValue as MainViewModel;
        if (_viewModel is not null)
        {
            _viewModel.Commands.ShowFileInfo = ShowFileInfo;
        }
    }

    private void OnAddUrl(object sender, RoutedEventArgs e)
    {
        var viewModel = _viewModel;
        if (viewModel is null)
        {
            return;
        }

        var addUrl = viewModel.CreateAddUrl();
        var dialog = new AddUrlWindow(addUrl)
        {
            Owner = this,
        };
        dialog.ShowDialog();
        if (!addUrl.Accepted)
        {
            return;
        }

        if (!addUrl.ShowFileInfo)
        {
            viewModel.CompleteSilentAdd(addUrl.AcceptedAddress);
            return;
        }

        viewModel.AddAddress = addUrl.AcceptedAddress;
        ShowFileInfo();
    }

    private void ShowFileInfo()
    {
        var viewModel = _viewModel;
        if (viewModel is null || !viewModel.CanShowDownloadInfo)
        {
            return;
        }

        var info = viewModel.CreateDownloadInfo(
            viewModel.AddAddress,
            queuePickerEnabled: viewModel.HasQueues);
        var dialog = new DownloadInfoWindow(info)
        {
            Owner = this,
        };
        dialog.ShowDialog();
        if (info.JobKept && info.Job is not null)
        {
            viewModel.ShowSavedJob(info.Job);
        }
    }
}
