using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Idm.App.Resources;
using Microsoft.Win32;

namespace Idm.App.Browser;

/// <summary>Where an install attempt stopped.</summary>
public enum BrowserInstallStatus
{
    /// <summary>The host, the package, and the Chrome policy are in place.</summary>
    Ready,

    /// <summary>The extension files could not be found.</summary>
    MissingExtension,

    /// <summary>The native messaging host executable could not be found.</summary>
    MissingHost,

    /// <summary>Packing or registering failed.</summary>
    Failed,
}

/// <summary>Result of one install attempt. <see cref="Detail"/> is a path or a short reason.</summary>
public sealed record BrowserInstallResult(
    BrowserInstallStatus Status,
    string ExtensionId,
    int Port,
    string Detail,
    bool Fresh,
    string? UserMessage = null);

/// <summary>Writes one registry value under HKCU. Tests supply a dictionary instead of the real hive.</summary>
public interface IBrowserRegistry
{
    /// <summary>Sets <paramref name="valueName"/>. An empty name writes the default value of <paramref name="keyPath"/>.</summary>
    void SetValue(string keyPath, string valueName, string value);

    /// <summary>Reads a string value, or null when the key or value is absent.</summary>
    string? GetValue(string keyPath, string valueName);
}

/// <summary>HKCU registry writer.</summary>
public sealed class WindowsBrowserRegistry : IBrowserRegistry
{
    /// <inheritdoc />
    public void SetValue(string keyPath, string valueName, string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(keyPath);
        ArgumentNullException.ThrowIfNull(valueName);
        ArgumentNullException.ThrowIfNull(value);
        using var key = Registry.CurrentUser.CreateSubKey(keyPath);
        key?.SetValue(valueName, value, RegistryValueKind.String);
    }

    /// <inheritdoc />
    public string? GetValue(string keyPath, string valueName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(keyPath);
        ArgumentNullException.ThrowIfNull(valueName);
        using var key = Registry.CurrentUser.OpenSubKey(keyPath, writable: false);
        return key?.GetValue(valueName) as string;
    }
}

/// <summary>
/// Registers the native messaging host and publishes a CRX3 package for Chrome and Edge.
/// Chrome installs the package from the local update page the next time it starts.
/// </summary>
public sealed class BrowserIntegration : IDisposable
{
    /// <summary>First TCP port tried for the update page.</summary>
    public const int FirstPort = 47321;

    private readonly IBrowserRegistry _registry;
    private readonly bool _writeRegistry;
    private BrowserUpdateServer? _server;
    private int _disposed;

    /// <summary>
    /// Creates an installer.
    /// <paramref name="writeRegistry"/> is false in tests that only check the package and the update page.
    /// </summary>
    public BrowserIntegration(IBrowserRegistry? registry = null, bool writeRegistry = true)
    {
        _registry = registry ?? new WindowsBrowserRegistry();
        _writeRegistry = writeRegistry;
    }

    /// <summary>Extension directory next to the app, or the repository copy when this is a local build.</summary>
    public static string? FindExtensionDirectory()
    {
        return FindUp("extensions", "chromium", "manifest.json")
            ?? FindSibling("browser", "chromium", "manifest.json");
    }

