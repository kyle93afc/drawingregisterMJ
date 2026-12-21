using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DrawingRegister.App.Models;

namespace DrawingRegister.App.Services;

// Re-dates an issue by renaming its folders; the scan then moves the issue with its
// details and recipients (see ProjectManager.MergeScannedRevision).
public static class IssueDateChange
{
    public static IReadOnlyList<string> Apply(ProjectManager project, DateTime from, DateTime to, string? folder = null)
    {
        if (from.Date == to.Date)
            return Array.Empty<string>();

        var folders = (folder != null ? new[] { folder } : IssueTransmittal.IssueFolders(project, from))
            .Where(Directory.Exists)
            .ToList();
        if (folders.Count == 0)
            throw new InvalidOperationException($"No issue folder for {from:dd/MM/yyyy} was found. Scan the project and try again.");

        var oldStamp = from.ToString("yyyyMMdd");
        var moves = folders.Select(source =>
        {
            var name = Path.GetFileName(source);
            var at = name.IndexOf(oldStamp, StringComparison.Ordinal);
            if (at < 0)
                throw new InvalidOperationException($"The folder '{name}' does not contain the date {oldStamp}, so it can't be renamed automatically. Rename it in Explorer, then scan.");
            var target = Path.Combine(Path.GetDirectoryName(source)!, name[..at] + to.ToString("yyyyMMdd") + name[(at + oldStamp.Length)..]);
            if (Directory.Exists(target))
                throw new InvalidOperationException($"A folder called '{Path.GetFileName(target)}' already exists. Nothing was renamed.");
            return (source, target);
        }).ToList();

        var done = new List<(string source, string target)>();
        try
        {
            foreach (var move in moves)
            {
                Directory.Move(move.source, move.target);
                done.Add(move);
            }
        }
        catch (IOException ex)
        {
            foreach (var (source, target) in done)
                Directory.Move(target, source);
            throw new InvalidOperationException(
                $"Windows would not rename the folder, usually because a file in it is open. Close any open drawings from it and try again. Nothing was changed.\n\n({ex.Message})", ex);
        }

        project.ImportDocuments(project._currentBasePath);
        return moves.Select(m => m.target).ToList();
    }
}
