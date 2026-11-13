using System.Reflection;
using Xunit;

[assembly: CLSCompliant(false)]

namespace Uicheck.Testing.Tests;

public sealed class ParkedTestSurfaceTests
{
    private const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic
        | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    // The surface is deliberate: ParkedTest declares exactly what is listed here. A later PR that adds
    // helpers extends this list on purpose; it does not delete the test.
    [Fact]
    public void ParkedTest_IsAPublicAbstractPageTest_WithOnlyTheSiteMember()
    {
        Type type = typeof(ParkedTest);

        Assert.True(type.IsPublic);
        Assert.True(type.IsAbstract);
        // By name: this small-tier project must not name a Playwright symbol (R-025).
        Assert.Equal("Microsoft.Playwright.NUnit.PageTest", type.BaseType?.FullName);

        string[] members =
        [
            .. type.GetMembers(Declared)
                .Where(m => m is not (ConstructorInfo or MethodInfo { IsSpecialName: true }))
                .Select(m => m.Name)
                .Order(StringComparer.Ordinal),
        ];
        Assert.Equal(["Site"], members);

        PropertyInfo site = type.GetProperty("Site", Declared)!;
        Assert.Equal(typeof(string), site.PropertyType);
        MethodInfo getter = site.GetMethod!;
        Assert.True(getter.IsAbstract);
        Assert.True(getter.IsFamily);
        Assert.Null(site.SetMethod);
    }
}
