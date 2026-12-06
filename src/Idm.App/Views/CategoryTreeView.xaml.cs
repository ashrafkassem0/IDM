using System.Windows;
using System.Windows.Controls;
using Idm.App.ViewModels;

namespace Idm.App.Views;

/// <summary>
/// Category, status, and queue sidebar.
/// Grabber projects stay under their folder. This view does not load them and does not start a download.
/// </summary>
public partial class CategoryTreeView : UserControl
{
    /// <summary>Creates the sidebar bound to the window's view model.</summary>
    public CategoryTreeView()
    {
        InitializeComponent();
    }

    private void OnRowClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel viewModel && sender is FrameworkElement { DataContext: TreeNodeViewModel node })
        {
            viewModel.SelectedNode = node;
        }
    }
}
