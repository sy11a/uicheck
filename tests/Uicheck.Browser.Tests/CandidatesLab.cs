using System.Text;
using Uicheck.Acuui;
using Uicheck.Core.Sites;
using Xunit;

namespace Uicheck.Browser.Tests;

// One logged-in lab whose acuui layer has an environment of its own: the config directory is a folder of this fixture,
// so the overlay of its site is the file the test writes there and no file of the user is read. The name of the site
// names the file: SiteName + ".candidates.json". A lab of another site derives and overrides SiteName, and may share
// the config directory of this lab, as two sites of one user do.
public class CandidatesLab : IAsyncLifetime, IUserEnvironment
{
    private string _directory = string.Empty;

    // The folder the lab claimed: the config directory, until the lab shares the directory of another lab.
    private string _owned = string.Empty;

    internal LabHost Lab { get; private set; } = null!;

    public string ApplicationData => string.Empty;

    public string LocalApplicationData => string.Empty;

    // The name of the site of the lab: the layer reads the overlay of the site under it.
    protected virtual string SiteName => "lab";

    private string Overlay => Path.Combine(_directory, SiteName + ".candidates.json");

    public string? Variable(string name) =>
        string.Equals(name, SitePaths.ConfigDirectoryVariable, StringComparison.Ordinal) ? _directory : null;

    // Shares the config directory of another lab: the file of the overlay of each site lies beside the file of the
    // other, and each layer of the test reads only the file of its own site. The lab keeps the folder it claimed and
    // releases that one alone.
    internal void ShareConfigDirectoryOf(CandidatesLab other) => _directory = other._directory;

    // Writes the overlay of the site: the rows of its capabilities, as the text of the property "capabilities".
    internal void Write(string capabilities) =>
        WriteText("{\n\"contract\": \"uicheck-candidates/1\",\n\"capabilities\": {\n" + capabilities + "\n}\n}");

    internal void WriteText(string text) => File.WriteAllText(Overlay, text);

    // Writes the overlay as a file that carries the mark of the byte order: the layer strips the
    // mark before it reads the file, as it does for the file of the sites.
    internal void WriteMarkedText(string text) =>
        File.WriteAllBytes(Overlay, [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(text)]);

    // Takes every right of the file of the overlay away, so the layer cannot read it (Unix only).
    internal void MakeUnreadable()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        File.SetUnixFileMode(Overlay, UnixFileMode.None);
    }

    // Gives the rights of the file of the overlay back to its owner.
    internal void MakeReadable()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        File.SetUnixFileMode(Overlay, UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }

    internal void Remove() => File.Delete(Overlay);

    public async ValueTask InitializeAsync()
    {
        _owned = LabRoot.Claim();
        _directory = _owned;
        Lab = await LabHost.StartAsync(login: true, acuui: true, new LabSite(Layer: new AcuuiLayer(this, TimeProvider.System), Name: SiteName));
    }

    public async ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        await Lab.DisposeAsync();
        LabRoot.Release(_owned);
    }
}
