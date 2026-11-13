using System.Text.Json;
using Uicheck.Core.Sites;
using Uicheck.Core.Tests.Output;
using Xunit;

namespace Uicheck.Core.Tests.Sites;

// The optional parkDir of a site profile (decision 0002 B8): a full path without control characters; the reader never
// looks at the disk, and its error line never carries the path.
public sealed class ParkDirProfileTests : IDisposable
{
    private const string Reason = "parkDir must be a rooted path without control characters, at most 1024 characters";

    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    private static string Rooted(string tail) =>
        Path.Combine(OperatingSystem.IsWindows() ? "C:\\" : "/", tail);

    [Fact]
    public void Load_NoParkDir_IsNull()
    {
        SiteProfilesResult result = Load(ProfileWith(parkDirJson: null));

        Assert.True(result.IsLoaded, result.Error);
        Assert.Null(result.Profiles!.Find("a")!.ParkDir);
    }

    [Fact]
    public void Load_ANullParkDir_IsNull()
    {
        SiteProfilesResult result = Load(ProfileWith("null"));

        Assert.True(result.IsLoaded, result.Error);
        Assert.Null(result.Profiles!.Find("a")!.ParkDir);
    }

    [Theory]
    [InlineData("park")]
    [InlineData("a b/c d")]
    [InlineData("a/../b")]
    [InlineData("caf\u00e9/\u4e2d")]
    public void Load_ARootedPath_IsKeptAsWritten(string tail)
    {
        string path = Rooted(tail);

        SiteProfilesResult result = Load(ProfileWith(JsonSerializer.Serialize(path)));

        Assert.True(result.IsLoaded, result.Error);
        Assert.Equal(path, result.Profiles!.Find("a")!.ParkDir);
    }

    [Fact]
    public void Load_ARootedPathOf1024Characters_IsKept()
    {
        string path = Rooted(new string('a', 1024 - Rooted(string.Empty).Length));
        Assert.Equal(1024, path.Length);

        SiteProfilesResult result = Load(ProfileWith(JsonSerializer.Serialize(path)));

        Assert.True(result.IsLoaded, result.Error);
        Assert.Equal(path, result.Profiles!.Find("a")!.ParkDir);
    }

    [Fact]
    public void Load_AParkDirDoesNotHaveToExist()
    {
        string path = Path.Combine(_temp.Path, "not", "there");

        SiteProfilesResult result = Load(ProfileWith(JsonSerializer.Serialize(path)));

        Assert.Equal(path, result.Profiles!.Find("a")!.ParkDir);
        Assert.False(Directory.Exists(path));
    }

    public static TheoryData<string> Refused()
    {
        return [
        JsonSerializer.Serialize("park"),
        JsonSerializer.Serialize("./park"),
        JsonSerializer.Serialize("../park"),
        JsonSerializer.Serialize("~/park"),
        JsonSerializer.Serialize(string.Empty),
        JsonSerializer.Serialize(" "),
        JsonSerializer.Serialize("C:park"),
        JsonSerializer.Serialize("\\park"),

        // Two separators at the start: UNC and device paths (fix item 9; each of these was accepted on Linux before,
        // where a path of two slashes is fully qualified).
        JsonSerializer.Serialize("//park"),
        JsonSerializer.Serialize("//server/share/park"),
        JsonSerializer.Serialize("///park"),
        JsonSerializer.Serialize("\\\\server\\share\\park"),
        JsonSerializer.Serialize("\\\\?\\C:\\park"),
        JsonSerializer.Serialize("/\\park"),
        JsonSerializer.Serialize("\\/park"),
        JsonSerializer.Serialize(Rooted(new string('a', 1024 - Rooted(string.Empty).Length + 1))),
        JsonSerializer.Serialize(Rooted("a\tb")),
        JsonSerializer.Serialize(Rooted("a\nb")),
        JsonSerializer.Serialize(Rooted("a\0b")),
        JsonSerializer.Serialize(Rooted("a\u007fb")),
        JsonSerializer.Serialize(Rooted("a\u0085b")),
        "5",
        "true",
        "{}",
        "[\"x\"]",
        ];
    }

    [Theory]
    [MemberData(nameof(Refused))]
    public void Load_ABadParkDir_IsRefusedOnTheLineOfTheValueWithoutThePath(string json)
    {
        SiteProfilesResult result = Load(ProfileWith(json));

        Assert.False(result.IsLoaded);
        Assert.Null(result.Profiles);
        Assert.NotNull(result.Error);
        bool isText = json.StartsWith('"');
        string expected = isText
            ? "sites.json: " + Reason + " (line 3)"
            : "sites.json: the value must be a text (line 3)";
        Assert.Equal(expected, result.Error);
    }

    [Fact]
    public void Load_ABadParkDir_NeverEchoesThePath()
    {
        const string Secret = "tok3n-9f8e7d";

        SiteProfilesResult result = Load(ProfileWith(JsonSerializer.Serialize("relative/" + Secret)));

        Assert.False(result.IsLoaded);
        Assert.DoesNotContain(Secret, result.Error, StringComparison.Ordinal);
    }

    private static string ProfileWith(string? parkDirJson)
    {
        // The value of parkDir is on line 3.
        string park = parkDirJson is null ? string.Empty : " \"parkDir\": " + parkDirJson + ",\n";
        return "{ \"sites\": { \"a\": {\n \"baseUrl\": \"http://x/\",\n" + park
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