    /// <summary>Native host executable next to the app, or the host project's build output.</summary>
    public static string? FindHostExecutable()
    {
        var beside = Path.Combine(AppContext.BaseDirectory, "Idm.Host.exe");
        if (File.Exists(beside))
        {
            return beside;
        }

        var built = FindUp("src", "Idm.Host", "bin");
        if (built is null)
        {
            return null;
        }

        foreach (var configuration in new[] { "Debug", "Release" })
        {
            var candidate = Path.Combine(built, configuration, "net10.0-windows", "Idm.Host.exe");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>
    /// Copies the extension, packs it, starts the update page, and registers Chrome and Edge.
    /// A second call refreshes the package and keeps the same page.
    /// </summary>
    public BrowserInstallResult Install(string extensionDirectory, string hostExecutablePath, string dataDirectory)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        if (string.IsNullOrWhiteSpace(extensionDirectory) || !File.Exists(Path.Combine(extensionDirectory, "manifest.json")))
        {
            return new BrowserInstallResult(BrowserInstallStatus.MissingExtension, "", 0, extensionDirectory ?? "", false);
        }

        if (string.IsNullOrWhiteSpace(hostExecutablePath) || !File.Exists(hostExecutablePath))
        {
            return new BrowserInstallResult(BrowserInstallStatus.MissingHost, "", 0, hostExecutablePath ?? "", false);
        }

        try
        {
            Directory.CreateDirectory(dataDirectory);
            var keyPath = Path.Combine(dataDirectory, "extension-key.xml");
            var keyXml = File.Exists(keyPath) ? File.ReadAllText(keyPath) : Crx3Packer.CreateKeyXml();
            if (!File.Exists(keyPath))
            {
                File.WriteAllText(keyPath, keyXml);
            }

            var extensionId = Crx3Packer.ExtensionId(keyXml);
            _server ??= BrowserUpdateServer.Start(FirstPort);
            var staged = Path.Combine(dataDirectory, "extension");
            StageExtension(extensionDirectory, staged, keyXml, _server.Port);
            var crxPath = Path.Combine(dataDirectory, "extension.crx");
            Crx3Packer.Pack(staged, keyXml, crxPath);
            var crx = File.ReadAllBytes(crxPath);
            var updateUrl = $"http://127.0.0.1:{_server.Port.ToString(System.Globalization.CultureInfo.InvariantCulture)}/update.xml";
            var codebase = $"http://127.0.0.1:{_server.Port.ToString(System.Globalization.CultureInfo.InvariantCulture)}/extension.crx";
            _server.Publish(UpdateXml(extensionId, codebase), crx);

            var hostManifest = Path.Combine(dataDirectory, "com.idm.host.json");
            WriteHostManifest(hostManifest, hostExecutablePath, extensionId);
            if (_writeRegistry)
            {
                Register(hostManifest, extensionId, updateUrl, _server.Port);
            }

            var markerPath = Path.Combine(dataDirectory, "browser-installed.txt");
            var marker = extensionId + "|" + updateUrl;
            var fresh = !File.Exists(markerPath) || File.ReadAllText(markerPath) != marker;
            File.WriteAllText(markerPath, marker);
            return new BrowserInstallResult(BrowserInstallStatus.Ready, extensionId, _server.Port, hostManifest, fresh);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or CryptographicException or SocketException or JsonException)
        {
            return new BrowserInstallResult(
                BrowserInstallStatus.Failed,
                "",
                _server?.Port ?? 0,
                exception.GetType().Name + ": " + exception.Message,
                false);
        }
    }

    /// <summary>Stops the update page.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _server?.Dispose();
        _server = null;
    }

    private void Register(string hostManifest, string extensionId, string updateUrl, int port)
    {
        var originPattern = $"http://127.0.0.1:{port.ToString(System.Globalization.CultureInfo.InvariantCulture)}/*";
        var denied = new List<(string Key, string Name, string Value)>();
        foreach (var root in new[] { "Google\\Chrome", "Microsoft\\Edge" })
        {
            Put(denied, $@"Software\{root}\NativeMessagingHosts\com.idm.manager.host", "", hostManifest);
            Put(denied, $@"Software\Policies\{root}\ExtensionInstallForcelist", "1", extensionId + ";" + updateUrl);
            Put(denied, $@"Software\Policies\{root}\ExtensionInstallSources", "1", originPattern);
        }

        if (denied.Count == 0)
        {
            return;
        }

        ElevatePolicyWrites(denied);
        foreach (var write in denied)
        {
            if (!string.Equals(_registry.GetValue(write.Key, write.Name), write.Value, StringComparison.Ordinal))
            {
                throw new UnauthorizedAccessException("Chrome policy was not written: " + write.Key);
            }
        }
    }

    private void Put(List<(string Key, string Name, string Value)> denied, string keyPath, string valueName, string value)
    {
        if (string.Equals(_registry.GetValue(keyPath, valueName), value, StringComparison.Ordinal))
        {
            return;
        }

        try
        {
            _registry.SetValue(keyPath, valueName, value);
        }
        catch (UnauthorizedAccessException) when (_registry is WindowsBrowserRegistry)
        {
            denied.Add((keyPath, valueName, value));
        }
    }

