using Uicheck.Core.Browser;
using Xunit;

namespace Uicheck.Core.Tests.Browser;

public sealed class JsonPathTests
{
    private const string Body = """{"n":12,"b":true,"f":false,"z":null,"s":"x","o":{"k":1},"a":[1,2]}""";

    [Theory]
    [InlineData("n")]
    [InlineData("b")]
    [InlineData("f")]
    [InlineData("z")]
    public void Read_NumberBooleanNull_AreScalarNotString(string path)
    {
        JsonPath.Value value = JsonPath.Read(Body, path);

        Assert.Equal(JsonPath.Kind.Value, value.Kind);
        Assert.True(value.IsScalar);
        Assert.False(value.IsString);
    }

    [Fact]
    public void Read_String_IsStringValue()
    {
        JsonPath.Value value = JsonPath.Read(Body, "s");

        Assert.True(value.IsString);
        Assert.Equal("x", value.Text);
    }

    [Theory]
    [InlineData("o")]
    [InlineData("a")]
    public void Read_ObjectAndArray_AreNotScalar(string path)
    {
        JsonPath.Value value = JsonPath.Read(Body, path);

        Assert.Equal(JsonPath.Kind.Value, value.Kind);
        Assert.False(value.IsScalar);
        Assert.False(value.IsString);
    }
}
