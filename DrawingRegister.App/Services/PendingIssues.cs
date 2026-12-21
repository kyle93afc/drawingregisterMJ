using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using DrawingRegister.App.Models;

namespace DrawingRegister.App.Services;

// An issue folder holding drawings the register hasn't read: a new folder, or new files in a scanned one.
public sealed record PendingIssue(string Folder, DateTime Date, IReadOnlyList<string> Files, bool IsNewFolder)
{
    public string Title => IssueTitle(Folder, Date);

    public static string IssueTitle(string folder, DateTime date)
    {
        var name = Regex.Replace(Path.GetFileName(folder), @"^\d{8}[\s_-]*", "");
        return string.IsNullOrWhiteSpace(name) ? $"{date:dd/MM/yyyy}" : $"{date:dd/MM/yyyy} {name}";
    }
}

public static class PendingIssues
{
    // ponytail: polled, not FileSystemWatcher, because watchers miss events on network shares.
    // In a scanned folder only files copied or saved since its last scan count, so drawings removed
    // from the register on purpose, and files a scan refused, are not offered again. An old file moved in (not copied) is missed;
    // Rescan Folder still catches that.
    public static List<PendingIssue> Find(ProjectManager project)
    {
        var basePath = project._currentBasePath;
        var storage = project._currentStorage;
        if (string.IsNullOrWhiteSpace(basePath) || storage == null || !Directory.Exists(basePath))
            return new();

        var scanned = storage.Projects
            .GroupBy(p => p.FolderPath, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Max(p => p.LastModified.ToUniversalTime()), StringComparer.OrdinalIgnoreCase);
        var recorded = new HashSet<string>(
            project.Documents.SelectMany(d => d.RevisionHistory.Values).Select(r => r.FilePath).Where(p => !string.IsNullOrEmpty(p)),
            StringComparer.OrdinalIgnoreCase);

        var pending = new List<PendingIssue>();
        foreach (var folder in Directory.GetDirectories(basePath))
        {
            if (!ProjectManager.TryGetIssueFolderDate(folder, out var date))
                continue;
            var isNew = !scanned.TryGetValue(folder, out var lastScan);
            if (!isNew && Directory.GetLastWriteTimeUtc(folder) <= lastScan)
                continue;
            var files = Directory.GetFiles(folder, "*.pdf", SearchOption.AllDirectories)
                .Where(f => !ProjectManager.IsGeneratedReport(f) && !recorded.Contains(f) &&
                    (isNew || File.GetCreationTimeUtc(f) > lastScan || File.GetLastWriteTimeUtc(f) > lastScan))
                .ToList();
            if (files.Count > 0)
                pending.Add(new PendingIssue(folder, date, files, isNew));
        }
        return pending.OrderBy(p => p.Date).ToList();
    }

    // Reads every pending folder: one scan picks up all new folders, a rescan each changed one.
    public static List<ImportResult> Add(ProjectManager project, IReadOnlyList<PendingIssue> pending)
    {
        var basePath = project._currentBasePath;
        var results = new List<ImportResult>();
        if (pending.Any(p => p.IsNewFolder))
            results.Add(project.ImportDocuments(basePath));
        foreach (var issue in pending.Where(p => !p.IsNewFolder))
            results.Add(project.ImportDocuments(basePath, issue.Folder));
        return results;
    }
}

public enum IssueStep { SetRecipients, CreateTransmittal, Done }

// What is left to do for an issue just added to the register.
public static class IssueProgress
{
    public static IssueStep Next(ProjectManager project, DateTime date, string folder, DateTime addedAt)
    {
        var documents = project.Documents.Where(d => d.RevisionHistory.Any(r => r.Key.Date == date.Date && InFolder(r.Value.FilePath, folder)));
        if (documents.Any(d => !d.DistributionCompanyIds.TryGetValue(date.Date, out var ids) || ids.Count == 0))
            return IssueStep.SetRecipients;
        // ponytail: two minutes' grace for the file server's clock; a transmittal older than the add misses the new drawings.
        return IssueTransmittal.HasTransmittal(folder, date, addedAt.AddMinutes(-2)) ? IssueStep.Done : IssueStep.CreateTransmittal;
    }

    private static bool InFolder(string? path, string folder)
    {
        var directory = Path.GetDirectoryName(path ?? "") ?? "";
        return directory.Equals(folder, StringComparison.OrdinalIgnoreCase) ||
               directory.StartsWith(folder.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
    }
}
