using System.Text.RegularExpressions;

namespace DrawingRegister.App.Tests;

// The user guide, START HERE page and tutorial videos live outside the repo, so nothing else
// notices when a release changes what users see. Patch releases pass; a new minor/major fails
// until someone has checked the docs and bumped docs/user-guide/documented-version.txt.
public class UserGuideVersionTests
{
    [Fact]
    public void UserGuideDocumentsCurrentMinorVersion()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "drawingregisterMJ.sln")))
            root = root.Parent;
        Assert.NotNull(root);

        var csproj = File.ReadAllText(Path.Combine(root!.FullName, "DrawingRegister.App", "DrawingRegister.App.csproj"));
        var appVersion = Regex.Match(csproj, @"<Version>(\d+\.\d+)\.").Groups[1].Value;
        var documented = File.ReadAllText(Path.Combine(root.FullName, "docs", "user-guide", "documented-version.txt")).Trim();

        Assert.True(appVersion == documented,
            $"App is v{appVersion}.x but the user guide documents v{documented}. " +
            "If this release changes anything users see, update the Word user guide (docs/user-guide), " +
            "the START HERE page and any affected tutorial videos, then set documented-version.txt to " +
            $"{appVersion}. If nothing user-facing changed, just bump the file.");
    }
}
