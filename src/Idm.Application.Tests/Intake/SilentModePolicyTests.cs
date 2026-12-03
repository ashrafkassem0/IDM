using Idm.Application.Intake;
using Idm.Domain.Settings;
using Xunit;

namespace Idm.Application.Tests.Intake;

public class SilentModePolicyTests
{
    [Fact]
    public void SilentModeHidesTheThreeDialogs()
    {
        var settings = new AppSettings(
            [],
            [],
            [],
            quota: null,
            AppTheme.Light,
            silentMode: true);

        var dialogs = SilentModePolicy.Decide(settings.SilentMode);

        Assert.True(settings.SilentMode);
        Assert.False(dialogs.ShowFileInfo);
        Assert.False(dialogs.ShowProgress);
        Assert.False(dialogs.ShowCompletion);
    }

    [Fact]
    public void TurningSilentModeOffShowsTheFileInfoDialog()
    {
        var silent = new AppSettings([], [], [], quota: null, AppTheme.Light, silentMode: true);
        var hidden = SilentModePolicy.Decide(silent.SilentMode);
        Assert.False(hidden.ShowFileInfo);

        var speaking = new AppSettings([], [], [], quota: null, AppTheme.Dark, silentMode: false);
        var shown = SilentModePolicy.Decide(speaking.SilentMode);

        Assert.False(speaking.SilentMode);
        Assert.True(shown.ShowFileInfo);
        Assert.True(shown.ShowProgress);
        Assert.True(shown.ShowCompletion);
    }
}
