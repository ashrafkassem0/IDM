using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Idm.App.Themes;
using Idm.Domain.Downloads;

namespace Idm.App.Controls;

/// <summary>
/// Widths for a segment map. Inclusive length is <c>End - Start + 1</c>.
/// This type does not open a file and does not call a worker.
/// </summary>
public static class SegmentBarLayout
{
    /// <summary>Pink start drawn at the left edge of a segment, in device-independent pixels.</summary>
    public const double StartMarkDips = 2;

    /// <summary>
    /// Width of each segment in <paramref name="segments"/> order.
    /// A segment's width is <paramref name="totalWidth"/> times its inclusive length
    /// divided by the sum of those lengths. The slices fill <paramref name="totalWidth"/>.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="segments"/> is null.</exception>
    /// <exception cref="ArgumentException">An entry in <paramref name="segments"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="totalWidth"/> is negative or not finite.
    /// </exception>
    public static IReadOnlyList<double> Widths(IReadOnlyList<Segment> segments, double totalWidth)
    {
        ArgumentNullException.ThrowIfNull(segments);
        if (!double.IsFinite(totalWidth) || totalWidth < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(totalWidth), totalWidth, "Width must be zero or greater.");
        }

        if (segments.Count == 0)
        {
            return [];
        }

        if (totalWidth == 0)
        {
            return new double[segments.Count];
        }

        var lengths = new long[segments.Count];
        long total = 0;
        for (var index = 0; index < segments.Count; index++)
        {
            lengths[index] = InclusiveLength(segments[index]);
            total = checked(total + lengths[index]);
        }

        var widths = new double[segments.Count];
        if (total == 0)
        {
            return widths;
        }

        double assigned = 0;
        for (var index = 0; index < segments.Count - 1; index++)
        {
            var width = totalWidth * lengths[index] / total;
            widths[index] = width;
            assigned += width;
        }

        var remainder = totalWidth - assigned;
        widths[^1] = remainder > 0 ? remainder : 0;
        return widths;
    }

    /// <summary>
    /// Copies each segment's values. Later edits to <paramref name="segments"/> or its entries
    /// do not change the returned list. Call this before posting work to the dispatcher.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="segments"/> is null.</exception>
    /// <exception cref="ArgumentException">An entry in <paramref name="segments"/> is null.</exception>
    public static IReadOnlyList<Segment> Snapshot(IReadOnlyList<Segment> segments)
    {
        ArgumentNullException.ThrowIfNull(segments);
        var copy = new Segment[segments.Count];
        for (var index = 0; index < segments.Count; index++)
        {
            copy[index] = Copy(segments[index]);
        }

        return Array.AsReadOnly(copy);
    }

    /// <summary>
    /// Inclusive byte count of <paramref name="segment"/>. The end byte is included.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="segment"/> is null.</exception>
    public static long InclusiveLength(Segment segment)
    {
        if (segment is null)
        {
            throw new ArgumentException("An entry is null.", nameof(segment));
        }

        return checked(segment.End - segment.Start + 1);
    }

    /// <summary>
    /// Pixel width of the received prefix inside a segment of <paramref name="segmentWidth"/>.
    /// Received bytes grow from the segment start, so the gap before them is empty.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="segment"/> is null.</exception>
    public static double ReceivedWidth(Segment segment, double segmentWidth)
    {
        if (segmentWidth <= 0 || !double.IsFinite(segmentWidth))
        {
            return 0;
        }

        var length = InclusiveLength(segment);
        var received = segment.Received;
        if (received <= 0 || length <= 0)
        {
            return 0;
        }

        if (received >= length)
        {
            return segmentWidth;
        }

        return segmentWidth * received / length;
    }

    /// <summary>
    /// Pink width at the start of a segment. This is the not-yet-written beginning when
    /// nothing has been received, and the start line once the prefix has bytes.
    /// </summary>
    public static double StartMarkWidth(double segmentWidth)
    {
        if (segmentWidth <= 0 || !double.IsFinite(segmentWidth))
        {
            return 0;
        }

        return segmentWidth < StartMarkDips ? segmentWidth : StartMarkDips;
    }

    private static Segment Copy(Segment? segment)
    {
        if (segment is null)
        {
            throw new ArgumentException("An entry is null.", nameof(segment));
        }

        return new Segment(
            segment.DownloadId,
            segment.Start,
            segment.End,
            segment.Received,
            segment.State,
            segment.Owner);
    }
}

