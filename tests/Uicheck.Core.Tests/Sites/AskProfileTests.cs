using Uicheck.Core.Sites;
using Uicheck.Core.Tests.Output;
using Xunit;

namespace Uicheck.Core.Tests.Sites;

// The ask switch of a site profile (execution contract, section 5.1): "ask": true turns the asks of plan run on; the
// default is false; any value but true or false is refused.
public sealed class AskProfileTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void Load_NoAsk_IsOff()
    {
        SiteProfilesResult result = Load(ProfileWith(askJson: null));

        Assert.True(result.IsLoaded, result.Error);
        Assert.False(result.Profiles!.Find("a")!.Ask);
    }

    [Theory]
    [InlineData("true", true)]
    [InlineData("false", false)]
    public void Load_ABoolean_IsKept(string json, bool ask)
    {
        SiteProfilesResult result = Load(ProfileWith(json));

        Assert.True(result.IsLoaded, result.Error);
        Assert.Equal(ask, result.Profiles!.Find("a")!.Ask);
    }

    [Theory]
    [InlineData("\"true\"")]
    [InlineData("1")]
    [InlineData("0")]
    [InlineData("{}")]
    [InlineData("[true]")]
    public void Load_ANonBoolean_IsRefusedOnItsLine(string json)
    {
        SiteProfilesResult result = Load(ProfileWith(json));

        Assert.False(result.IsLoaded);
        Assert.Null(result.Profiles);
        Assert.Equal("sites.json: the value must be true or false (line 3)", result.Error);
    }

    private static string ProfileWith(string? askJson)
    {
        // The value of ask is on line 3.
        string ask = askJson is null ? string.Empty : " \"ask\": " + askJson + ",\n";
        return "{ \"sites\": { \"a\": {\n \"baseUrl\": \"http://x/\",\n" + ask
            + " \"loginProbe\": { \"url\": \"/\", \"selector\": \"#x\" } } } }";
    }

    private SiteProfilesResult Load(string json)
    {
        _ = Directory.CreateDirectory(_temp.Path);
        string path = Path.Combine(_temp.Path, "sites.json");
        File.WriteAllText(path, json);
        return SiteProfiles.Load(path);
    }
}
