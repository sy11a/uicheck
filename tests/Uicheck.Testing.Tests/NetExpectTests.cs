using System.Reflection;
using Xunit;

namespace Uicheck.Testing.Tests;

public sealed class NetExpectTests
{
    [Fact]
    public void NetExpect_IsAPublicSealedClass()
    {
        Type type = typeof(NetExpect);

        Assert.True(type.IsPublic);
        Assert.True(type.IsSealed);
        Assert.False(type.IsAbstract);
    }

    [Fact]
    public void NetExpect_HasExactlyTheTwoConstructors()
    {
        string[] constructors =
        [
            .. typeof(NetExpect).GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                .Select(c => (c.IsPublic ? "public" : "other") + "(" + string.Join(", ", c.GetParameters().Select(p => p.ParameterType.Name + " " + p.Name)) + ")")
                .Order(StringComparer.Ordinal),
        ];

        Assert.Equal(["public(String method, Int32 status)", "public(String method, Int32 status, String value)"], constructors);
    }

    [Fact]
    public void NetExpect_HasOnlyTheThreeGetterOnlyProperties()
    {
        PropertyInfo[] properties =
        [
            .. typeof(NetExpect).GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .OrderBy(p => p.Name, StringComparer.Ordinal),
        ];

        string[] names = [.. properties.Select(p => p.Name)];
        Type[] types = [.. properties.Select(p => p.PropertyType)];
        Assert.Equal(["Method", "Status", "Value"], names);
        Assert.Equal([typeof(string), typeof(int), typeof(string)], types);
        Assert.All(properties, p => Assert.Null(p.SetMethod));
        Assert.All(properties, p => Assert.True(p.GetMethod!.IsPublic, p.Name));
    }

    [Fact]
    public void Constructor_WithoutAValue_KeepsTheMethodAndTheStatusAndLeavesTheValueNull()
    {
        NetExpect expect = new("POST", 200);

        Assert.Equal("POST", expect.Method);
        Assert.Equal(200, expect.Status);
        Assert.Null(expect.Value);
    }

    [Fact]
    public void Constructor_WithAValue_KeepsItVerbatim()
    {
        NetExpect expect = new("GET", 404, "p\"Saved\"");

        Assert.Equal("GET", expect.Method);
        Assert.Equal(404, expect.Status);
        Assert.Equal("p\"Saved\"", expect.Value);
    }

    [Fact]
    public void Constructor_WithAnEmptyValue_IsAValueNotNone()
    {
        NetExpect expect = new("GET", 200, string.Empty);

        Assert.Equal(string.Empty, expect.Value);
    }

    [Fact]
    public void Constructor_NullMethodOrNullValue_Throws()
    {
        _ = Assert.Throws<ArgumentNullException>("method", () => new NetExpect(null!, 200));
        _ = Assert.Throws<ArgumentNullException>("method", () => new NetExpect(null!, 200, "x"));
        _ = Assert.Throws<ArgumentNullException>("value", () => new NetExpect("GET", 200, null!));
    }
}
