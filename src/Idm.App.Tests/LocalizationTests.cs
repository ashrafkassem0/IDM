using System.Globalization;
using Idm.App.Controls;
using Idm.App.Resources;
using Idm.Engine.Protocols;
using Xunit;

namespace Idm.App.Tests;

public sealed class LocalizationTests
{
    [Fact]
    public void EnglishOnlyKeyIsReturnedWhenTheUiLanguageIsArabic()
    {
        var previousCulture = CultureInfo.CurrentCulture;
        var previousUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            var arabic = CultureInfo.GetCultureInfo("ar");
            CultureInfo.CurrentCulture = arabic;
            CultureInfo.CurrentUICulture = arabic;

            const string key = "Fallback.EnglishOnly";
            var text = UiText.Get(key);

            Assert.Equal("ar", CultureInfo.CurrentUICulture.TwoLetterISOLanguageName);
            Assert.Equal("Fixed English message", text);
            Assert.NotEqual(key, text);
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
            CultureInfo.CurrentUICulture = previousUiCulture;
        }
    }

    [Fact]
    public void ArabicTextWinsWhenBothResourcesDefineTheKey()
    {
        var text = UiText.Get("Main.Add");
        Assert.Equal("إضافة", text);
        Assert.NotEqual("Add", text);
        Assert.NotEqual("Main.Add", text);
    }

    [Fact]
    public void MissingKeyReturnsArabicInsteadOfTheKeyName()
    {
        const string key = "Missing.Both.Languages";
        var text = UiText.Get(key);
        Assert.Equal("رسالة غير متوفرة", text);
        Assert.NotEqual(key, text);
    }

    [Fact]
    public void EngineFailureCodeIsTranslatedWithoutTheRuntimeMessage()
    {
        var rejected = new ResumeRejectedException(12);
        var resume = UiText.ForException(rejected);
        Assert.Equal("الخادم لا يدعم استئناف التحميل.", resume);
        Assert.DoesNotContain(rejected.Message, resume, StringComparison.Ordinal);
        Assert.NotEqual(nameof(ResumeRejectionReason.ResumeNotSupported), resume);

        var protocol = new ProtocolNotSupportedException(MmsProtocolClient.NotImplementedMessage);
        var protocolText = UiText.ForException(protocol);
        Assert.Equal("موصّل البروتوكول غير مكتمل.", protocolText);
        Assert.DoesNotContain(protocol.Message, protocolText, StringComparison.Ordinal);

        var runtime = new InvalidOperationException("runtime secret 42");
        var startup = UiText.ForException(runtime);
        Assert.Equal("تعذر تشغيل البرنامج.", startup);
        Assert.DoesNotContain(runtime.Message, startup, StringComparison.Ordinal);
        Assert.DoesNotContain("runtime secret", startup, StringComparison.Ordinal);
    }

    [Fact]
    public void UnknownRemainingTimeUsesTheArabicResource()
    {
        Assert.Equal("غير معروف", new ProgressSurface().RemainingText);
        Assert.Equal(UiText.Get("Progress.Unknown"), new ProgressSurface().RemainingText);
    }
}
