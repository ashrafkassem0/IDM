using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Idm.App.Controls;
using Xunit;

namespace Idm.App.Tests;

public class ProgressSurfaceTests
{
    [Fact]
    public void HidingTheProgressSurfaceDoesNotStopTheWorker()
    {
        var worker = new RecordingTransfer();
        var coordinator = new RecordingTransfer();
        var surface = new ProgressSurface();

        surface.SetProgress(2048, TimeSpan.FromMinutes(2));
        Assert.Equal("2.0 KB/s", surface.SpeedText);
        Assert.Equal("02:00", surface.RemainingText);

        var placements = new[]
        {
            ProgressSurfacePlacement.Front,
            ProgressSurfacePlacement.Minimized,
            ProgressSurfacePlacement.Hidden,
        };

        foreach (var placement in placements)
        {
            surface.Apply(new ProgressSurfaceSetting(placement), worker, coordinator);
            Assert.Equal(placement, surface.Placement);
            Assert.Equal(0, worker.StopCalls);
            Assert.Equal(0, worker.CancelCalls);
            Assert.Equal(0, coordinator.StopCalls);
            Assert.Equal(0, coordinator.CancelCalls);
        }

        Assert.True(surface.IsHidden);
        surface.SetProgress(4096, TimeSpan.FromSeconds(30));
        Assert.Equal("4.0 KB/s", surface.SpeedText);
        Assert.Equal("00:30", surface.RemainingText);
        Assert.Equal(0, worker.StopCalls);
        Assert.Equal(0, worker.CancelCalls);
        Assert.Equal(0, coordinator.StopCalls);
        Assert.Equal(0, coordinator.CancelCalls);
    }

    [Fact]
    public void HidingTheProgressWindowDoesNotStopTheWorker()
    {
        RunOnSta(HideWindow);
    }

    private static void HideWindow()
    {
        var worker = new RecordingTransfer();
        var coordinator = new RecordingTransfer();
        var window = new ProgressSurfaceWindow(new ProgressSurface());
        try
        {
            Assert.Equal(FlowDirection.RightToLeft, window.FlowDirection);
            Assert.Equal("تقدم التحميل", window.Title);
            window.Left = -32000;
            window.Top = -32000;
            window.SetProgress(2048, TimeSpan.FromMinutes(2));
            var texts = Texts(window);
            Assert.Contains(texts, text => text == "2.0 KB/s");
            Assert.Contains(texts, text => text == "02:00");

            window.ApplySetting(new ProgressSurfaceSetting(ProgressSurfacePlacement.Front), worker, coordinator);
            Assert.True(window.IsVisible);
            Assert.True(window.Topmost);
            Assert.Equal(WindowState.Normal, window.WindowState);

            window.ApplySetting(new ProgressSurfaceSetting(ProgressSurfacePlacement.Minimized), worker, coordinator);
            Assert.Equal(WindowState.Minimized, window.WindowState);

            window.ApplySetting(new ProgressSurfaceSetting(ProgressSurfacePlacement.Hidden), worker, coordinator);
            Assert.False(window.IsVisible);
            Assert.Equal(ProgressSurfacePlacement.Hidden, window.Surface.Placement);
            Assert.True(window.Surface.IsHidden);

            window.SetProgress(4096, TimeSpan.FromSeconds(30));
            Assert.Equal("4.0 KB/s", window.Surface.SpeedText);
            Assert.Equal("00:30", window.Surface.RemainingText);
            Assert.Equal(0, worker.StopCalls);
            Assert.Equal(0, worker.CancelCalls);
            Assert.Equal(0, coordinator.StopCalls);
            Assert.Equal(0, coordinator.CancelCalls);
        }
        finally
        {
            window.Close();
        }
    }

    private static List<string> Texts(DependencyObject root)
    {
        var texts = new List<string>();
        Collect(root, texts);
        return texts;
    }

    private static void Collect(DependencyObject root, List<string> texts)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is TextBlock block)
            {
                texts.Add(block.Text);
            }

            if (child is DependencyObject node)
            {
                Collect(node, texts);
            }
        }
    }

    private static void RunOnSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception exception)
            {
                failure = exception;
            }
            finally
            {
                Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        if (!thread.Join(TimeSpan.FromSeconds(30)))
        {
            throw new TimeoutException("The STA thread did not finish.");
        }

        if (failure is not null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }

    private sealed class RecordingTransfer : IProgressSurfaceTransfer
    {
        public int StopCalls { get; private set; }

        public int CancelCalls { get; private set; }

        public void Stop() => StopCalls++;

        public void Cancel() => CancelCalls++;
    }
}
