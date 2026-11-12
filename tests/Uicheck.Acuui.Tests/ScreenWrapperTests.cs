using Xunit;

namespace Uicheck.Acuui.Tests;

public sealed class ScreenWrapperTests
{
    private static ScreenWrapper Sample() =>
        ScreenWrapper.Parse(WrapperSample.Json) ?? throw new InvalidOperationException("the sample must parse");

    [Fact]
    public void Parse_DocumentedShape_KeepsContainersFieldsAndActions()
    {
        ScreenWrapper wrapper = Sample();

        Assert.Equal(3, wrapper.Containers.Count);
        Assert.Equal(5, wrapper.Containers[0].Fields.Count);
        Assert.Equal(3, wrapper.Actions.Count);
        Assert.True(wrapper.Containers[1].IsCollection);
        Assert.False(wrapper.Containers[0].IsCollection);
    }

    [Fact]
    public void Parse_UnknownKeys_AreTolerated()
    {
        ScreenWrapper? wrapper = ScreenWrapper.Parse("""{"novel":{"a":1},"containers":[],"actions":[],"x":[1,2]}""");

        Assert.NotNull(wrapper);
    }

    [Fact]
    public void Parse_MissingKeys_AreEmptyOrNull()
    {
        ScreenWrapper? wrapper = ScreenWrapper.Parse("""{"containers":[{"graphView":"V"}]}""");

        Assert.NotNull(wrapper);
        Assert.Empty(wrapper.Actions);
        WrapperContainer container = Assert.Single(wrapper.Containers);
        Assert.Null(container.Id);
        Assert.False(container.IsCollection);
        Assert.Empty(container.Fields);
    }

    [Fact]
    public void Parse_EmptyContainers_IsAnEmptyWrapper()
    {
        ScreenWrapper? wrapper = ScreenWrapper.Parse("""{"containers":[]}""");

        Assert.NotNull(wrapper);
        Assert.Empty(wrapper.Containers);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"error":"x"}""")]
    public void Parse_NoContainersArray_IsNull(string json)
        => Assert.Null(ScreenWrapper.Parse(json));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("{")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("\"text\"")]
    [InlineData("{\"containers\":")]
    public void Parse_NotAWrapperObject_IsNull(string json)
        => Assert.Null(ScreenWrapper.Parse(json));

    [Fact]
    public void Parse_Null_IsNull()
        => Assert.Null(ScreenWrapper.Parse(null));

    [Fact]
    public void Field_ByViewAndName_FindsTheField()
    {
        WrapperField? field = Sample().Field("Order", "Description");

        Assert.Equal("edOrder-Description", field?.Id);
    }

    [Fact]
    public void Field_UnknownViewOrName_IsNull()
    {
        ScreenWrapper wrapper = Sample();

        Assert.Null(wrapper.Field("Nope", "Description"));
        Assert.Null(wrapper.Field("Order", "Nope"));
    }

    [Theory]
    [InlineData("Evil")]
    [InlineData("Spaced")]
    [InlineData("Selector")]
    public void Field_UnsafeId_CountsAsMissing(string name)
        => Assert.Null(Sample().Field("Order", name));

    [Fact]
    public void Grid_ByView_FindsTheCollection()
        => Assert.Equal("grid-Details", Sample().Grid("Details")?.Id);

    [Fact]
    public void Grid_AFormView_AnUnknownView_AnUnsafeId_AreNull()
    {
        ScreenWrapper wrapper = Sample();

        Assert.Null(wrapper.Grid("Order"));
        Assert.Null(wrapper.Grid("Nope"));
        Assert.Null(wrapper.Grid("Lines"));
    }

    [Fact]
    public void Column_ByName_FindsTheColumn_AnUnsafeIdIsMissing()
    {
        ScreenWrapper wrapper = Sample();
        WrapperContainer grid = wrapper.Grid("Details")!;

        Assert.Equal("grid-Details_Quantity_editor", ScreenWrapper.Column(grid, "Quantity")?.Id);
        Assert.Null(ScreenWrapper.Column(grid, "Bad"));
        Assert.Null(ScreenWrapper.Column(grid, "Nope"));
    }

    [Theory]
    [InlineData("save", "save")]
    [InlineData("Save", "save")]
    [InlineData("SAVE", "save")]
    [InlineData("release order", "release")]
    [InlineData("Release Order", "release")]
    public void Action_ByIdOrDisplayName_IgnoringCase(string word, string id)
        => Assert.Equal(id, Sample().Action(word)?.Id);

    [Theory]
    [InlineData("Hostile")]
    [InlineData("x\" onload=\"")]
    [InlineData("nope")]
    [InlineData("")]
    public void Action_UnknownOrUnsafeId_IsNull(string word)
        => Assert.Null(Sample().Action(word));
}
