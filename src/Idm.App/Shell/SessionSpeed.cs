using System.Globalization;

namespace Idm.App.Shell;

/// <summary>
/// One job's received-byte count already shown in the window.
/// Observing it does not open a connection.
/// </summary>
public readonly record struct SpeedObservation(Guid Id, long ReceivedBytes);

/// <summary>
/// Sum of speeds for the jobs currently on screen, plus the samples taken in this window session.
/// The first observation is a baseline. Speed stays unavailable until a later observation can measure a delta.
/// Samples are not loaded from a design mock.
/// </summary>
public sealed class SessionSpeed
{
    /// <summary>How many session samples the sparkline keeps.</summary>
    public const int SampleLimit = 24;

    private readonly Dictionary<Guid, long> _received = [];
    private readonly List<double> _samples = [];
    private Dictionary<Guid, double> _jobSpeeds = [];
    private bool _hasBaseline;

    /// <summary>True after a measured interval with at least one current job.</summary>
    public bool HasSpeed { get; private set; }

    /// <summary>Sum of bytes per second across current jobs. Zero when <see cref="HasSpeed"/> is false.</summary>
    public double BytesPerSecond { get; private set; }

    /// <summary>Speeds measured in this session, oldest first. Empty until a speed exists.</summary>
    public IReadOnlyList<double> Samples => _samples;

    /// <summary>
    /// Bytes per second for each job in the latest measured observation.
    /// Empty until a later observation can measure a delta. A job that was not in the previous observation is omitted.
    /// </summary>
    public IReadOnlyDictionary<Guid, double> JobBytesPerSecond => _jobSpeeds;

    /// <summary>
    /// Records <paramref name="jobs"/> after <paramref name="elapsedSeconds"/>.
    /// Jobs that were not in the previous observation do not contribute their existing bytes.
    /// An empty job list, a first observation, or a non-positive elapsed time leaves speed unavailable.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="jobs"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A received count is negative.</exception>
    public void Observe(IReadOnlyList<SpeedObservation> jobs, double elapsedSeconds)
    {
        ArgumentNullException.ThrowIfNull(jobs);
        var canMeasure = _hasBaseline
            && double.IsFinite(elapsedSeconds)
            && elapsedSeconds > 0
            && jobs.Count > 0;
        double sum = 0;
        var jobSpeeds = new Dictionary<Guid, double>();
        var seen = new HashSet<Guid>(jobs.Count);
        foreach (var job in jobs)
        {
            if (job.ReceivedBytes < 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(jobs),
                    job.ReceivedBytes,
                    "Received bytes cannot be negative.");
            }

            if (!seen.Add(job.Id))
            {
                continue;
            }

            if (canMeasure && _received.TryGetValue(job.Id, out var previous))
            {
                var delta = job.ReceivedBytes - previous;
                if (delta < 0)
                {
                    delta = 0;
                }

                var rate = delta / elapsedSeconds;
                sum += rate;
                jobSpeeds[job.Id] = rate;
            }

            _received[job.Id] = job.ReceivedBytes;
        }

        if (_received.Count != seen.Count)
        {
            List<Guid>? stale = null;
            foreach (var id in _received.Keys)
            {
                if (!seen.Contains(id))
                {
                    stale ??= [];
                    stale.Add(id);
                }
            }

            if (stale is not null)
            {
                foreach (var id in stale)
                {
                    _received.Remove(id);
                }
            }
        }

        _jobSpeeds = jobSpeeds;
        _hasBaseline = true;
        if (!canMeasure)
        {
            HasSpeed = false;
            BytesPerSecond = 0;
            return;
        }

        HasSpeed = true;
        BytesPerSecond = sum;
        _samples.Add(sum);
        if (_samples.Count > SampleLimit)
        {
            _samples.RemoveAt(0);
        }
    }

    /// <summary>Drops the baseline and the session samples. The next observation does not report a speed.</summary>
    public void Reset()
    {
        _received.Clear();
        _samples.Clear();
        _jobSpeeds = [];
        _hasBaseline = false;
        HasSpeed = false;
        BytesPerSecond = 0;
    }

    /// <summary>
    /// Formats <paramref name="bytesPerSecond"/> as <c>B/s</c>, <c>KB/s</c>, or <c>MB/s</c>.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="bytesPerSecond"/> is negative or not finite.
    /// </exception>
    public static string Format(double bytesPerSecond)
    {
        if (!double.IsFinite(bytesPerSecond) || bytesPerSecond < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(bytesPerSecond),
                bytesPerSecond,
                "Speed must be a finite value that is zero or greater.");
        }

        const double kilobyte = 1024d;
        const double megabyte = kilobyte * kilobyte;
        if (bytesPerSecond < kilobyte)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{bytesPerSecond:0} B/s");
        }

        if (bytesPerSecond < megabyte)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{bytesPerSecond / kilobyte:0.0} KB/s");
        }

        return string.Create(CultureInfo.InvariantCulture, $"{bytesPerSecond / megabyte:0.00} MB/s");
    }
}
