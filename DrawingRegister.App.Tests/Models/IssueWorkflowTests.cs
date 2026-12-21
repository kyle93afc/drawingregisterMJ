using System;
using System.IO;
using System.Linq;
using DrawingRegister.App.Models;
using DrawingRegister.App.Services;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Writer;

namespace DrawingRegister.App.Tests.Models;

// End to end over real folders and PDFs: the jobs people used to ask Kyle to do by hand.
// Each test leaves the transmittal it produced in e2e-artifacts/ next to the test binaries.
public sealed class IssueWorkflowTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"drawing-register-issue-{Guid.NewGuid():N}");
    private const string Plan = "124379-M+J-V1-XX-DR-S-16-01-C01-FOUNDATION PLAN.pdf";
    private const string Section = "124379-M+J-V1-XX-DR-S-16-02-C01-SECTION.pdf";
    private static readonly DateTime Issued = new(2026, 4, 24);
    private static readonly DateTime Corrected = new(2026, 4, 27);
    private static readonly DateTime Today = new(2026, 4, 28);

    [Fact]
    public void Changing_an_issue_date_moves_the_issue_and_flags_its_stale_transmittal()
    {
        var project = Path.Combine(_root, "project");
        var manager = IssuedProject(project, "20260424-CONSTRUCTION ISSUE");
        var original = Path.Combine(project, "20260424-CONSTRUCTION ISSUE");

        var issueTransmittal = Assert.Single(RegisterHealth.Check(manager, Today), p => p.Kind == RegisterProblemKind.NoTransmittal);
        RegisterHealth.Fix(manager, issueTransmittal);
        Assert.DoesNotContain(RegisterHealth.Check(manager, Today), p => p.Kind == RegisterProblemKind.NoTransmittal);

        IssueDateChange.Apply(manager, Issued, Corrected);

        var renamed = Path.Combine(project, "20260427-CONSTRUCTION ISSUE");
        Assert.False(Directory.Exists(original));
        Assert.True(Directory.Exists(renamed));
        Assert.Equal(new[] { Corrected }, manager.IssueDates);
        foreach (var document in manager.Documents)
        {
            var issue = Assert.Single(document.RevisionHistory);
            Assert.Equal(Corrected, issue.Key.Date);
            Assert.Equal(renamed, Path.GetDirectoryName(issue.Value.FilePath));
            Assert.Equal(("C", "E", "QA"), (issue.Value.Purpose, issue.Value.Method, issue.Value.IssuedBy));
            Assert.Equal(Corrected, Assert.Single(document.DistributionCompanyIds).Key);
        }

        // The transmittal made for the 24th is now stale, so the check asks for a new one.
        var stale = Assert.Single(RegisterHealth.Check(manager, Today), p => p.Kind == RegisterProblemKind.NoTransmittal);
        Assert.Equal(Corrected, stale.IssueDate);
        RegisterHealth.Fix(manager, stale);

        var transmittal = Assert.Single(Directory.GetFiles(renamed, "Transmittal_*_20260427.pdf"));
        var text = PdfText(transmittal);
        Assert.Contains("DATE OF ISSUE: 27/04/2026", text);
        Assert.Contains("C - CONSTRUCTION ISSUE", text);
        Assert.Contains("E - EMAIL", text);
        Assert.Contains("QA", text);
        Assert.Contains("CONTRACTOR: MACKENZIE CONSTRUCTION", text);
        Assert.Contains("124379-M+J-V1-XX-DR-S-16-01", text);
        Assert.Contains("124379-M+J-V1-XX-DR-S-16-02", text);
        Assert.Empty(RegisterHealth.Check(manager, Today));
        SaveArtifact(transmittal, "transmittal-after-date-change.pdf");

        // Reopening must not read the transmittals back in as drawings.
        var reopened = new ProjectManager();
        reopened.ImportDocuments(project);
        Assert.Equal(2, reopened.Documents.Count);
        Assert.Equal(new[] { Corrected }, reopened.IssueDates);
    }

    [Fact]
    public void Changing_an_issue_date_refuses_to_overwrite_an_existing_folder()
    {
        var project = Path.Combine(_root, "project");
        var manager = IssuedProject(project, "20260424-CONSTRUCTION ISSUE");
        Directory.CreateDirectory(Path.Combine(project, "20260427-CONSTRUCTION ISSUE"));

        var error = Assert.Throws<InvalidOperationException>(() => IssueDateChange.Apply(manager, Issued, Corrected));

        Assert.Contains("20260427-CONSTRUCTION ISSUE", error.Message);
        Assert.True(Directory.Exists(Path.Combine(project, "20260424-CONSTRUCTION ISSUE")));
        Assert.Equal(new[] { Issued }, manager.IssueDates);
    }

    [Fact]
    public void Health_check_fixes_dead_duplicates_and_explains_what_it_cannot_fix()
    {
        var project = Path.Combine(_root, "project");
        CreateProject(project);
        var typo = CreateDrawing(project, "20260424-ONSTRUCTION ISSUE", Plan);
        var good = CreateDrawing(project, "20260424-CONSTRUCTION ISSUE", Plan);
        var lost = CreateDrawing(project, "20260410-INFORMATION", Section);
        CreateDrawing(project, "20260101-OLD ISSUE", Section.Replace("C01", "P01"));
        var manager = new ProjectManager();
        manager.ImportDocuments(project);
        // Typo folders were renamed by hand before scans followed renames; the old entry remains.
        Directory.Delete(Path.GetDirectoryName(typo)!, recursive: true);
        File.Delete(lost);

        var problems = RegisterHealth.Check(manager, Today);

        var duplicate = Assert.Single(problems, p => p.Kind == RegisterProblemKind.DeadDuplicate);
        Assert.Contains("20260424-ONSTRUCTION ISSUE", duplicate.Message);
        Assert.True(RegisterHealth.CanFix(duplicate));
        var missing = Assert.Single(problems, p => p.Kind == RegisterProblemKind.MissingFile);
        Assert.False(RegisterHealth.CanFix(missing));
        Assert.Contains(problems, p => p.Kind == RegisterProblemKind.NoRecipients && p.IssueDate == Issued);
        Assert.DoesNotContain(problems, p => p.IssueDate == new DateTime(2026, 1, 1));

        RegisterHealth.Fix(manager, duplicate);

        var reopened = new ProjectManager();
        reopened.ImportDocuments(project);
        var plan = Assert.Single(reopened.Documents, d => d.DocumentNumber.EndsWith("16-01", StringComparison.Ordinal));
        Assert.Equal(good, Assert.Single(plan.RevisionHistory).Value.FilePath);
        Assert.DoesNotContain(RegisterHealth.Check(reopened, Today), p => p.Kind == RegisterProblemKind.DeadDuplicate);
        Assert.All(ProjectStorage.Load(Path.Combine(project, "project_data.json")).Projects,
            p => Assert.True(Directory.Exists(p.FolderPath), $"stale folder {p.FolderPath} still offered by Rescan Folder"));
    }

    private ProjectManager IssuedProject(string project, string issueFolder)
    {
        CreateProject(project);
        CreateDrawing(project, issueFolder, Plan);
        CreateDrawing(project, issueFolder, Section);
        var manager = new ProjectManager();
        manager.ImportDocuments(project);
        var contractor = new DistributionCompany { Name = "MACKENZIE CONSTRUCTION", Category = "Contractor" };
        manager.DistributionManager.AddCompany(contractor);
        foreach (var document in manager.Documents)
        {
            var issue = Assert.Single(document.RevisionHistory);
            (issue.Value.Purpose, issue.Value.Method, issue.Value.IssuedBy) = ("C", "E", "QA");
            document.SetCompanyDistributions(new() { contractor.Id }, issue.Key);
        }
        manager.SaveProjectData();
        return manager;
    }

    private static string PdfText(string path)
    {
        using var pdf = PdfDocument.Open(path);
        return string.Join("\n", pdf.GetPages().Select(page => string.Join(" ", page.GetWords().Select(w => w.Text))));
    }

    private static void SaveArtifact(string path, string name)
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "e2e-artifacts");
        Directory.CreateDirectory(folder);
        File.Copy(path, Path.Combine(folder, name), overwrite: true);
    }

    private static void CreateProject(string path)
    {
        Directory.CreateDirectory(path);
        new ProjectInfo { ProjectNumber = "124379", OrganizationId = "MJ" }.Save(path);
    }

    private static string CreateDrawing(string project, string issue, string name)
    {
        var folder = Path.Combine(project, issue);
        Directory.CreateDirectory(folder);
        var builder = new PdfDocumentBuilder();
        builder.AddPage(PageSize.A4, true);
        var path = Path.Combine(folder, name);
        File.WriteAllBytes(path, builder.Build());
        return path;
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }
}
