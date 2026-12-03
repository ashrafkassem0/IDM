using System.Windows;
using System.Windows.Controls;
using Idm.App.ViewModels;

namespace Idm.App.Views;

/// <summary>
/// Category, queue, and grabber tree.
/// Grabber projects stay an empty node; this view does not load them and does not start a download.
/// </summary>
public partial class CategoryTreeView : UserControl
{
    /// <summary>Creates the tree bound to the window's view model.</summary>
    public CategoryTreeView()
    {
        InitializeComponent();
    }

    private void OnSelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (DataContext is MainViewModel viewModel)
        {
            viewModel.SelectedNode = e.NewValue as TreeNodeViewModel;
        }
    }
}
