using System.ComponentModel;
using System.Windows;
using Idm.App.Themes;
using Idm.App.ViewModels;
using Idm.Application.Intake;
using Idm.Infrastructure.Ipc;

namespace Idm.App.Views;

/// <summary>
/// Small drop target. Closing it hides the window so it can be shown again.
/// Hiding does not stop a running transfer and does not dispose the named pipe.
/// Dropped text is the same intake as Add URL, with <see cref="Idm.Domain.Intake.IntentSource.DragDrop"/>.
/// </summary>
public partial class DropTargetWindow : Window
{
    private readonly MainViewModel _viewModel;
    private IRunningTransfer? _engine;
    private PipeServer? _pipe;
    private bool _forceClose;
    private bool _hiding;

    /// <summary>
    /// Creates the target bound to <paramref name="viewModel"/>.
    /// <paramref name="engine"/> and <paramref name="pipe"/> keep running when this window hides.
    /// </summary>
    public DropTargetWindow(MainViewModel viewModel, IRunningTransfer? engine = null, PipeServer? pipe = null)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        InitializeComponent();
        _viewModel = viewModel;
        _engine = engine;
        _pipe = pipe;
        DataContext = viewModel;
        Closing += OnClosing;
    }

    /// <summary>
    /// Remembers the running transfer and the named pipe.
    /// Hiding this window does not stop or dispose either one.
    /// </summary>
    public void AttachHost(IRunningTransfer engine, PipeServer pipe)
    {
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(pipe);
        _engine = engine;
        _pipe = pipe;
    }

    /// <summary>
    /// Shows the target after it was hidden.
    /// </summary>
    public void ShowTarget()
    {
        if (!IsVisible)
        {
            Show();
        }

        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
    }

    /// <summary>
    /// Closes the window for real. Used when the main window is closing.
    /// This does not stop the engine and does not dispose the pipe.
    /// </summary>
    public void ForceClose()
    {
        _forceClose = true;
        Close();
    }

    /// <summary>
    /// Reads dropped text and passes each line through the Add URL intake.
    /// </summary>
    public DropIntakeResult AcceptTextDrop(IDataObject data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var text = TextDrop.Read(data);
        if (text is null)
        {
            return DropIntakeResult.Empty;
        }

        return _viewModel.AcceptDroppedText(text);
    }

    /// <summary>
    /// Hides the target. <paramref name="engine"/> and <paramref name="pipe"/> keep running.
    /// This method does not call <see cref="IRunningTransfer.Stop"/>, <see cref="IRunningTransfer.Cancel"/>,
    /// <see cref="IRunningTransfer.Dispose"/>, or <see cref="PipeServer.DisposeAsync"/>.
    /// </summary>
    public void HideTarget(IRunningTransfer engine, PipeServer pipe)
    {
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(pipe);
        _engine = engine;
        _pipe = pipe;
        Hide();
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        TextDrop.ApplyEffects(e);
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        AcceptTextDrop(e.Data);
        e.Handled = true;
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_forceClose)
        {
            return;
        }

        e.Cancel = true;
        if (_hiding)
        {
            return;
        }

        _hiding = true;
        try
        {
            var engine = _engine;
            var pipe = _pipe;
            if (engine is not null && pipe is not null)
            {
                HideTarget(engine, pipe);
                return;
            }

            Hide();
        }
        finally
        {
            _hiding = false;
        }
    }
}
