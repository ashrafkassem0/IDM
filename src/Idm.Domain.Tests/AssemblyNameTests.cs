using Idm.Domain;
using Xunit;

namespace Idm.Domain.Tests;

public class AssemblyNameTests
{
    [Fact]
    public void ReferencedAssemblyNameIsIdmDomain()
    {
        var assemblyName = typeof(Class1).Assembly.GetName().Name;

        Assert.Equal("Idm.Domain", assemblyName);
    }
}