    /// <summary>
    /// Writes policy keys the user hive keeps read-only. One consent dialog covers every denied value,
    /// and a later install skips the dialog when those values already match.
    /// </summary>
    private static void ElevatePolicyWrites(List<(string Key, string Name, string Value)> writes)
    {
        var executable = FindPolicyExecutable();
        if (executable is null)
        {
            throw new UnauthorizedAccessException("Idm.ChromePolicy.exe was not found.");
        }

        NotifyPolicyConsent();
        var start = new ProcessStartInfo
        {
            FileName = executable,
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Hidden,
        };
        foreach (var write in writes)
        {
            start.ArgumentList.Add(write.Key);
            start.ArgumentList.Add(write.Name.Length == 0 ? "(default)" : write.Name);
            start.ArgumentList.Add(write.Value);
        }

        try
        {
            using var process = Process.Start(start);
            if (process is null)
            {
                throw new UnauthorizedAccessException("The policy elevation did not start.");
            }

            if (!process.WaitForExit(120000))
            {
                throw new UnauthorizedAccessException("The policy elevation timed out.");
            }

            if (process.ExitCode != 0)
            {
                throw new UnauthorizedAccessException(
                    "The policy elevation exited with code " + process.ExitCode.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".");
            }
        }
        catch (Win32Exception exception)
        {
            throw new UnauthorizedAccessException(exception.Message, exception);
        }
    }

    private static void NotifyPolicyConsent()
    {
        var application = System.Windows.Application.Current;
        if (application is null)
        {
            return;
        }

        application.Dispatcher.Invoke(() =>
            System.Windows.MessageBox.Show(
                UiText.Get("Options.PolicyConsent"),
                UiText.Get("App.Title"),
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Information));
    }

    private static string? FindPolicyExecutable()
    {
        var beside = Path.Combine(AppContext.BaseDirectory, "Idm.ChromePolicy.exe");
        if (File.Exists(beside))
        {
            return beside;
        }

        var built = FindUp("src", "Idm.ChromePolicy", "bin");
        if (built is null)
        {
            return null;
        }

        foreach (var configuration in new[] { "Debug", "Release" })
        {
            var candidate = Path.Combine(built, configuration, "net10.0-windows", "Idm.ChromePolicy.exe");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    private static void WriteHostManifest(string path, string hostExecutablePath, string extensionId)
    {
        var manifest = new
        {
            name = "com.idm.manager.host",
            description = "Internet Download Manager native messaging host",
            path = Path.GetFullPath(hostExecutablePath),
            type = "stdio",
            allowed_origins = new[] { "chrome-extension://" + extensionId + "/" },
        };
        File.WriteAllText(path, JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }));
    }

    private static string UpdateXml(string extensionId, string codebase)
    {
        return $"""
            <?xml version='1.0' encoding='UTF-8'?>
            <gupdate xmlns='http://www.google.com/update2/response' protocol='2.0'>
              <app appid='{extensionId}'>
                <updatecheck codebase='{codebase}' version='1.0.0' />
              </app>
            </gupdate>
            """;
    }

