using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DrawingRegister.App.Models;

namespace DrawingRegister.App.Services;

public enum RegisterProblemKind
{
    DeadDuplicate,
    MissingFile,
    NoRecipients,
    NoTransmittal
}

public sealed record RegisterProblem(RegisterProblemKind Kind, string Message, DateTime? IssueDate, string Folder)
{
    public bool CanFix => RegisterHealth.CanFix(this);
    public string FixLabel => Kind switch
    {
        RegisterProblemKind.DeadDuplicate => "Remove duplicates",
        RegisterProblemKind.NoTransmittal => "Create transmittal",
        _ => string.Empty
    };
}

// Problems people used to ask for help with, found before they ask.
public static class RegisterHealth
{
    // ponytail: only recent issues are chased for recipients and transmittals; older ones predate the checks.
    private const int RecentDays = 30;

    public static IReadOnlyList<RegisterProblem> Check(ProjectManager project, DateTime today)
    {
        var problems = new List<RegisterProblem>();
        var entries = project.Documents
            .SelectMany(d => d.RevisionHistory.Select(r => (Document: d, r.Key, Revision: r.Value)))
            .Where(e => !string.IsNullOrEmpty(e.Revision.FilePath))
            .ToList();
        var missing = entries.Where(e => !File.Exists(e.Revision.FilePath)).ToList();

        foreach (var group in missing.GroupBy(e => (Folder: Path.GetDirectoryName(e.Revision.FilePath)!, Dead: IsDeadDuplicate(e.Document, e.Key, e.Revision))))
        {
            var name = Path.GetFileName(group.Key.Folder);
            var count = group.Count();
            var date = group.First().Key.Date;
            problems.Add(group.Key.Dead
                ? new RegisterProblem(RegisterProblemKind.DeadDuplicate,
                    $"{date:dd/MM/yyyy}: {Drawings(count)} {(count == 1 ? "is" : "are")} listed twice. The extra {(count == 1 ? "entry points" : "entries point")} at '{name}', which no longer exists (usually a folder renamed in Explorer).",
                    date, group.Key.Folder)
                : new RegisterProblem(RegisterProblemKind.MissingFile,
                    $"{date:dd/MM/yyyy}: {Drawings(count)} can't be found in '{name}'. Put the PDFs back, or rename the folder back, then click Refresh. If the drawings were never issued, use Remove Entry.",
                    date, group.Key.Folder));
        }

        var recentIssues = entries
            .Where(e => e.Key.Date >= today.Date.AddDays(-RecentDays) && File.Exists(e.Revision.FilePath))
            .GroupBy(e => (Date: e.Key.Date, Folder: Path.GetDirectoryName(e.Revision.FilePath)!))
            .OrderByDescending(g => g.Key.Date);
        foreach (var issue in recentIssues)
        {
            var name = Path.GetFileName(issue.Key.Folder);
            if (!issue.Any(e => e.Document.DistributionCompanyIds.TryGetValue(issue.Key.Date, out var ids) && ids.Count > 0))
                problems.Add(new RegisterProblem(RegisterProblemKind.NoRecipients,
                    $"{issue.Key.Date:dd/MM/yyyy} '{name}': no recipients are ticked. Pick this Issue Date, then tick them in Batch Edit.",
                    issue.Key.Date, issue.Key.Folder));
            if (!IssueTransmittal.HasTransmittal(issue.Key.Folder, issue.Key.Date))
                problems.Add(new RegisterProblem(RegisterProblemKind.NoTransmittal,
                    $"{issue.Key.Date:dd/MM/yyyy} '{name}': there is no transmittal for this issue in its folder.",
                    issue.Key.Date, issue.Key.Folder));
        }

        return problems;
    }

    public static bool CanFix(RegisterProblem problem) =>
        problem.Kind is RegisterProblemKind.DeadDuplicate or RegisterProblemKind.NoTransmittal;

    public static void Fix(ProjectManager project, RegisterProblem problem)
    {
        switch (problem.Kind)
        {
            case RegisterProblemKind.DeadDuplicate:
                foreach (var document in project.Documents)
                {
                    var dead = document.RevisionHistory
                        .Where(r => !string.IsNullOrEmpty(r.Value.FilePath) &&
                            string.Equals(Path.GetDirectoryName(r.Value.FilePath), problem.Folder, StringComparison.OrdinalIgnoreCase) &&
                            IsDeadDuplicate(document, r.Key, r.Value))
                        .Select(r => r.Key)
                        .ToList();
                    foreach (var key in dead)
                        document.RevisionHistory.Remove(key);
                    if (dead.Count > 0)
                        document.FilePath = document.RevisionHistory.OrderByDescending(r => r.Key).First().Value.FilePath;
                }
                project.SaveProjectData();
                break;
            case RegisterProblemKind.NoTransmittal:
                IssueTransmittal.Create(project, problem.IssueDate!.Value, problem.Folder);
                break;
            default:
                throw new InvalidOperationException("This problem can't be fixed automatically.");
        }
    }

    // A same-day copy of a revision whose file is gone while its twin's file exists.
    private static bool IsDeadDuplicate(DocumentMetadata document, DateTime key, RevisionInfo revision) =>
        !File.Exists(revision.FilePath) &&
        document.RevisionHistory.Any(other => other.Key != key &&
            other.Key.Date == key.Date &&
            string.Equals(other.Value.Revision, revision.Revision, StringComparison.OrdinalIgnoreCase) &&
            File.Exists(other.Value.FilePath));

    private static string Drawings(int count) => count == 1 ? "1 drawing" : $"{count} drawings";
}
