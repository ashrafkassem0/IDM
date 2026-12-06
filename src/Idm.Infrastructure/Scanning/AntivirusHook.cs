using System.Diagnostics;
using System.Globalization;
using System.Text;
using Idm.Application.Downloads;
using Idm.Application.Settings;
using Idm.Domain.Downloads;

namespace Idm.Infrastructure.Scanning;

/// <summary>
/// Starts the scanner from settings when <see cref="IDownloadEvents"/> publishes completion.
/// The finished path replaces <see cref="FileToken"/> as one process argument.
/// The path is not pasted into a shell command, and <see cref="ProcessStartInfo.UseShellExecute"/> stays false.
/// A scanner failure leaves the file in its folder, records <see cref="DownloadJob.ScanResult"/>,
/// and does not move the job back to <see cref="DownloadState.Downloading"/>.
/// </summary>
public sealed class AntivirusHook
{
    /// <summary>Placeholder in the argument template. It is replaced by the finished path as one argument.</summary>
    public const string FileToken = "[File]";

    private readonly ISettingsStore _settings;
    private readonly IDownloadRepository _repository;

    /// <summary>
    /// Subscribes to completion on <paramref name="events"/>.
    /// The executable path and the argument template are read from <paramref name="settings"/> when a download completes.
    /// The scan result is written on the job and stored through <paramref name="repository"/> when that job is already saved.
    /// </summary>
    public AntivirusHook(IDownloadEvents events, ISettingsStore settings, IDownloadRepository repository)
    {
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(repository);
        _settings = settings;
        _repository = repository;
        events.DownloadCompleted += OnCompleted;
    }

    /// <summary>Start info from the last scan attempt. Null until a scanner executable is configured.</summary>
    internal ProcessStartInfo? LastStartInfo { get; private set; }

    /// <summary>
    /// Runs the configured scanner for <paramref name="finalPath"/> and writes the result on <paramref name="job"/>.
    /// An empty executable path returns without starting a process and without changing the job.
    /// Exit code 0 and any other exit code both leave the file where it is.
    /// When the job is <see cref="DownloadState.Scanning"/>, the state moves to <see cref="DownloadState.Completed"/>.
    /// It is not moved to <see cref="DownloadState.Downloading"/>.
    /// </summary>
    public void Scan(DownloadJob job, string finalPath)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentException.ThrowIfNullOrWhiteSpace(finalPath);

        var settings = _settings.Load();
        if (string.IsNullOrWhiteSpace(settings.AntivirusExecutablePath))
        {
            return;
        }

        try
        {
            var start = CreateStartInfo(settings.AntivirusExecutablePath, settings.AntivirusArgumentTemplate, finalPath);
            LastStartInfo = start;
            var code = Run(start);
            job.ScanResult = "Exit code " + code.ToString(CultureInfo.InvariantCulture);
        }
        catch (Exception exception)
        {
            job.ScanResult = "Scanner did not start (" + exception.GetType().Name + ").";
        }

        FinishScanning(job);
        Persist(job);
    }

    /// <summary>
    /// Builds a process start that does not use the shell.
    /// Each template token is one argument. <see cref="FileToken"/> becomes <paramref name="finalPath"/> by itself.
    /// A missing template passes <paramref name="finalPath"/> as the only argument.
    /// </summary>
    internal static ProcessStartInfo CreateStartInfo(string executable, string? template, string finalPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executable);
        ArgumentException.ThrowIfNullOrWhiteSpace(finalPath);

        var start = new ProcessStartInfo
        {
            FileName = executable,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        foreach (var argument in BuildArguments(template, finalPath))
        {
            start.ArgumentList.Add(argument);
        }

        return start;
    }

    private void OnCompleted(object? sender, DownloadCompletedEventArgs args)
    {
        _ = sender;
        Scan(args.Job, args.FinalPath);
    }

    /// <summary>
    /// Scanning only finishes forward to Completed.
    /// There is no transition back to Downloading, and this method does not delete the file.
    /// </summary>
    private static void FinishScanning(DownloadJob job)
    {
        if (job.State != DownloadState.Scanning)
        {
            return;
        }

        job.State = DownloadStateMachine.Transition(job.State, DownloadTrigger.Finish);
    }

    private void Persist(DownloadJob job)
    {
        var stored = _repository.GetById(job.Id);
        if (stored is null)
        {
            return;
        }

        _repository.Update(job, stored.Value.Segments);
    }

    private static int Run(ProcessStartInfo start)
    {
        using var process = new Process { StartInfo = start };
        if (!process.Start())
        {
            throw new InvalidOperationException("The scanner process did not start.");
        }

        process.WaitForExit();
        return process.ExitCode;
    }

    private static List<string> BuildArguments(string? template, string finalPath)
    {
        if (string.IsNullOrWhiteSpace(template))
        {
            return [finalPath];
        }

        var arguments = new List<string>();
        foreach (var token in SplitArguments(template))
        {
            arguments.Add(string.Equals(token, FileToken, StringComparison.Ordinal) ? finalPath : token);
        }

        if (arguments.Count == 0)
        {
            arguments.Add(finalPath);
        }

        return arguments;
    }

    /// <summary>
    /// Splits on whitespace. Double quotes group one argument and are not passed through.
    /// This is not a shell parser: <c>&amp;</c>, <c>|</c>, and <c>&gt;</c> stay inside the argument that contains them.
    /// </summary>
    private static List<string> SplitArguments(string template)
    {
        var arguments = new List<string>();
        var current = new StringBuilder();
        var quoted = false;
        foreach (var character in template)
        {
            if (character == '"')
            {
                quoted = !quoted;
                continue;
            }

            if (!quoted && char.IsWhiteSpace(character))
            {
                if (current.Length > 0)
                {
                    arguments.Add(current.ToString());
                    current.Clear();
                }

                continue;
            }

            current.Append(character);
        }

        if (current.Length > 0)
        {
            arguments.Add(current.ToString());
        }

        return arguments;
    }
}
