using System.Reflection;
using Xunit;

namespace Idm.Cli.Tests;

public class AssemblyNameTests
{
    [Fact]
    public void ReferencedAssemblyNameIsIdmCli()
    {
        var assembly = Assembly.Load("Idm.Cli");

        Assert.Equal("Idm.Cli", assembly.GetName().Name);
    }
}