/// <summary>
/// Paints a snapshot of download segments.
/// The start is pink, received bytes are blue, and the tail uses the remaining color.
/// Those brushes are dynamic resources, so they follow the light or dark theme.
/// The control reads the copied list only. It does not open the file and does not call a worker.
/// </summary>
public sealed class SegmentBar : FrameworkElement
{
    /// <summary>Pink start. The value is <see cref="ThemeKeys.SegmentStart"/>.</summary>
    public static readonly DependencyProperty StartBrushProperty = DependencyProperty.Register(
        nameof(StartBrush),
        typeof(Brush),
        typeof(SegmentBar),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Blue received bytes. The value is <see cref="ThemeKeys.SegmentReceived"/>.</summary>
    public static readonly DependencyProperty ReceivedBrushProperty = DependencyProperty.Register(
        nameof(ReceivedBrush),
        typeof(Brush),
        typeof(SegmentBar),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Bytes not yet received. The value is <see cref="ThemeKeys.SegmentRemaining"/>.</summary>
    public static readonly DependencyProperty RemainingBrushProperty = DependencyProperty.Register(
        nameof(RemainingBrush),
        typeof(Brush),
        typeof(SegmentBar),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Outline. The value is <see cref="ThemeKeys.SegmentBorder"/>.</summary>
    public static readonly DependencyProperty SegmentBorderBrushProperty = DependencyProperty.Register(
        nameof(SegmentBorderBrush),
        typeof(Brush),
        typeof(SegmentBar),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    private IReadOnlyList<Segment> _segments = [];

    /// <summary>Creates an empty bar. Call <see cref="Update"/> with a segment list to draw.</summary>
    public SegmentBar()
    {
        MinHeight = 14;
        SnapsToDevicePixels = true;
        SetResourceReference(StartBrushProperty, ThemeKeys.SegmentStart);
        SetResourceReference(ReceivedBrushProperty, ThemeKeys.SegmentReceived);
        SetResourceReference(RemainingBrushProperty, ThemeKeys.SegmentRemaining);
        SetResourceReference(SegmentBorderBrushProperty, ThemeKeys.SegmentBorder);
    }

    /// <summary>Pink start from <see cref="ThemeKeys.SegmentStart"/>.</summary>
    public Brush? StartBrush
    {
        get => (Brush?)GetValue(StartBrushProperty);
        set => SetValue(StartBrushProperty, value);
    }

    /// <summary>Blue received bytes from <see cref="ThemeKeys.SegmentReceived"/>.</summary>
    public Brush? ReceivedBrush
    {
        get => (Brush?)GetValue(ReceivedBrushProperty);
        set => SetValue(ReceivedBrushProperty, value);
    }

    /// <summary>Unreceived tail from <see cref="ThemeKeys.SegmentRemaining"/>.</summary>
    public Brush? RemainingBrush
    {
        get => (Brush?)GetValue(RemainingBrushProperty);
        set => SetValue(RemainingBrushProperty, value);
    }

    /// <summary>Outline from <see cref="ThemeKeys.SegmentBorder"/>.</summary>
    public Brush? SegmentBorderBrush
    {
        get => (Brush?)GetValue(SegmentBorderBrushProperty);
        set => SetValue(SegmentBorderBrushProperty, value);
    }

    /// <summary>Segment values last applied on the UI thread. Empty until <see cref="Update"/>.</summary>
    public IReadOnlyList<Segment> Segments => _segments;

    /// <summary>
    /// Copies <paramref name="segments"/> on the calling thread, then applies that copy on the UI thread.
    /// The stored list does not follow later edits to the caller's list or segment objects.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="segments"/> is null.</exception>
    /// <exception cref="ArgumentException">An entry in <paramref name="segments"/> is null.</exception>
    public void Update(IReadOnlyList<Segment> segments)
    {
        var snapshot = SegmentBarLayout.Snapshot(segments);
        if (Dispatcher.CheckAccess())
        {
            ApplySnapshot(snapshot);
            return;
        }

        _ = Dispatcher.InvokeAsync(() => ApplySnapshot(snapshot), DispatcherPriority.Normal);
    }

    /// <inheritdoc />
    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);
        var width = ActualWidth;
        var height = ActualHeight;
        if (width <= 0 || height <= 0 || _segments.Count == 0)
        {
            return;
        }

        if (RemainingBrush is not Brush remaining
            || ReceivedBrush is not Brush received
            || StartBrush is not Brush start)
        {
            return;
        }

        var widths = SegmentBarLayout.Widths(_segments, width);
        double x = 0;
        for (var index = 0; index < _segments.Count; index++)
        {
            var segmentWidth = widths[index];
            PaintSegment(
                drawingContext,
                _segments[index],
                x,
                segmentWidth,
                height,
                remaining,
                received,
                start);
            x += segmentWidth;
        }

        if (SegmentBorderBrush is Brush border)
        {
            drawingContext.DrawRectangle(null, new Pen(border, 1), new Rect(0, 0, width, height));
        }
    }

    private void ApplySnapshot(IReadOnlyList<Segment> snapshot)
    {
        _segments = snapshot;
        InvalidateVisual();
    }

    private static void PaintSegment(
        DrawingContext drawingContext,
        Segment segment,
        double x,
        double segmentWidth,
        double height,
        Brush remaining,
        Brush received,
        Brush start)
    {
        if (segmentWidth <= 0)
        {
            return;
        }

        var bounds = new Rect(x, 0, segmentWidth, height);
        drawingContext.DrawRectangle(remaining, null, bounds);

        var receivedWidth = SegmentBarLayout.ReceivedWidth(segment, segmentWidth);
        if (receivedWidth > 0)
        {
            drawingContext.DrawRectangle(received, null, new Rect(x, 0, receivedWidth, height));
        }

        var startWidth = SegmentBarLayout.StartMarkWidth(segmentWidth);
        if (startWidth > 0)
        {
            drawingContext.DrawRectangle(start, null, new Rect(x, 0, startWidth, height));
        }
    }
}
