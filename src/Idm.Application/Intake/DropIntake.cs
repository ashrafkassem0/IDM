using Idm.Domain.Intake;

namespace Idm.Application.Intake;

/// <summary>
/// One drop of text, split into addresses.
/// A blank line is skipped. Each remaining line is checked on its own.
/// A rejected line stays in <see cref="Lines"/> and does not remove the others.
/// </summary>
public sealed class DropIntakeResult
{
    /// <summary>No lines.</summary>
    public static DropIntakeResult Empty { get; } = new([]);

    /// <summary>
    /// Stores <paramref name="lines"/> in order.
    /// </summary>
    public DropIntakeResult(IReadOnlyList<AddDownloadDecision> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var copy = new AddDownloadDecision[lines.Count];
        for (var index = 0; index < lines.Count; index++)
        {
            ArgumentNullException.ThrowIfNull(lines[index]);
            copy[index] = lines[index];
        }

        Lines = copy;
    }

    /// <summary>One decision per non-blank line, in drop order.</summary>
    public IReadOnlyList<AddDownloadDecision> Lines { get; }

    /// <summary>Intents that passed <see cref="AddDownloadHandler.Evaluate"/>.</summary>
    public IReadOnlyList<DownloadIntent> Accepted
    {
        get
        {
            var accepted = new List<DownloadIntent>();
            foreach (var line in Lines)
            {
                if (line.Succeeded && line.Intent is not null)
                {
                    accepted.Add(line.Intent);
                }
            }

            return accepted;
        }
    }
}

/// <summary>
/// Reads dropped text as download intents.
/// Each non-blank line is one address with <see cref="IntentSource.DragDrop"/>.
/// Checking a line uses <see cref="AddDownloadHandler"/> and does not create a job.
/// This type does not open a window, a socket, or a file.
/// </summary>
public static class DropIntake
{
    /// <summary>
    /// Splits <paramref name="text"/> into lines and checks each one.
    /// Blank lines are ignored. A rejected line does not stop the next line.
    /// </summary>
    public static DropIntakeResult Read(string? text, bool silentMode, AddDownloadHandler handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        if (string.IsNullOrEmpty(text))
        {
            return DropIntakeResult.Empty;
        }

        var lines = new List<AddDownloadDecision>();
        foreach (var line in text.Split(["\r\n", "\n", "\r"], StringSplitOptions.None))
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            lines.Add(handler.Evaluate(new DownloadIntent(line, IntentSource.DragDrop), silentMode));
        }

        return lines.Count == 0 ? DropIntakeResult.Empty : new DropIntakeResult(lines);
    }
}
