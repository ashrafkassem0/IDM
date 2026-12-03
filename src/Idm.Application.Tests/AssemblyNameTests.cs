using Idm.Application;
using Xunit;

namespace Idm.Application.Tests;

public class AssemblyNameTests
{
    [Fact]
    public void ReferencedAssemblyNameIsIdmApplication()
    {
        var assemblyName = typeof(Class1).Assembly.GetName().Name;

        Assert.Equal("Idm.Application", assemblyName);
    }
}
