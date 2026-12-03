using System.Windows.Controls;

namespace Idm.App.Views;

/// <summary>
/// Jobs for the selected category or queue.
/// The queue column is a derived icon description. This view does not download.
/// </summary>
public partial class DownloadGridView : UserControl
{
    /// <summary>Creates the list bound to the window's view model.</summary>
    public DownloadGridView()
    {
        InitializeComponent();
    }
}
