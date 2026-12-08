using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using DrawingRegister.App.Models;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Writer;

namespace DrawingRegister.App.Tests.Models;

/// <summary>
/// End-to-end integration tests for the DocReg branch of
/// <see cref="ProjectManager.ImportDocuments"/>.
///
/// Exercises the real import pipeline against a temp folder that mimics a
/// warrant-issue batch: one standard drawing and one DocReg file. Confirms
/// the DocReg branch is wired up, project-mismatch enforcement works, and
/// normal drawings still import alongside DocRegs.
/// </summary>
public sealed class ProjectManagerDocRegImportTests : IDisposable
{
    private readonly string _basePath;

    public ProjectManagerDocRegImportTests()
    {
        _basePath = Path.Combine(Path.GetTempPath(), $"dr-docreg-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_basePath);
    }

    public void Dispose()
    {
        if (Directory.Exists(_basePath))
        {
            try { Directory.Delete(_basePath, recursive: true); }
            catch { /* best-effort cleanup */ }
        }
    }

    [Fact]
    public void ImportDocuments_registers_DocReg_file_as_DOCREG_type()
    {
        PrimeProjectInfo("124379");
        var dateFolder = Path.Combine(_basePath, "20260424-WARRANT ISSUE - STRUCTURAL");
        Directory.CreateDirectory(dateFolder);

        WriteMinimalA4Pdf(Path.Combine(dateFolder, "124379-M+J-V1-XX-DR-S-16-01-T01-FOUNDATION PLAN.pdf"));
        WriteMinimalA4Pdf(Path.Combine(dateFolder, "DocReg-124379-20260422.pdf"));

        var pm = new ProjectManager();
        var result = pm.ImportDocuments(_basePath);

        Assert.Equal(2, result.SuccessfullyParsed);
        Assert.Empty(result.SkippedFiles);

        var docReg = pm.Documents.SingleOrDefault(d => d.DocumentType == "DOCREG");
        Assert.NotNull(docReg);
        Assert.Equal("DocReg-124379-20260422", docReg!.DocumentNumber);
        Assert.Equal("Document Register", docReg.Description);
        Assert.Equal("-", docReg.RevisionHistory.Values.Single().Revision);
        Assert.Equal(string.Empty, docReg.Discipline);
        Assert.Equal(string.Empty, docReg.Package);
        Assert.Equal(
            new DateTime(2026, 4, 24),
            docReg.RevisionHistory.Keys.Single().Date);
        Assert.EndsWith("DocReg-124379-20260422.pdf", docReg.FilePath);
    }

    [Fact]
    public void ImportDocuments_skips_DocReg_with_project_mismatch()
    {
        PrimeProjectInfo("124379");
        var dateFolder = Path.Combine(_basePath, "20260424-WARRANT ISSUE - STRUCTURAL");
        Directory.CreateDirectory(dateFolder);

        WriteMinimalA4Pdf(Path.Combine(dateFolder, "124379-M+J-V1-XX-DR-S-16-01-T01-FOUNDATION PLAN.pdf"));
        WriteMinimalA4Pdf(Path.Combine(dateFolder, "DocReg-999999-20260422.pdf"));

        var pm = new ProjectManager();
        var result = pm.ImportDocuments(_basePath);

        Assert.Equal(1, result.SuccessfullyParsed);
        var skipped = Assert.Single(result.SkippedFiles);
        Assert.Contains("Project number mismatch", skipped.Reason);
        Assert.Contains("999999", skipped.Reason);
        Assert.DoesNotContain(pm.Documents, d => d.DocumentType == "DOCREG");
    }

    [Fact]
    public void ImportDocuments_accepts_case_variant_DOCREG_filename()
    {
        PrimeProjectInfo("124379");
        var dateFolder = Path.Combine(_basePath, "20260424-WARRANT ISSUE - STRUCTURAL");
        Directory.CreateDirectory(dateFolder);

        WriteMinimalA4Pdf(Path.Combine(dateFolder, "DOCREG-124379-20260422.pdf"));

        var pm = new ProjectManager();
        var result = pm.ImportDocuments(_basePath);

        Assert.Equal(1, result.SuccessfullyParsed);
        Assert.Single(pm.Documents);
        Assert.Equal("DOCREG", pm.Documents[0].DocumentType);
        Assert.Equal("DOCREG-124379-20260422", pm.Documents[0].DocumentNumber);
    }

    // A recorded Client No. must not switch the SER exception off (5 of 12 agent runs broke this).
    [Theory]
    [InlineData("")]
    [InlineData("190540")]
    public void ImportDocuments_accepts_mixed_project_numbers_in_SER_issue_folder(string clientNumber)
    {
        PrimeProjectInfo("124400", clientNumber);
        var dateFolder = Path.Combine(_basePath, "20260512-SER_DOC_REG");
        Directory.CreateDirectory(dateFolder);

        WriteMinimalA4Pdf(Path.Combine(dateFolder, "124400-M+J-V1-XX-DR-C-95-01-C01-SURFACING.pdf"));
        WriteMinimalA4Pdf(Path.Combine(dateFolder, "16264-M+J-S1-XX-DR-A-00-02-C01-EXISTING SITE PLAN.pdf"));

        var pm = new ProjectManager();
        var result = pm.ImportDocuments(_basePath);

        Assert.Equal(2, result.SuccessfullyParsed);
        Assert.Empty(result.SkippedFiles);
        Assert.Contains(pm.Documents, d =>
            d.DocumentNumber == "124400-M+J-V1-XX-DR-C-95-01" &&
            d.ProjectNumber == "124400");
        Assert.Contains(pm.Documents, d =>
            d.DocumentNumber == "16264-M+J-S1-XX-DR-A-00-02" &&
            d.ProjectNumber == "16264");
    }

    [Fact]
    public void ImportDocuments_skips_mixed_project_numbers_outside_SER_issue_folder()
    {
        PrimeProjectInfo("124400");
        var dateFolder = Path.Combine(_basePath, "20260512-STRUCTURAL ISSUE");
        Directory.CreateDirectory(dateFolder);

        WriteMinimalA4Pdf(Path.Combine(dateFolder, "124400-M+J-V1-XX-DR-C-95-01-C01-SURFACING.pdf"));
        WriteMinimalA4Pdf(Path.Combine(dateFolder, "16264-M+J-S1-XX-DR-A-00-02-C01-EXISTING SITE PLAN.pdf"));

        var pm = new ProjectManager();
        var result = pm.ImportDocuments(_basePath);

        Assert.Equal(1, result.SuccessfullyParsed);
        var skipped = Assert.Single(result.SkippedFiles);
        Assert.Contains("Project number mismatch", skipped.Reason);
        Assert.Contains("16264", skipped.Reason);
        Assert.DoesNotContain(pm.Documents, d => d.DocumentNumber.StartsWith("16264-", StringComparison.Ordinal));
    }

    [Fact]
    public void ImportDocuments_accepts_client_numbered_drawings_when_client_number_is_set()
    {
        PrimeProjectInfo("125061", clientNumber: "190540");
        var dateFolder = Path.Combine(_basePath, "20261103-UPDATED DRAWINGS");
        Directory.CreateDirectory(dateFolder);

        WriteMinimalA4Pdf(Path.Combine(dateFolder, "125061-M+J-S1-XX-DR-A-00-03-T01_SITE LOCATION PLAN.pdf"));
        WriteMinimalA4Pdf(Path.Combine(dateFolder, "190540-M+J-FWM-XXX-DRG-EAR-000001-P01_SITE LOCATION PLAN.pdf"));
        WriteMinimalA4Pdf(Path.Combine(dateFolder, "190540-M+J-FWM-000-DRG-EAR-000004-P01.01_PROPOSED MDU BUILDING FLOOR PLAN.pdf"));
        WriteMinimalA4Pdf(Path.Combine(dateFolder, "190540-M+J-FWM-XXX-DRG-EAR-000010-P01-PROPOSED MDU BUILDING DOOR & WINDOW DETAILS.pdf"));

        var pm = new ProjectManager();
        var result = pm.ImportDocuments(_basePath);

        Assert.Empty(result.SkippedFiles);
        Assert.Equal(4, result.SuccessfullyParsed);
        var floorPlan = Assert.Single(pm.Documents, d => d.DocumentNumber == "190540-M+J-FWM-000-DRG-EAR-000004");
        Assert.Equal("P01.01", floorPlan.RevisionHistory.Values.Single().Revision);
        Assert.Equal("PROPOSED MDU BUILDING FLOOR PLAN", floorPlan.Description);
        Assert.Equal("DRG", floorPlan.DocumentType);
        Assert.Equal(string.Empty, floorPlan.Package);
        var details = Assert.Single(pm.Documents, d => d.DocumentNumber == "190540-M+J-FWM-XXX-DRG-EAR-000010");
        Assert.Equal("P01", details.RevisionHistory.Values.Single().Revision);
        Assert.Equal("PROPOSED MDU BUILDING DOOR & WINDOW DETAILS", details.Description);
    }

    [Fact]
    public void ImportDocuments_asks_once_and_saves_client_number_when_user_confirms()
    {
        PrimeProjectInfo("125061", clientNumber: "-");
        var dateFolder = Path.Combine(_basePath, "20261103-UPDATED DRAWINGS");
        Directory.CreateDirectory(dateFolder);

        WriteMinimalA4Pdf(Path.Combine(dateFolder, "125061-M+J-S1-XX-DR-A-00-03-T01_SITE LOCATION PLAN.pdf"));
        WriteMinimalA4Pdf(Path.Combine(dateFolder, "190540-M+J-FWM-XXX-DRG-EAR-000001-P01_SITE LOCATION PLAN.pdf"));
        WriteMinimalA4Pdf(Path.Combine(dateFolder, "190540-M+J-FWM-XXX-DRG-EAR-000002-P01_EXISTING SITE LAYOUT PLAN.pdf"));
        WriteMinimalA4Pdf(Path.Combine(dateFolder, "Transmittal_125061-M+J-00-XX-RE-A-00-01_20261103.pdf"));

        var asked = new List<string>();
        var pm = new ProjectManager { ConfirmClientProjectNumber = found => { asked.Add(found); return true; } };
        var result = pm.ImportDocuments(_basePath);

        Assert.Equal(new[] { "190540" }, asked);
        Assert.Empty(result.SkippedFiles);
        Assert.Equal(3, result.TotalPdfFiles);
        Assert.Equal(3, result.SuccessfullyParsed);
        Assert.Equal("190540", ProjectInfo.Load(_basePath).ClientNumber);
    }

    [Fact]
    public void ImportDocuments_asks_once_and_skips_client_numbered_drawings_when_user_declines()
    {
        PrimeProjectInfo("125061");
        var dateFolder = Path.Combine(_basePath, "20261103-UPDATED DRAWINGS");
        Directory.CreateDirectory(dateFolder);

        WriteMinimalA4Pdf(Path.Combine(dateFolder, "125061-M+J-S1-XX-DR-A-00-03-T01_SITE LOCATION PLAN.pdf"));
        WriteMinimalA4Pdf(Path.Combine(dateFolder, "190540-M+J-FWM-XXX-DRG-EAR-000001-P01_SITE LOCATION PLAN.pdf"));
        WriteMinimalA4Pdf(Path.Combine(dateFolder, "190540-M+J-FWM-XXX-DRG-EAR-000002-P01_EXISTING SITE LAYOUT PLAN.pdf"));

        var askCount = 0;
        var pm = new ProjectManager { ConfirmClientProjectNumber = _ => { askCount++; return false; } };
        var result = pm.ImportDocuments(_basePath);

        Assert.Equal(1, askCount);
        Assert.Equal(2, result.SkippedFiles.Count);
        Assert.Equal(string.Empty, ProjectInfo.Load(_basePath).ClientNumber);
    }

    [Fact]
    public void ImportDocuments_does_not_ask_when_client_number_is_already_set()
    {
        PrimeProjectInfo("125061", clientNumber: "190540");
        var dateFolder = Path.Combine(_basePath, "20261103-UPDATED DRAWINGS");
        Directory.CreateDirectory(dateFolder);

        WriteMinimalA4Pdf(Path.Combine(dateFolder, "125061-M+J-S1-XX-DR-A-00-03-T01_SITE LOCATION PLAN.pdf"));
        WriteMinimalA4Pdf(Path.Combine(dateFolder, "999999-M+J-FWM-XXX-DRG-EAR-000001-P01_WRONG JOB.pdf"));

        var pm = new ProjectManager { ConfirmClientProjectNumber = _ => throw new InvalidOperationException("should not ask") };
        var result = pm.ImportDocuments(_basePath);

        var skipped = Assert.Single(result.SkippedFiles);
        Assert.Contains("999999", skipped.Reason);
    }

    [Fact]
    public void ImportDocuments_finds_pdfs_in_nested_subfolders_and_assigns_date_from_containing_date_folder()
    {
        PrimeProjectInfo("124379");
        var dateFolder = Path.Combine(_basePath, "20260424-WARRANT ISSUE");
        var nestedFolder = Path.Combine(dateFolder, "Drawings", "Structural");
        Directory.CreateDirectory(nestedFolder);

        WriteMinimalA4Pdf(Path.Combine(nestedFolder, "124379-M+J-V1-XX-DR-S-16-01-T01-FOUNDATION PLAN.pdf"));

        var pm = new ProjectManager();
        var result = pm.ImportDocuments(_basePath);

        Assert.Equal(1, result.SuccessfullyParsed);
        Assert.Empty(result.SkippedFiles);

        var doc = Assert.Single(pm.Documents);
        Assert.Equal("124379-M+J-V1-XX-DR-S-16-01", doc.DocumentNumber);
        var revisionEntry = Assert.Single(doc.RevisionHistory);
        Assert.Equal(new DateTime(2026, 4, 24).Date, revisionEntry.Key.Date);
    }

    [Fact]
    public void ImportDocuments_when_date_folders_have_no_pdfs_returns_empty_result_without_throwing()
    {
        PrimeProjectInfo("124379");
        var dateFolder = Path.Combine(_basePath, "20260424-EMPTY ISSUE");
        Directory.CreateDirectory(dateFolder);

        var pm = new ProjectManager();
        var result = pm.ImportDocuments(_basePath);

        Assert.Equal(0, result.TotalPdfFiles);
        Assert.Equal(0, result.SuccessfullyParsed);
        Assert.Empty(pm.Documents);
    }

    /// <summary>
    /// <see cref="ProjectManager.ImportDocuments"/> reloads <see cref="ProjectInfo"/>
    /// from disk at the start of a full scan and overwrites <see cref="ProjectManager.ProjectNumber"/>
    /// with the loaded value. To exercise the project-number-sensitive DocReg branch,
    /// we need to write a matching project_info.json before the scan.
    /// </summary>
    private void PrimeProjectInfo(string projectNumber, string clientNumber = "")
    {
        var info = new ProjectInfo { ProjectNumber = projectNumber, ClientNumber = clientNumber };
        info.Save(_basePath);
    }

    private static void WriteMinimalA4Pdf(string path)
    {
        // PdfPig 0.1.13: AddPage(PageSize, bool isPortrait)
        var builder = new PdfDocumentBuilder();
        builder.AddPage(PageSize.A4, true);
        File.WriteAllBytes(path, builder.Build());
    }
}
