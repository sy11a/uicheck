using System.Reflection;
using System.Runtime.CompilerServices;
using Xunit;

namespace Uicheck.Testing.Tests;

// The template project (tests/Uicheck.Parked.Template), the one source of the shipped parked-template/: its
// assembly holds the one empty fixture of parked/TemplateFixture.cs. By reflection and by name, because this
// small-tier project must not name a Playwright or an NUnit symbol (R-025).
public sealed class ParkedTemplateTests
{
    private const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic
        | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    private static readonly Type _fixture = typeof(global::Parked.TemplateFixture);

    [Fact]
    public void TheAssembly_IsParkedAndHoldsExactlyTheOneFixtureInTheNamespaceParked()
    {
        Assembly assembly = _fixture.Assembly;

        Assert.Equal("Parked", assembly.GetName().Name);
        string[] types =
        [
            .. assembly.GetTypes()
                .Where(t => !t.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false) && !t.Name.StartsWith('<'))
                .Select(t => t.FullName!)
                .Order(StringComparer.Ordinal),
        ];
        Assert.Equal(["Parked.TemplateFixture"], types);
    }

    [Fact]
    public void TheFixture_IsAPublicSealedParkedTest()
    {
        Assert.True(_fixture.IsPublic);
        Assert.True(_fixture.IsSealed);
        Assert.False(_fixture.IsAbstract);
        Assert.Equal(typeof(ParkedTest), _fixture.BaseType);
    }

    [Fact]
    public void TheFixture_CarriesTheNUnitFixtureAttributeAndNoCategory()
    {
        // The template carries [TestFixture] as uicheck park writes it, but no [Category(...)]: uicheck run
        // --all targets the categories of the accepted tests, and the template is never one of them.
        string[] attributes =
        [
            .. _fixture.GetCustomAttributesData()
                .Select(a => a.AttributeType.FullName!)
                .Where(n => n.StartsWith("NUnit.", StringComparison.Ordinal))
                .Order(StringComparer.Ordinal),
        ];

        Assert.Equal(["NUnit.Framework.TestFixtureAttribute"], attributes);
        CustomAttributeData fixture = _fixture.GetCustomAttributesData()
            .Single(a => a.AttributeType.FullName is "NUnit.Framework.TestFixtureAttribute");
        Assert.Empty(fixture.ConstructorArguments);
        Assert.Empty(fixture.NamedArguments);
    }

    [Fact]
    public void TheFixture_OverridesSiteWithTemplate()
    {
        PropertyInfo site = _fixture.GetProperty("Site", Declared)!;

        MethodInfo getter = site.GetMethod!;
        Assert.True(getter.IsFamily);
        Assert.True(getter.IsVirtual && !getter.IsAbstract);
        Assert.Equal(typeof(ParkedTest), getter.GetBaseDefinition().DeclaringType);
        Assert.Null(site.SetMethod);
        // The getter returns a constant: an uninitialized instance is enough, no Playwright is started.
        object instance = RuntimeHelpers.GetUninitializedObject(_fixture);
        Assert.Equal("template", getter.Invoke(instance, parameters: null));
    }

    [Fact]
    public void TheFixture_DeclaresOnlySiteAndNoTestMethod()
    {
        // An empty fixture: the template ships no test. Its only declared members are Site, its getter and
        // the default constructor.
        string[] members =
        [
            .. _fixture.GetMembers(Declared)
                .Where(m => !m.Name.StartsWith('<') && !m.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false))
                .Select(m => m.MemberType + " " + m.Name)
                .Order(StringComparer.Ordinal),
        ];
        Assert.Equal(["Constructor .ctor", "Method get_Site", "Property Site"], members);

        Assert.DoesNotContain(
            _fixture.GetMethods(Declared).SelectMany(m => m.GetCustomAttributesData()),
            a => a.AttributeType.Namespace is "NUnit.Framework");
    }
}
