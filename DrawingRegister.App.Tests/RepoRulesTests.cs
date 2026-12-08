using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace DrawingRegister.App.Tests;

// Repo rules that used to be prose in AGENTS.md. Each failure message says what to do.
public class RepoRulesTests
{
    private static readonly string AppDir = Path.Combine(FindRepoRoot(), "DrawingRegister.App");

    [Fact]
    public void App_references_only_approved_packages()
    {
        string[] approved =
        [
            "CommunityToolkit.Mvvm", "Microsoft.Extensions.DependencyInjection", "Microsoft.Extensions.Hosting",
            "Microsoft.Web.WebView2", "PdfPig", "QuestPDF", "Serilog", "Serilog.Extensions.Logging",
            "Serilog.Sinks.Debug", "Serilog.Sinks.File", "Velopack",
        ];
        var actual = XDocument.Load(Path.Combine(AppDir, "DrawingRegister.App.csproj"))
            .Descendants("PackageReference").Select(p => (string)p.Attribute("Include")!).Order();

        Assert.True(approved.SequenceEqual(actual),
            "Ask the user before adding or removing a NuGet package: every package ships in the ~83 MB " +
            "self-contained installer. PDFs are read with PdfPig and written with QuestPDF. " +
            $"After approval, update this list. Actual: {string.Join(", ", actual)}");
    }

    [Fact]
    public void App_does_not_write_to_the_console()
    {
        var offenders = AppFiles("*.cs").Where(f => File.ReadAllText(f).Contains("Console.Write")).ToList();

        Assert.True(offenders.Count == 0,
            "DrawingRegister.App is a WinExe, so console output is lost. Use Serilog's Log for diagnostics " +
            $"users may need to send, Debug.WriteLine for dev tracing: {string.Join(", ", offenders)}");
    }

    [Fact]
    public void Windows_match_their_file_and_end_in_Dialog_or_Window()
    {
        var bad = AppFiles("*.xaml")
            .Select(f => (File: Path.GetFileNameWithoutExtension(f), Xaml: File.ReadAllText(f)))
            .Where(x => Regex.IsMatch(x.Xaml, @"^\s*(<\?xml[^>]*>\s*)?<Window\b"))
            .Where(x => Regex.Match(x.Xaml, @"x:Class=""[\w.]*\.(\w+)""").Groups[1].Value != x.File
                        || !(x.File.EndsWith("Dialog") || x.File.EndsWith("Window")))
            .Select(x => x.File).ToList();

        Assert.True(bad.Count == 0,
            "Name each Window file after its x:Class; modal dialogs end in Dialog, other windows in Window: " +
            string.Join(", ", bad));
    }

    [Fact]
    public void Gitignore_does_not_hide_new_source_files()
    {
        var git = new ProcessStartInfo("git") { WorkingDirectory = FindRepoRoot(), RedirectStandardOutput = true };
        foreach (var arg in new[] { "check-ignore", "--no-index", "-v", "DrawingRegister.App/Models/New.cs",
                     "DrawingRegister.App/NewDialog.xaml", "DrawingRegister.App.Tests/NewTests.cs", "tools/release/New.ps1" })
            git.ArgumentList.Add(arg);
        using var process = Process.Start(git)!;
        var hidden = process.StandardOutput.ReadToEnd();
        process.WaitForExit();

        Assert.True(process.ExitCode == 1,
            $"git check-ignore exited {process.ExitCode} (1 means nothing is hidden; 128 means this is not a git checkout). " +
            $"A .gitignore rule that hides new source files keeps them out of commits; narrow it or add a !negation:\n{hidden}");
    }

    private static IEnumerable<string> AppFiles(string pattern) =>
        Directory.EnumerateFiles(AppDir, pattern, SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                        && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"));

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "drawingregisterMJ.sln")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("drawingregisterMJ.sln not found above the test output.");
    }
}
