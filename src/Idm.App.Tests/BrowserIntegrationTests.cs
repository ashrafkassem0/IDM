using System.IO;
using System.Net.Sockets;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows.Threading;
using Idm.App.Browser;
using Idm.App.Composition;
using Xunit;

namespace Idm.App.Tests;

public sealed class BrowserIntegrationTests
{
    [Fact]
    public void CrxIdMatchesThePublicKeyAndThePackageStartsWithCr24()
    {
        var directory = Path.Combine(Path.GetTempPath(), "idm-crx-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var key = Crx3Packer.CreateKeyXml();
            var id = Crx3Packer.ExtensionId(key);
            Assert.Equal(32, id.Length);
            Assert.Matches("^[a-p]{32}$", id);
            using (var rsa = RSA.Create())
            {
                rsa.FromXmlString(key);
                Assert.Equal(id, Crx3Packer.ExtensionId(rsa.ExportSubjectPublicKeyInfo()));
            }

            File.WriteAllText(Path.Combine(directory, "manifest.json"), """{"manifest_version":3,"name":"IDM","version":"1.0.0"}""");
            File.WriteAllText(Path.Combine(directory, "background.js"), "/* capture */");
            var crx = Path.Combine(directory, "extension.crx");
            Crx3Packer.Pack(directory, key, crx);
            var bytes = File.ReadAllBytes(crx);
            Assert.Equal((byte)'C', bytes[0]);
            Assert.Equal((byte)'r', bytes[1]);
            Assert.Equal((byte)'2', bytes[2]);
            Assert.Equal((byte)'4', bytes[3]);
            Assert.Equal(3, BitConverter.ToInt32(bytes, 4));
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Fact]
    public void InstallPublishesThePackageAndRegistersChrome()
    {
        var root = Path.Combine(Path.GetTempPath(), "idm-browser-" + Guid.NewGuid().ToString("N"));
        var source = Path.Combine(root, "source");
        var data = Path.Combine(root, "data");
        Directory.CreateDirectory(source);
        var registry = new MemoryRegistry();
        using var integration = new BrowserIntegration(registry, writeRegistry: true);
        try
        {
            File.WriteAllText(
                Path.Combine(source, "manifest.json"),
                """{"manifest_version":3,"name":"Internet Download Manager","version":"1.0.0"}""");
            File.WriteAllText(Path.Combine(source, "background.js"), "export const ready = true;");
            var host = Path.Combine(root, "Idm.Host.exe");
            File.WriteAllBytes(host, [0x4D, 0x5A]);

            var result = integration.Install(source, host, data);

            Assert.Equal(BrowserInstallStatus.Ready, result.Status);
            Assert.True(result.Fresh);
            Assert.Equal(32, result.ExtensionId.Length);
            Assert.True(File.Exists(Path.Combine(data, "extension.crx")));
            Assert.True(registry.Values.TryGetValue((@"Software\Google\Chrome\NativeMessagingHosts\com.idm.manager.host", ""), out var manifestPath));
            using var manifest = JsonDocument.Parse(File.ReadAllText(manifestPath));
            Assert.Equal("com.idm.manager.host", manifest.RootElement.GetProperty("name").GetString());
            Assert.Equal(host, manifest.RootElement.GetProperty("path").GetString());
            Assert.Equal(
                "chrome-extension://" + result.ExtensionId + "/",
                manifest.RootElement.GetProperty("allowed_origins")[0].GetString());
            Assert.True(registry.Values.ContainsKey((@"Software\Policies\Google\Chrome\ExtensionInstallForcelist", "1")));
            var policy = registry.Values[(@"Software\Policies\Google\Chrome\ExtensionInstallForcelist", "1")];
            Assert.StartsWith(result.ExtensionId + ";", policy, StringComparison.Ordinal);

            var xml = Get(result.Port, "/update.xml");
            Assert.Contains(result.ExtensionId, xml, StringComparison.Ordinal);
            var crx = GetBytes(result.Port, "/extension.crx");
            Assert.Equal("Cr24", Encoding.ASCII.GetString(crx, 0, 4));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Fact]
    public void SessionOpensCategoriesQueuesAndCommands()
    {
        RunOnSta(() =>
        {
            var directory = Path.Combine(Path.GetTempPath(), "idm-session-" + Guid.NewGuid().ToString("N"));
            try
            {
                var session = AppSession.Open(Path.Combine(directory, "idm.sqlite"));
                try
                {
                    Assert.Contains(session.ViewModel.Queues, queue => queue.Name == "الرئيسية");
                    Assert.NotNull(session.ViewModel.AllDownloads.Children);
                    Assert.Contains(session.ViewModel.AllDownloads.Children, node => node.Title == "General");
                    Assert.NotNull(session.ViewModel.Commands.Add);
                    Assert.True(session.ViewModel.Commands.Add.CanExecute(null));
                    Assert.Equal(0, session.ViewModel.StopAll());
                    Assert.Equal(0, session.ViewModel.StartWaiting(null));
                    Assert.Equal(0, session.ViewModel.DeleteCompleted());
                }
                finally
                {
                    session.DisposeAsync().AsTask().GetAwaiter().GetResult();
                }
            }
            finally
            {
                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, recursive: true);
                }

                Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
        });
    }

    private static string Get(int port, string path)
    {
        return Encoding.UTF8.GetString(GetBytes(port, path));
    }

    private static byte[] GetBytes(int port, string path)
    {
        using var client = new TcpClient("127.0.0.1", port);
        using var stream = client.GetStream();
        var request = Encoding.ASCII.GetBytes("GET " + path + " HTTP/1.1\r\nHost: 127.0.0.1\r\nConnection: close\r\n\r\n");
        stream.Write(request);
        using var body = new MemoryStream();
        var buffer = new byte[8192];
        int read;
        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
        {
            body.Write(buffer, 0, read);
        }

        var raw = body.ToArray();
        var marker = Encoding.ASCII.GetBytes("\r\n\r\n");
        for (var index = 0; index <= raw.Length - marker.Length; index++)
        {
            var match = true;
            for (var offset = 0; offset < marker.Length; offset++)
            {
                if (raw[index + offset] != marker[offset])
                {
                    match = false;
                    break;
                }
            }

            if (match)
            {
                var start = index + marker.Length;
                return raw[start..];
            }
        }

        return raw;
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

    [Fact]
    public void UnpackedManifestDropsTheUpdateAddress()
    {
        var source = Path.Combine(Path.GetTempPath(), "idm-unpacked-src-" + Guid.NewGuid().ToString("N"));
        var destination = Path.Combine(Path.GetTempPath(), "idm-unpacked-dst-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(source);
        try
        {
            File.WriteAllText(Path.Combine(source, "background.js"), "export const ready = true;");
            File.WriteAllText(
                Path.Combine(source, "manifest.json"),
                """{"manifest_version":3,"name":"Internet Download Manager","version":"1.0.0","key":"abc","update_url":"http://127.0.0.1:47321/update.xml"}""");

            ChromeUnpackedInstaller.WriteUnpacked(source, destination);

            using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(destination, "manifest.json")));
            Assert.False(manifest.RootElement.TryGetProperty("update_url", out _));
            Assert.Equal("abc", manifest.RootElement.GetProperty("key").GetString());
            Assert.True(File.Exists(Path.Combine(destination, "background.js")));
        }
        finally
        {
            if (Directory.Exists(source))
            {
                Directory.Delete(source, recursive: true);
            }

            if (Directory.Exists(destination))
            {
                Directory.Delete(destination, recursive: true);
            }
        }
    }

    private sealed class MemoryRegistry : IBrowserRegistry
    {
        public Dictionary<(string Key, string Name), string> Values { get; } = [];

        public void SetValue(string keyPath, string valueName, string value)
        {
            Values[(keyPath, valueName)] = value;
        }

        public string? GetValue(string keyPath, string valueName)
        {
            return Values.TryGetValue((keyPath, valueName), out var value) ? value : null;
        }
    }
}
