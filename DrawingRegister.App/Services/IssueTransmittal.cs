using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using DrawingRegister.App.Models;

namespace DrawingRegister.App.Services;

// A transmittal built from what the register saved for one issue, not from the window's filters.
public static class IssueTransmittal
{
    private static readonly Dictionary<string, string> PurposeCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        { "S", "S" }, { "Concept", "S" },
        { "P", "P" }, { "Planning", "P" },
        { "T", "T" }, { "Tender", "T" }, { "Tender Civil", "T" },
        { "C", "C" }, { "Construction", "C" },
        { "A", "A" }, { "Approval", "A" },
        { "I", "I" }, { "Information", "I" },
        { "W", "W" }, { "Warrant", "W" }, { "Warrant Civil", "W" },
    };

    private static readonly string[] PurposeLabels =
    {
        "S - Concept Issue", "P - Planning Issue", "T - Warrant / Tender", "C - Construction Issue",
        "A - Approval", "I - Information", "W - Warrant",
    };

    private static readonly string[] MethodLabels = { "E - Email", "S - SharePoint", "P - Post", "H - Hand" };

    public static string? PurposeCode(string? purpose)
    {
        if (string.IsNullOrWhiteSpace(purpose)) return null;
        var trimmed = purpose.Trim();
        if (PurposeCodes.TryGetValue(trimmed, out var code)) return code;
        // Labels such as "C - Construction Issue" carry their code first.
        var label = PurposeLabels.FirstOrDefault(l => l.Equals(trimmed, StringComparison.OrdinalIgnoreCase));
        return label?[..1];
    }

    public static IReadOnlyList<string> IssueFolders(ProjectManager project, DateTime issueDate) =>
        project.Documents.SelectMany(d => d.RevisionHistory)
            .Where(r => r.Key.Date == issueDate.Date && !string.IsNullOrEmpty(r.Value.FilePath))
            .Select(r => Path.GetDirectoryName(r.Value.FilePath)!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    public static string DistributionText(ProjectManager project, DateTime issueDate, string? folder)
    {
        var ids = IssueDocuments(project, issueDate, folder)
            .SelectMany(d => d.DistributionCompanyIds.TryGetValue(issueDate.Date, out var companyIds) ? companyIds : new List<string>())
            .Distinct()
            .ToList();
        return string.Join(Environment.NewLine, project.DistributionManager.Companies
            .Where(c => ids.Contains(c.Id))
            .GroupBy(c => c.Category)
            .OrderBy(g => g.Key)
            .Select(g => $"{g.Key}: {string.Join(", ", g.Select(c => c.Name))}"));
    }

    public static bool HasTransmittal(string folder, DateTime issueDate, DateTime? madeSince = null) =>
        Directory.Exists(folder) && Directory.GetFiles(folder, "Transmittal_*.pdf").Any(file =>
        {
            // ponytail: a transmittal dated before the issue was made for an earlier date of it.
            var date = Regex.Match(Path.GetFileName(file), @"_(\d{8})");
            return date.Success && string.CompareOrdinal(date.Groups[1].Value, issueDate.ToString("yyyyMMdd")) >= 0
                && (madeSince == null || File.GetLastWriteTime(file) >= madeSince);
        });

    public static RegisterReportResult Create(ProjectManager project, DateTime issueDate, string folder)
    {
        var revisions = IssueDocuments(project, issueDate, folder)
            .SelectMany(d => d.RevisionHistory)
            .Where(r => r.Key.Date == issueDate.Date && InFolder(r.Value.FilePath, folder))
            .Select(r => r.Value)
            .ToList();
        if (revisions.Count == 0)
            throw new InvalidOperationException($"No drawings are recorded in '{Path.GetFileName(folder)}' for {issueDate:dd/MM/yyyy}.");

        var purposeCode = PurposeCode(MostCommon(revisions.Select(r => r.Purpose)));
        var method = MostCommon(revisions.Select(r => r.Method));
        var request = new RegisterReportRequest(
            Mode: RegisterReportMode.Transmittal,
            ReportDate: issueDate.Date,
            ProjectNumber: project.ProjectNumber,
            ProjectName: project.ProjectName,
            Discipline: project.Discipline,
            RegisterNumber: project.RegisterNumber,
            ClientNumber: project.ClientNumber,
            Documents: project.Documents.ToList(),
            SelectedIssueDate: issueDate.Date,
            SelectedSubfolderName: IssueFolders(project, issueDate).Count > 1 ? Path.GetFileName(folder) : null,
            SelectedSubfolderPath: folder,
            DistributionText: DistributionText(project, issueDate, folder),
            PurposeOfIssue: PurposeLabels.FirstOrDefault(l => l[..1] == purposeCode),
            MethodOfIssue: MethodLabels.FirstOrDefault(l => method?.Length > 0 && l[..1].Equals(method[..1], StringComparison.OrdinalIgnoreCase)),
            IssuedBy: MostCommon(revisions.Select(r => r.IssuedBy)),
            Organization: project.Organization);
        var fileName = RegisterReportGenerator.GetSuggestedFileName(request) + ".pdf";
        return RegisterReportGenerator.Generate(request, Path.Combine(folder, fileName));
    }

    private static IEnumerable<DocumentMetadata> IssueDocuments(ProjectManager project, DateTime issueDate, string? folder) =>
        project.Documents.Where(d => d.RevisionHistory.Any(r =>
            r.Key.Date == issueDate.Date && (folder == null || InFolder(r.Value.FilePath, folder))));

    private static bool InFolder(string? filePath, string folder) =>
        !string.IsNullOrEmpty(filePath) &&
        string.Equals(Path.GetDirectoryName(filePath), Path.TrimEndingDirectorySeparator(folder), StringComparison.OrdinalIgnoreCase);

    private static string? MostCommon(IEnumerable<string?> values) =>
        values.Where(v => !string.IsNullOrWhiteSpace(v)).GroupBy(v => v).OrderByDescending(g => g.Count()).FirstOrDefault()?.Key;
}
