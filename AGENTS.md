# Drawing Register

- Default branch: `working-version`. The user runs the app from Visual Studio with Hot Reload; don't launch it.
- Run `dotnet test` before finishing. Repo rules are tests in `DrawingRegister.App.Tests/RepoRulesTests.cs`; their failure messages say what to do.
- Release only with `pwsh tools/release/Release.ps1 -Version X.Y.Z -Notes "..."`; run it with `-DryRun` first.
- The GitHub token lives in the Git-ignored `.env.local` as `GITHUB_TOKEN=...`, and the release script loads it. Never print it, put it in a command, or run `gh auth token`. If it is missing or expired, ask for it through a private secret field and save it there. If it leaks, tell the user to rotate it.
- The working tree often holds the user's untracked work. Never stage, clean or stash it unless asked.

## Judgment calls

- Testing: write the failing test first. Prefer end-to-end tests through real files and PDFs (for example `ProjectManager.ImportDocuments` on a temp folder) over isolated unit tests; keep an isolated test only when it catches a credible failure those miss. The UI has no test harness; the user checks it by hand.
- New view-model code uses CommunityToolkit.Mvvm (`[ObservableProperty]`, `[RelayCommand]`) rather than hand-written `INotifyPropertyChanged`.
- Comment only the non-obvious why.
- Commit messages: `feat:`, `fix:`, `chore:` or `release:` plus a short imperative summary.
- Domain terms are defined in `CONTEXT.md`; use them.

## Agent skills

- Issues are markdown files under `.scratch/<feature>/`; see `docs/agents/issue-tracker.md`.
- Triage uses the five canonical role names; see `docs/agents/triage-labels.md`.
- Domain docs use a single-context layout; see `docs/agents/domain.md`.