    private static void StageExtension(string source, string destination, string keyXml, int port)
    {
        if (Directory.Exists(destination))
        {
            Directory.Delete(destination, recursive: true);
        }

        Directory.CreateDirectory(destination);
        foreach (var file in Directory.EnumerateFiles(source, "*.js"))
        {
            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)), overwrite: true);
        }

        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(source, "manifest.json")));
        var root = new Dictionary<string, object?>();
        foreach (var property in document.RootElement.EnumerateObject())
        {
            root[property.Name] = JsonSerializer.Deserialize<object>(property.Value.GetRawText());
        }

        root["key"] = Crx3Packer.PublicKeyBase64(keyXml);
        root["update_url"] = $"http://127.0.0.1:{port.ToString(System.Globalization.CultureInfo.InvariantCulture)}/update.xml";
        File.WriteAllText(
            Path.Combine(destination, "manifest.json"),
            JsonSerializer.Serialize(root, new JsonSerializerOptions { WriteIndented = true }));
    }

    private static string? FindSibling(params string[] parts)
    {
        var path = AppContext.BaseDirectory;
        foreach (var part in parts)
        {
            path = Path.Combine(path, part);
        }

        return File.Exists(path) ? Path.GetDirectoryName(path) : null;
    }

    private static string? FindUp(params string[] parts)
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        for (var depth = 0; depth < 8 && current is not null; depth++)
        {
            var path = current.FullName;
            foreach (var part in parts)
            {
                path = Path.Combine(path, part);
            }

            if (File.Exists(path))
            {
                return Path.GetDirectoryName(path);
            }

            if (Directory.Exists(path) && parts[^1] == "bin")
            {
                return path;
            }

            current = current.Parent;
        }

        return null;
    }
}

/// <summary>Tiny HTTP page that serves the CRX and its update manifest on 127.0.0.1.</summary>
internal sealed class BrowserUpdateServer : IDisposable
{
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _shutdown = new();
    private readonly object _gate = new();
    private byte[] _xml = [];
    private byte[] _crx = [];

    private BrowserUpdateServer(TcpListener listener)
    {
        _listener = listener;
        Port = ((IPEndPoint)listener.LocalEndpoint).Port;
        _ = AcceptAsync();
    }

    public int Port { get; }

    public static BrowserUpdateServer Start(int firstPort)
    {
        for (var port = firstPort; port < firstPort + 10; port++)
        {
            var listener = new TcpListener(IPAddress.Loopback, port);
            try
            {
                listener.Start();
                return new BrowserUpdateServer(listener);
            }
            catch (SocketException)
            {
                listener.Stop();
            }
        }

        throw new IOException("The browser update page could not listen.");
    }

    public void Publish(string xml, byte[] crx)
    {
        ArgumentNullException.ThrowIfNull(xml);
        ArgumentNullException.ThrowIfNull(crx);
        lock (_gate)
        {
            _xml = Encoding.UTF8.GetBytes(xml);
            _crx = crx;
        }
    }

    public void Dispose()
    {
        _shutdown.Cancel();
        _listener.Stop();
        _shutdown.Dispose();
    }

    private async Task AcceptAsync()
    {
        try
        {
            while (!_shutdown.IsCancellationRequested)
            {
                var client = await _listener.AcceptTcpClientAsync(_shutdown.Token).ConfigureAwait(false);
                _ = Task.Run(() => Serve(client));
            }
        }
        catch (Exception)
        {
            // Stopping the listener ends the accept loop.
        }
    }

    private void Serve(TcpClient client)
    {
        using (client)
        {
            try
            {
                using var stream = client.GetStream();
                stream.ReadTimeout = 2000;
                var request = ReadRequest(stream);
                var path = RequestPath(request);
                byte[] body;
                string type;
                lock (_gate)
                {
                    if (path.StartsWith("/extension.crx", StringComparison.Ordinal))
                    {
                        body = _crx;
                        type = "application/x-chrome-extension";
                    }
                    else
                    {
                        body = _xml;
                        type = "text/xml; charset=utf-8";
                    }
                }

                var header = Encoding.ASCII.GetBytes(
                    "HTTP/1.1 200 OK\r\nContent-Type: "
                    + type
                    + "\r\nContent-Length: "
                    + body.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "\r\nConnection: close\r\n\r\n");
                stream.Write(header);
                stream.Write(body);
            }
            catch (Exception)
            {
                // A closed browser connection is not an install failure.
            }
        }
    }

    private static string ReadRequest(NetworkStream stream)
    {
        var buffer = new byte[2048];
        var read = stream.Read(buffer, 0, buffer.Length);
        return Encoding.ASCII.GetString(buffer, 0, Math.Max(read, 0));
    }

    private static string RequestPath(string request)
    {
        var line = request.Split('\n', 2)[0];
        var parts = line.Split(' ');
        return parts.Length >= 2 ? parts[1] : "/";
    }
}
