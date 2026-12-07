using System.Windows;
using Idm.App.Resources;
using Idm.App.ViewModels;
using Idm.Domain.Queues;

namespace Idm.App.Views;

/// <summary>
/// Lists the saved queues and starts the selected one.
/// With no selection, every waiting download is started.
/// </summary>
public partial class SchedulerWindow : Window
{
    private readonly MainViewModel _viewModel;

    /// <summary>Creates the scheduler for <paramref name="viewModel"/>.</summary>
    public SchedulerWindow(MainViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        InitializeComponent();
        _viewModel = viewModel;
        foreach (var queue in viewModel.Queues)
        {
            Queues.Items.Add(queue);
        }

        Queues.DisplayMemberPath = nameof(DownloadQueue.Name);
    }

    private void OnStart(object sender, RoutedEventArgs e)
    {
        Guid? queueId = Queues.SelectedItem is DownloadQueue queue ? queue.Id : null;
        var started = _viewModel.StartWaiting(queueId);
        if (started == 0)
        {
            MessageBox.Show(
                UiText.Get("Scheduler.NoneWaiting"),
                UiText.Get("Scheduler.Title"),
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
    }
}
