using Idm.Engine;
using Xunit;

namespace Idm.Engine.Tests;

public class AssemblyNameTests
{
    [Fact]
    public void ReferencedAssemblyNameIsIdmEngine()
    {
        var assemblyName = typeof(Class1).Assembly.GetName().Name;

        Assert.Equal("Idm.Engine", assemblyName);
    }
}
