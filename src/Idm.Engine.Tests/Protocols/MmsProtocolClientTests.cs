using System.Net;
using System.Net.Sockets;
using Idm.Engine.Protocols;
using Xunit;

namespace Idm.Engine.Tests.Protocols;

public class MmsProtocolClientTests
{
    [Fact]
    public async Task Read_ThrowsAndDoesNotConnect()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            var client = new MmsProtocolClient();
            Assert.IsAssignableFrom<IProtocolClient>(client);

            var exception = await Assert.ThrowsAsync<ProtocolNotSupportedException>(() =>
                client.ReadRangeAsync(
                    new Uri($"mms://127.0.0.1:{port}/clip"),
                    start: 0,
                    end: null,
                    CancellationToken.None));

            Assert.Equal(MmsProtocolClient.NotImplementedMessage, exception.Message);
            Assert.Contains("MMS", exception.Message, StringComparison.Ordinal);
            Assert.Contains("not implemented", exception.Message, StringComparison.OrdinalIgnoreCase);

            var started = Environment.TickCount64;
            while (Environment.TickCount64 - started < 200)
            {
                Assert.False(listener.Pending());
                await Task.Delay(20);
            }
        }
        finally
        {
            listener.Stop();
        }
    }
}
