using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DrawingRegister.App;
using DrawingRegister.App.Models;
using DrawingRegister.App.Services;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Writer;

// Drives the real main window and dialogs against a fictional demo project (19990).
// Windows are placed off-screen and never activated, so it can run while you work.
// Prints PASS/FAIL per check, exits with the failure count, and leaves screenshots
// (also used by the user guide) plus the transmittals it made in the output folder.
//   dotnet run --project tools/UiE2E -- [outputFolder]
public static class UiE2E
{
    private const string Plan = "19990-M+J-V1-XX-DR-S-20-01-{0}-FOUNDATION PLAN.pdf";
    private const string Section = "19990-M+J-V1-XX-DR-S-20-02-{0}-SECTIONS.pdf";
    private const string Detail = "19990-M+J-V1-XX-DR-S-20-03-{0}-CONNECTION DETAILS.pdf";
    private static string _out = "";
    private static int _failures;

    [STAThread]
    public static int Main(string[] args)
    {
        _out = Path.GetFullPath(args.Length > 0 ? args[0] : "ui-e2e-output");
        Directory.CreateDirectory(_out);
        var project = Path.Combine(Path.GetTempPath(), $"drawing-register-ui-e2e-{Guid.NewGuid():N}", "01 - PDF");
        try
        {
            Run(project);
        }
        catch (Exception ex)
        {
            Check(false, "unexpected error: " + ex);
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(project)!, recursive: true);
        }
        Console.WriteLine(_failures == 0 ? $"UI E2E: ALL CHECKS PASSED ({_out})" : $"UI E2E: {_failures} CHECK(S) FAILED");
        return _failures;
    }

    private static void Run(string project)
    {
        var today = DateTime.Today;
        var (old, typo, recent, moved) = (today.AddDays(-40), today.AddDays(-12), today.AddDays(-3), today.AddDays(-2));
        var (oldDir, typoDir, goodDir, recentDir) = (Folder(old, "PLANNING ISSUE"), Folder(typo, "ONSTRUCTION ISSUE"),
            Folder(typo, "CONSTRUCTION ISSUE"), Folder(recent, "CONSTRUCTION ISSUE SECTIONS"));
        Directory.CreateDirectory(project);
        new ProjectInfo { ProjectNumber = "19990", ProjectName = "Demo Project", Discipline = "Structural", OrganizationId = "MJ" }.Save(project);
        Drawing(project, oldDir, Plan, "P01"); Drawing(project, oldDir, Section, "P01");
        Drawing(project, typoDir, Plan, "C01"); Drawing(project, goodDir, Plan, "C01");
        Drawing(project, recentDir, Section, "C01"); Drawing(project, recentDir, Detail, "C01");

        var app = new App();
        app.InitializeComponent();
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var window = new MainWindow();
        OffScreen(window, 1500, 860);
        window.Show();
        Pump(800);

        // Set up the demo the way a user would have: issue details, recipients and a transmittal
        // for the recent issue; the typo folder renamed in Explorer after it was scanned.
        var pm = (ProjectManager)typeof(MainWindow).GetField("_project", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window)!;
        pm.ImportDocuments(project);
        var contractor = new DistributionCompany { Name = "DEMO CONTRACTOR LTD", Category = "Contractor" };
        pm.DistributionManager.AddCompany(contractor);
        pm.DistributionManager.AddCompany(new DistributionCompany { Name = "DEMO COUNCIL", Category = "Council" });
        foreach (var document in pm.Documents)
        foreach (var issue in document.RevisionHistory.Where(r => r.Key.Date == recent))
        {
            (issue.Value.Purpose, issue.Value.Method, issue.Value.IssuedBy) = ("C", "E", "KG");
            document.SetCompanyDistributions(new() { contractor.Id }, issue.Key);
        }
        pm.SaveProjectData();
        IssueTransmittal.Create(pm, recent, Path.Combine(project, recentDir));
        Directory.Delete(Path.Combine(project, typoDir), recursive: true);
        Refresh(window);

        var bannerText = Text(window, "HealthBannerText");
        Check(((Border)window.FindName("HealthBanner")).Visibility == Visibility.Visible && bannerText.Contains("3 register problems"),
            "banner shows the three problems: " + bannerText);
        var modes = ((ComboBox)window.FindName("ReportModeCombo")).Items.OfType<ComboBoxItem>().Select(i => i.Content.ToString()).ToArray();
        Check(modes.SequenceEqual(new[] { "Transmittal", "Register", "DocReg" }), "Report box offers " + string.Join(", ", modes));
        var changeDate = (Button)window.FindName("ChangeIssueDateButton");
        Check(!changeDate.IsEnabled, "Change date... is disabled with All Dates");
        ((ComboBox)window.FindName("ReportModeCombo")).SelectedIndex = 1;
        Check(Invoke(window, "GetSelectedPdfReportMode")?.ToString() == "Register", "Register can be chosen as the report");
        ((ComboBox)window.FindName("ReportModeCombo")).SelectedIndex = 0;
        Render(window, "main-window-problems-banner.jpg");
        Render(window, "banner.jpg", cropHeight: 215);

        SelectDate(window, recent);
        Check(changeDate.IsEnabled, "Change date... is enabled once an issue is picked");
        var purpose = ((ComboBoxItem)((ComboBox)window.FindName("PurposeOfIssueFilter")).SelectedItem).Content?.ToString();
        Check(purpose == "C - Construction Issue", "the issue's saved purpose is shown: " + purpose);

        var health = new RegisterHealthDialog(pm);
        OffScreen(health, 640, 420);
        health.Show();
        Pump(500);
        Check(Descendants<TextBlock>(health).Count(t => t.Text.Contains(typo.ToString("dd/MM/yyyy"))) == 3,
            "Review and fix lists the duplicate, missing recipients and missing transmittal");
        Render(health, "problems.jpg");
        Click(Descendants<Button>(health).Single(b => b.IsVisible && b.Content?.ToString() == "Remove duplicates"));
        Check(Text(health, "StatusText").StartsWith("Duplicates removed"), "duplicates removed: " + Text(health, "StatusText"));
        Click(Descendants<Button>(health).Single(b => b.IsVisible && b.Content?.ToString() == "Create transmittal"));
        Check(Directory.GetFiles(Path.Combine(project, goodDir), $"Transmittal_*_{typo:yyyyMMdd}.pdf").Length == 1,
            "Create transmittal saved it in the issue folder");
        var remaining = Descendants<TextBlock>(health).Where(t => t.Text.Contains(typo.ToString("dd/MM/yyyy"))).Select(t => t.Text).ToList();
        Check(remaining.Count == 1 && remaining[0].Contains("no recipients"), "only the recipients problem is left, with what to do");
        health.Close();
        var plan = pm.Documents.Single(d => d.DocumentNumber.EndsWith("20-01"));
        Check(plan.RevisionHistory.Count(r => r.Key.Date == typo) == 1, "the plan is listed once for its construction issue");

        var folders = IssueTransmittal.IssueFolders(pm, recent);
        var dialog = new ChangeIssueDateDialog(recent, folders);
        OffScreen(dialog, 520, 360);
        dialog.Show();
        Pump(300);
        ((DatePicker)dialog.FindName("NewDatePicker")).SelectedDate = moved;
        Pump(300);
        var preview = Text(dialog, "PreviewText");
        Check(preview.Contains($"→  {Folder(moved, "CONSTRUCTION ISSUE SECTIONS")}"), "rename preview: " + preview.Replace(Environment.NewLine, " | "));
        Check(((Button)dialog.FindName("ChangeButton")).IsEnabled, "Change date is enabled for a new date");
        Render(dialog, "change-date.jpg");
        dialog.Close();

        // The dialog's OK runs this; the main window then refreshes as below.
        IssueDateChange.Apply(pm, recent, moved);
        Refresh(window);
        SelectDate(window, moved);
        var movedIssues = pm.Documents.SelectMany(d => d.RevisionHistory.Select(r => (Document: d, r.Key, r.Value)))
            .Where(e => e.Value.FilePath.Contains("CONSTRUCTION ISSUE SECTIONS")).ToList();
        Check(movedIssues.Count == 2 && movedIssues.All(e => e.Key.Date == moved && e.Value.Purpose == "C" && e.Value.IssuedBy == "KG" &&
                e.Document.DistributionCompanyIds.ContainsKey(moved)),
            "the issue moved with its purpose, issued-by and recipients");
        Check(RegisterHealth.Check(pm, today).Any(p => p.Kind == RegisterProblemKind.NoTransmittal && p.IssueDate == moved),
            "the old-dated transmittal is flagged as stale");
        Render(window, "main-window-after-date-change.jpg");

        var stale = RegisterHealth.Check(pm, today).Single(p => p.Kind == RegisterProblemKind.NoTransmittal && p.IssueDate == moved);
        RegisterHealth.Fix(pm, stale);
        var transmittal = Directory.GetFiles(stale.Folder, $"Transmittal_*_{moved:yyyyMMdd}.pdf").SingleOrDefault();
        Check(transmittal != null, "a new transmittal was made for the new date");
        if (transmittal != null)
        {
            var text = PdfText(transmittal);
            Check(text.Contains($"DATE OF ISSUE: {moved:dd/MM/yyyy}") && text.Contains("C - CONSTRUCTION ISSUE") &&
                  text.Contains("CONTRACTOR: DEMO CONTRACTOR LTD") && text.Contains("19990-M+J-V1-XX-DR-S-20-02") &&
                  text.Contains("19990-M+J-V1-XX-DR-S-20-03") && !text.Contains("19990-M+J-V1-XX-DR-S-20-01"),
                "the new transmittal lists this issue's drawings, details and recipients");
            File.Copy(transmittal, Path.Combine(_out, "transmittal-after-date-change.pdf"), overwrite: true);
        }
        NewIssueFlow(window, pm, project, today, moved, contractor);
        window.Close();
    }

    // Someone copies a new issue into the project and the app takes them through it, without Scan.
    private static void NewIssueFlow(MainWindow window, ProjectManager pm, string project, DateTime today, DateTime previous, DistributionCompany contractor)
    {
        var issueDate = today.AddDays(-1);
        var folderName = Folder(issueDate, "CONSTRUCTION ISSUE 3");
        var folder = Path.Combine(project, folderName);
        var title = $"{issueDate:dd/MM/yyyy} CONSTRUCTION ISSUE 3";
        var banner = (Border)window.FindName("IssueBanner");
        var action = (Button)window.FindName("IssueBannerAction");
        string BannerText() => Text(window, "IssueBannerText");
        bool Shows(string text, string button) => banner.Visibility == Visibility.Visible && BannerText() == text && action.Content?.ToString() == button;

        Check(banner.Visibility == Visibility.Collapsed, "no issue banner while everything on disk is in the register");
        Drawing(project, folderName, Plan, "C02");
        Drawing(project, folderName, Detail, "C02");
        Invoke(window, "RefreshHealthBanner");
        Pump(1500);
        Check(Shows($"📂 New issue found: {title} (2 drawings).", "Add to register"), "a new issue folder is spotted without pressing Scan: " + BannerText());
        Render(window, "main-window-new-issue.jpg", cropBelow: banner);
        RenderBanner(window, banner, "new-issue-banner.jpg");

        Click(action);
        Pump(3000);
        var picked = ((ComboBoxItem)((ComboBox)window.FindName("IssueDateFilter")).SelectedItem).Content?.ToString();
        Check(picked == issueDate.ToString("dd/MM/yyyy") && ((DataGrid)window.FindName("DocumentGrid")).Items.Count == 2,
            $"Add to register adds the issue and opens it (Issue Date {picked})");
        Check(Shows($"✓ {title} is in the register. Next: tick who it went to.", "Set recipients"), "next step is recipients: " + BannerText());
        var others = RegisterHealth.Check(pm, today).Where(p => p.IssueDate != issueDate).ToList();
        var healthText = Text(window, "HealthBannerText");
        Check(!healthText.Contains(issueDate.ToString("dd/MM/yyyy")) && (others.Count != 1 || healthText.Contains(others[0].Message)) &&
              (others.Count < 2 || healthText.Contains($"{others.Count} register problems")),
            "the yellow banner doesn't repeat the steps for the issue in hand: " + healthText);
        RenderBanner(window, banner, "next-step-banner.jpg");

        var batch = OpenBatchEdit(pm, issueDate);
        Check(BatchDate(batch) == issueDate, "Batch Edit opens on the new issue");
        Check(Ticked(batch, "DEMO CONTRACTOR LTD") == true && Ticked(batch, "DEMO COUNCIL") == false,
            "the last issue's recipients are ticked, and only them");
        Check(Text(batch, "RecipientsHint") == $"Ticked the same as the {previous:dd/MM/yyyy} issue. Untick anyone this one didn't go to.",
            "Batch Edit says where the ticks came from: " + Text(batch, "RecipientsHint"));
        Render(batch, "batch-edit-recipients.jpg");
        batch.Close();

        var older = OpenBatchEdit(pm, previous);
        Check(BatchDate(older) == previous && Text(older, "RecipientsHint") == "Ticked: who this issue went to." && Ticked(older, "DEMO CONTRACTOR LTD") == true,
            "Batch Edit opens on an older issue when that's the one picked, with its own recipients");
        older.Close();

        // What Apply Changes writes for the ticked companies.
        foreach (var document in pm.Documents)
        foreach (var key in document.RevisionHistory.Keys.Where(k => k.Date == issueDate).ToList())
            document.SetCompanyDistributions(new() { contractor.Id }, key);
        pm.SaveProjectData();
        Invoke(window, "RefreshHealthBanner");
        Pump(1500);
        Check(Shows($"✓ Recipients are set for {title}. Next: save its transmittal.", "Create transmittal"), "next step is the transmittal: " + BannerText());

        // What Create transmittal does, without opening the PDF on the desktop.
        IssueTransmittal.Create(pm, issueDate, folder);
        Invoke(window, "RefreshHealthBanner");
        Pump(1500);
        Check(Shows($"✓ {title} is done: in the register, recipients set and transmittal saved.", "Open folder"), "the issue is shown as done: " + BannerText());
        RenderBanner(window, banner, "issue-done-banner.jpg");
        Click((Button)window.FindName("IssueBannerDismiss"));
        Invoke(window, "RefreshHealthBanner");
        Pump(1500);
        Check(banner.Visibility == Visibility.Collapsed, "✕ puts the banner away");

        // A drawing left out of the issue is copied in later.
        Drawing(project, folderName, Section, "C02");
        Invoke(window, "RefreshHealthBanner");
        Pump(1500);
        Check(Shows($"📂 1 drawing added to {title} since it was scanned.", "Add to register"), "a late drawing is spotted: " + BannerText());
        Click(action);
        Pump(3000);
        Check(Shows($"✓ {title} is in the register. Next: tick who it went to.", "Set recipients") && ((DataGrid)window.FindName("DocumentGrid")).Items.Count == 3,
            "the late drawing joins the issue and still needs its recipients: " + BannerText());
        var again = OpenBatchEdit(pm, issueDate);
        Check(Text(again, "RecipientsHint") == "Ticked: who this issue went to." && Ticked(again, "DEMO CONTRACTOR LTD") == true,
            "Batch Edit ticks the issue's own recipients for the late drawing");
        again.Close();
    }

    private static BatchEditDialog OpenBatchEdit(ProjectManager pm, DateTime date)
    {
        var dialog = new BatchEditDialog(pm, date);
        OffScreen(dialog, 900, 700);
        dialog.Show();
        Pump(600);
        return dialog;
    }

    private static DateTime? BatchDate(BatchEditDialog dialog) =>
        ((ComboBox)dialog.FindName("IssueDateCombo")).SelectedItem is ComboBoxItem { Tag: DateTime date } ? date.Date : null;

    private static bool? Ticked(Window window, string company) =>
        Descendants<CheckBox>(window).FirstOrDefault(c => c.Content?.ToString() == company)?.IsChecked;

    private static string Folder(DateTime date, string name) => $"{date:yyyyMMdd}_{name}";

    private static void Drawing(string project, string folder, string pattern, string revision)
    {
        var dir = Path.Combine(project, folder);
        Directory.CreateDirectory(dir);
        var builder = new PdfDocumentBuilder();
        builder.AddPage(PageSize.A1, false);
        File.WriteAllBytes(Path.Combine(dir, string.Format(pattern, revision)), builder.Build());
    }

    private static void Refresh(MainWindow window)
    {
        foreach (var method in new[] { "InitializeDisciplineCombo", "InitializeOrganizationCombo", "InitializeRevisionSchemeCombo",
                     "UpdateRegisterNumber", "UpdateIssueDateFilterOptions", "UpdateRevisionColumns", "FilterDocuments", "RefreshHealthBanner" })
            Invoke(window, method);
        Pump(2000);
    }

    private static void SelectDate(MainWindow window, DateTime date)
    {
        var combo = (ComboBox)window.FindName("IssueDateFilter");
        combo.SelectedItem = combo.Items.OfType<ComboBoxItem>().First(i => i.Content?.ToString() == date.ToString("dd/MM/yyyy"));
        Pump(500);
    }

    private static object? Invoke(object target, string method) =>
        target.GetType().GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(target, null);

    private static void Click(Button button)
    {
        ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();
        Pump(500);
    }

    private static string Text(FrameworkElement root, string name) => ((TextBlock)root.FindName(name)).Text;

    private static void Check(bool ok, string what)
    {
        Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {what}");
        if (!ok) _failures++;
    }

    private static void OffScreen(Window window, double width, double height)
    {
        window.ShowActivated = false;
        window.ShowInTaskbar = false;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        (window.Left, window.Top, window.Width, window.Height) = (-32000, -32000, width, height);
    }

    private static void Render(Window window, string name, double? cropHeight = null, FrameworkElement? cropBelow = null)
    {
        Pump(200);
        if (cropBelow != null)
            cropHeight = cropBelow.TranslatePoint(new Point(0, cropBelow.ActualHeight), (UIElement)window.Content).Y + 8;
        const double scale = 1.5;
        var root = (FrameworkElement)window.Content;
        var (w, h) = (root.ActualWidth, cropHeight ?? root.ActualHeight);
        var bitmap = new RenderTargetBitmap((int)(w * scale), (int)(root.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        var white = new DrawingVisual();
        using (var dc = white.RenderOpen()) dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, w, root.ActualHeight));
        bitmap.Render(white);
        bitmap.Render(root);
        var encoder = new JpegBitmapEncoder { QualityLevel = 92 };
        encoder.Frames.Add(BitmapFrame.Create(new CroppedBitmap(bitmap, new Int32Rect(0, 0, (int)(w * scale), (int)(h * scale)))));
        using var file = File.Create(Path.Combine(_out, name));
        encoder.Save(file);
    }

    // The banner alone, from a narrower window so its text is legible at the guide's page width.
    private static void RenderBanner(Window window, FrameworkElement banner, string name)
    {
        var width = window.Width;
        window.Width = 820;
        Pump(400);
        const double scale = 2;
        var (w, h) = (banner.ActualWidth, banner.ActualHeight);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, w, h));
            dc.DrawRectangle(new VisualBrush(banner), null, new Rect(0, 0, w, h));
        }
        var bitmap = new RenderTargetBitmap((int)(w * scale), (int)(h * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new JpegBitmapEncoder { QualityLevel = 92 };
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var file = File.Create(Path.Combine(_out, name)))
            encoder.Save(file);
        window.Width = width;
        Pump(400);
    }

    private static string PdfText(string path)
    {
        using var pdf = PdfDocument.Open(path);
        return string.Join("\n", pdf.GetPages().Select(page => string.Join(" ", page.GetWords().Select(word => word.Text))));
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }

    private static void Pump(int milliseconds)
    {
        var end = DateTime.Now.AddMilliseconds(milliseconds);
        while (DateTime.Now < end)
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
            Thread.Sleep(15);
        }
    }
}
