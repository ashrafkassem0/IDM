using Idm.Infrastructure;
using Xunit;

namespace Idm.Infrastructure.Tests;

public class AssemblyNameTests
{
    [Fact]
    public void ReferencedAssemblyNameIsIdmInfrastructure()
    {
        var assemblyName = typeof(Class1).Assembly.GetName().Name;

        Assert.Equal("Idm.Infrastructure", assemblyName);
    }
}
