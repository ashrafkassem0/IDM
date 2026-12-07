using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Win32;

namespace Idm.App.Browser;

/// <summary>
/// Prepares an unpacked copy of the capture extension and opens Chrome's extensions page.
/// Branded Chrome on a computer that is not domain-joined will not silently install an
/// extension from outside the Chrome Web Store, and it ignores the debugging port on the
/// default profile. Loading the unpacked folder is the install Chrome still allows.
/// </summary>
public static class ChromeUnpackedInstaller
{
    /// <summary>Copies the staged extension and drops the update address unpacked Chrome rejects.</summary>
    public static void WriteUnpacked(string sourceDirectory, string destinationDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationDirectory);
        if (Directory.Exists(destinationDirectory))
        {
            Directory.Delete(destinationDirectory, recursive: true);
        }

        Directory.CreateDirectory(destinationDirectory);
        foreach (var file in Directory.EnumerateFiles(sourceDirectory, "*.js"))
        {
            File.Copy(file, Path.Combine(destinationDirectory, Path.GetFileName(file)), overwrite: true);
        }

        var manifestPath = Path.Combine(sourceDirectory, "manifest.json");
        var node = JsonNode.Parse(File.ReadAllText(manifestPath))?.AsObject()
            ?? throw new InvalidDataException("The extension manifest is empty.");
        node.Remove("update_url");
        File.WriteAllText(
            Path.Combine(destinationDirectory, "manifest.json"),
            node.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    /// <summary>True when a Chrome profile already lists <paramref name="extensionId"/>.</summary>
    public static bool IsInstalled(string extensionId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(extensionId);
        var userData = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Google",
            "Chrome",
            "User Data");
        if (!Directory.Exists(userData))
        {
            return false;
        }

        foreach (var directory in Directory.EnumerateDirectories(userData))
        {
            foreach (var name in new[] { "Preferences", "Secure Preferences" })
            {
                var path = Path.Combine(directory, name);
                if (!File.Exists(path))
                {
                    continue;
                }

                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var reader = new StreamReader(stream);
                if (reader.ReadToEnd().Contains("\"" + extensionId + "\"", StringComparison.Ordinal))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Opens the extensions page and selects the unpacked folder in Explorer.</summary>
    public static void ShowInstallSteps(string unpackedDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(unpackedDirectory);
        var chrome = FindChrome();
        if (chrome is not null)
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = chrome,
                UseShellExecute = true,
                ArgumentList = { "chrome://extensions" },
            });
        }

        var manifest = Path.Combine(unpackedDirectory, "manifest.json");
        Process.Start(new ProcessStartInfo
        {
            FileName = "explorer.exe",
            UseShellExecute = true,
            ArgumentList = { "/select," + manifest },
        });
    }

    private static string? FindChrome()
    {
        var registered = Registry.GetValue(
            @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\chrome.exe",
            "",
            null) as string;
        if (!string.IsNullOrWhiteSpace(registered) && File.Exists(registered))
        {
            return registered;
        }

        var program = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            "Google",
            "Chrome",
            "Application",
            "chrome.exe");
        return File.Exists(program) ? program : null;
    }
}
