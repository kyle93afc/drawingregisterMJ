using System;
using System.Collections.Generic;
using System.Linq;
using DrawingRegister.App.Models;

namespace DrawingRegister.App.Services;

public static class IssueRecipients
{
    // The recipients recorded for this issue; failing that, those of the latest earlier issue that has any,
    // with its date so the user can be told where the ticks came from.
    public static (IReadOnlyList<string> CompanyIds, DateTime? CopiedFrom) Suggest(ProjectManager project, DateTime issueDate)
    {
        var byDate = project.Documents
            .SelectMany(d => d.DistributionCompanyIds)
            .Where(kv => kv.Value.Count > 0)
            .GroupBy(kv => kv.Key.Date)
            .ToDictionary(g => g.Key, g => g.SelectMany(kv => kv.Value).Distinct().ToList());

        if (byDate.TryGetValue(issueDate.Date, out var own))
            return (own, null);
        var earlier = byDate.Keys.Where(d => d < issueDate.Date).OrderByDescending(d => d).FirstOrDefault();
        return earlier == default ? (Array.Empty<string>(), null) : (byDate[earlier], earlier);
    }
}
