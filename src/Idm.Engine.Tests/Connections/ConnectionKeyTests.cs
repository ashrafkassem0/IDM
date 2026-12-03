using System.Reflection;
using Idm.Engine.Connections;
using Xunit;

namespace Idm.Engine.Tests.Connections;

public class ConnectionKeyTests
{
    [Fact]
    public void KeyHasNoPasswordAndTreatsHostCaseAsEqual()
    {
        const string password = "P@ssw0rd-sentinel";
        var upper = new ConnectionKey("HTTPS", "CDN.Example", 443, "proxy-a", "secret-a");
        var lower = new ConnectionKey("https", "cdn.example", 443, "proxy-a", "secret-a");

        Assert.Equal(upper, lower);
        Assert.True(upper == lower);
        Assert.Equal(upper.GetHashCode(), lower.GetHashCode());

        var byCase = new Dictionary<ConnectionKey, int> { [upper] = 1 };
        Assert.Equal(1, byCase[lower]);

        Assert.NotEqual(upper, new ConnectionKey("https", "other.example", 443, "proxy-a", "secret-a"));
        Assert.NotEqual(upper, new ConnectionKey("ftp", "cdn.example", 443, "proxy-a", "secret-a"));
        Assert.NotEqual(upper, new ConnectionKey("https", "cdn.example", 8443, "proxy-a", "secret-a"));
        Assert.NotEqual(upper, new ConnectionKey("https", "cdn.example", 443, "proxy-b", "secret-a"));
        Assert.NotEqual(upper, new ConnectionKey("https", "cdn.example", 443, "proxy-a", "secret-b"));

        var text = upper.ToString();
        Assert.DoesNotContain(password, text, StringComparison.Ordinal);
        Assert.DoesNotContain("password", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secret-a", text, StringComparison.Ordinal);

        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        foreach (var property in typeof(ConnectionKey).GetProperties(flags))
        {
            Assert.DoesNotContain("password", property.Name, StringComparison.OrdinalIgnoreCase);
        }

        foreach (var field in typeof(ConnectionKey).GetFields(flags))
        {
            Assert.DoesNotContain("password", field.Name, StringComparison.OrdinalIgnoreCase);
        }

        foreach (var constructor in typeof(ConnectionKey).GetConstructors())
        {
            foreach (var parameter in constructor.GetParameters())
            {
                Assert.DoesNotContain("password", parameter.Name, StringComparison.OrdinalIgnoreCase);
            }
        }

        var names = typeof(ConnectionKey)
            .GetProperties(BindingFlags.Instance | BindingFlags.Public)
            .Select(property => property.Name)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(["Host", "Port", "ProxyId", "Scheme", "SecretId"], names);
    }
}
