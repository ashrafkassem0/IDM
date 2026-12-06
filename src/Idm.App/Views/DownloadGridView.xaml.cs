using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using Idm.App.ViewModels;

namespace Idm.App.Views;

/// <summary>The row a double-click resolved. The selected row is not used.</summary>
public sealed class JobOpenedEventArgs : EventArgs
{
    /// <summary>Creates args for <paramref name="item"/>.</summary>
    public JobOpenedEventArgs(DownloadItemViewModel item)
    {
        ArgumentNullException.ThrowIfNull(item);
        Item = item;
    }

    /// <summary>The row under the pointer.</summary>
    public DownloadItemViewModel Item { get; }
}

/// <summary>
/// Jobs for the selected category or queue, filtered by file name.
/// Checked rows are the jobs start, stop, and delete run.
/// A double-click opens the row under the pointer.
/// This view does not download.
/// </summary>
public partial class DownloadGridView : UserControl
{
    /// <summary>Raised with the row under the pointer. A click that misses a row does not raise it.</summary>
    public event EventHandler<JobOpenedEventArgs>? JobOpened;

    /// <summary>Creates the list bound to the window's view model.</summary>
    public DownloadGridView()
    {
        InitializeComponent();
        JobsList.AddHandler(
            MouseLeftButtonDownEvent,
            new MouseButtonEventHandler(OnJobsMouseDown),
            handledEventsToo: true);
        DataContextChanged += (_, args) => BindSelectAll(args.NewValue);
    }

    private void BindSelectAll(object? source)
    {
        if (source is null)
        {
            BindingOperations.ClearBinding(SelectAllBox, CheckBox.IsCheckedProperty);
            return;
        }

        SelectAllBox.SetBinding(
            CheckBox.IsCheckedProperty,
            new Binding(nameof(MainViewModel.AllVisibleChecked))
            {
                Source = source,
                Mode = BindingMode.OneWay,
            });
    }

    private void OnSelectAllPreview(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is MainViewModel model)
        {
            model.AllVisibleChecked = model.AllVisibleChecked != true;
        }

        e.Handled = true;
    }

    private void OnRowCheckPreview(object sender, MouseButtonEventArgs e)
    {
        if (sender is not CheckBox box)
        {
            return;
        }

        box.IsChecked = box.IsChecked != true;
        e.Handled = true;
    }

    private void OnJobsMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || e.ClickCount < 2)
        {
            return;
        }

        if (RowFromSource(e.OriginalSource) is null)
        {
            return;
        }

        OpenFromClickSource(e.OriginalSource);
        e.Handled = true;
    }

    /// <summary>
    /// Opens the row that contains <paramref name="source"/>.
    /// The list selection is ignored, so a click cannot open a different job.
    /// </summary>
    public void OpenFromClickSource(object? source)
    {
        if (RowFromSource(source) is not DownloadItemViewModel item)
        {
            return;
        }

        JobOpened?.Invoke(this, new JobOpenedEventArgs(item));
    }

    private static DownloadItemViewModel? RowFromSource(object? source)
    {
        var current = source as DependencyObject;
        while (current is not null)
        {
            if (current is ListViewItem row && row.DataContext is DownloadItemViewModel item)
            {
                return item;
            }

            current = current is Visual ? VisualTreeHelper.GetParent(current) : LogicalTreeHelper.GetParent(current);
        }

        return null;
    }
}
