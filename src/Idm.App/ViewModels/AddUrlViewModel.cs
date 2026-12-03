using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Idm.App.Resources;
using Idm.Application.Intake;
using Idm.Domain.Intake;

namespace Idm.App.ViewModels;

/// <summary>
/// Address box for Add URL.
/// The add command checks the address, then asks the owner to open the file-info dialog or save silently.
/// A rejected address is shown from the error resource and does not insert a row.
/// This type does not open a window and does not write SQLite.
/// </summary>
public sealed class AddUrlViewModel : ObservableObject
{
    private readonly AddDownloadHandler _handler;
    private readonly bool _silentMode;
    private string _address = "";
    private string _errorText = "";

    /// <summary>
    /// Creates the dialog model.
    /// <paramref name="silentMode"/> is <see cref="Idm.Domain.Settings.AppSettings.SilentMode"/>.
    /// </summary>
    public AddUrlViewModel(AddDownloadHandler handler, bool silentMode)
    {
        ArgumentNullException.ThrowIfNull(handler);
        _handler = handler;
        _silentMode = silentMode;
        AddCommand = new RelayCommand(Add);
    }

    /// <summary>The address the user typed.</summary>
    public string Address
    {
        get => _address;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            SetProperty(ref _address, value);
        }
    }

    /// <summary>Resource text for a rejected address. Empty when the address is accepted or still empty.</summary>
    public string ErrorText
    {
        get => _errorText;
        private set => SetProperty(ref _errorText, value);
    }

    /// <summary>True after Add accepts the address.</summary>
    public bool Accepted { get; private set; }

    /// <summary>
    /// True when the file-info dialog should open.
    /// False when silent mode hides it, and false when the address was rejected.
    /// </summary>
    public bool ShowFileInfo { get; private set; }

    /// <summary>The trimmed address, after Add accepts it.</summary>
    public string AcceptedAddress { get; private set; } = "";

    /// <summary>Validates the address. The owner then opens the file-info dialog or saves silently.</summary>
    public IRelayCommand AddCommand { get; }

    /// <summary>Raised after the address is accepted so the window can close.</summary>
    public event Action? CloseRequested;

    private void Add()
    {
        var decision = _handler.Evaluate(new DownloadIntent(_address, IntentSource.Manual), _silentMode);
        if (!decision.Succeeded || decision.Intent is null || decision.Dialogs is null)
        {
            Accepted = false;
            ShowFileInfo = false;
            AcceptedAddress = "";
            ErrorText = Format(decision.ErrorKeys);
            return;
        }

        Accepted = true;
        ShowFileInfo = decision.Dialogs.ShowFileInfo;
        AcceptedAddress = decision.Intent.Url;
        ErrorText = "";
        CloseRequested?.Invoke();
    }

    private static string Format(IReadOnlyList<string> keys)
    {
        if (keys.Count == 0)
        {
            return UiText.Get(AddDownloadErrors.Rejected);
        }

        var lines = new string[keys.Count];
        for (var index = 0; index < keys.Count; index++)
        {
            lines[index] = UiText.Get(keys[index]);
        }

        return string.Join(Environment.NewLine, lines);
    }
}
