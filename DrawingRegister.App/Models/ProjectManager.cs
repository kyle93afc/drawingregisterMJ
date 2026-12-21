using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.ComponentModel;
using System.Text.Json;
using System.Threading;
using DrawingRegister.App.Helpers;
using DrawingRegister.App.Services;
using UglyToad.PdfPig.Tokens;

namespace DrawingRegister.App.Models;

public class ProjectManager : INotifyPropertyChanged
{
    private const string STORAGE_FILENAME = "project_data.json";
    public string _currentBasePath = string.Empty;
    private ProjectInfo? _projectInfo;

    public event PropertyChangedEventHandler? PropertyChanged;

    // Captured on whatever thread constructs ProjectManager (UI thread in
    // practice). Used to marshal PropertyChanged back to the UI so that
    // ImportDocuments can run on a background thread without WPF bindings
    // throwing "calling thread cannot access this object".
    private readonly SynchronizationContext? _syncContext = SynchronizationContext.Current;

    private void RaisePropertyChanged(string name)
    {
        var handler = PropertyChanged;
        if (handler == null) return;
        if (_syncContext != null && _syncContext != SynchronizationContext.Current)
            _syncContext.Post(_ => handler(this, new PropertyChangedEventArgs(name)), null);
        else
            handler(this, new PropertyChangedEventArgs(name));
    }

    private string _projectNumber = string.Empty;
    private string _projectName = string.Empty;
    private string _discipline = string.Empty;
    private string _registerNumber = string.Empty;
    private string _clientNumber = string.Empty;
    private bool _useNumericRevisions;
    private RevisionScheme _revisionScheme = RevisionScheme.Legacy;

    public ObservableCollection<DocumentMetadata> Documents { get; } = new();
    public ObservableCollection<CheckPrint> CheckPrints { get; } = new();
    public List<DateTime> IssueDates { get; } = new();

    public ProjectStorage? _currentStorage;
    public Action<string, string>? OnFolderStatusUpdated { get; set; }

    // Asked (from the import thread) when drawings carry another project number and Client No. is unset.
    public Func<string, bool>? ConfirmClientProjectNumber { get; set; }
    private readonly HashSet<string> _askedClientProjectNumbers = new();
    
    // Add DistributionManager property
    public DistributionManager DistributionManager { get; private set; } = new DistributionManager(string.Empty);

    public string ProjectNumber
    {
        get => _projectNumber;
        set
        {
            _projectNumber = value;
            RaisePropertyChanged(nameof(ProjectNumber));
        }
    }

    public string ProjectName
    {
        get => _projectName;
        set
        {
            _projectName = value;
            RaisePropertyChanged(nameof(ProjectName));
        }
    }

    public string Discipline
    {
        get => _discipline;
        set
        {
            _discipline = value;
            RaisePropertyChanged(nameof(Discipline));
        }
    }

    public string RegisterNumber
    {
        get => _registerNumber;
        set
        {
            _registerNumber = value;
            RaisePropertyChanged(nameof(RegisterNumber));
        }
    }

    public string ClientNumber
    {
        get => _clientNumber;
        set
        {
            _clientNumber = value;
            RaisePropertyChanged(nameof(ClientNumber));
        }
    }

    public bool UseNumericRevisions
    {
        get => _useNumericRevisions;
        set
        {
            _useNumericRevisions = value;
            RaisePropertyChanged(nameof(UseNumericRevisions));
        }
    }

    public RevisionScheme RevisionScheme
    {
        get => _revisionScheme;
        set
        {
            _revisionScheme = value;
            // Keep the legacy bool in sync so any callers (and the saved JSON) that still look at
            // UseNumericRevisions see a consistent value.
            _useNumericRevisions = value == RevisionScheme.Numeric;
            RaisePropertyChanged(nameof(RevisionScheme));
            RaisePropertyChanged(nameof(UseNumericRevisions));
        }
    }

    private OrganizationProfile _organization = OrganizationRegistry.Default;
    public OrganizationProfile Organization
    {
        get => _organization;
        set
        {
            if (_organization != value)
            {
                _organization = value;
                RaisePropertyChanged(nameof(Organization));
            }
        }
    }

    public ImportResult ImportDocuments(string folderPath, string? specificFolderToRescanFullPath = null)
    {
        using var _perf = PerfLog.Begin($"ProjectManager.ImportDocuments(specific={specificFolderToRescanFullPath != null})");
        var importResult = new ImportResult();
        _askedClientProjectNumbers.Clear();
        bool isSpecificRescan = !string.IsNullOrEmpty(specificFolderToRescanFullPath);
        var reuseLoadedProject = _currentStorage != null && _projectInfo != null && SamePath(_currentBasePath, folderPath);

        if (!reuseLoadedProject)
        {
            Documents.Clear();
            // IssueDates will be rebuilt at the end from all documents.
            ProjectNumber = string.Empty;
            ProjectName = string.Empty;
            Discipline = string.Empty;
            RegisterNumber = string.Empty;
            ClientNumber = string.Empty;
        }

        _currentBasePath = folderPath;
        var storageFile = Path.Combine(folderPath, STORAGE_FILENAME);

        // Initialize the DistributionManager with the project path
        if (!reuseLoadedProject)
            DistributionManager = new DistributionManager(folderPath);

        // Load project info (static metadata) - persists separately from dynamic data
        if (!reuseLoadedProject)
            _projectInfo = ProjectInfo.Load(folderPath);

        // Try to load existing project data if it exists
        if (!reuseLoadedProject)
        {
            _currentStorage = ProjectStorage.Load(storageFile);
            RebaseStoredPaths(_currentStorage, folderPath);
        }

        if (_currentStorage == null)
        {
            _currentStorage = new ProjectStorage { BaseFolderPath = folderPath, Projects = new List<DrawingProject>() };
        }

        if (!reuseLoadedProject)
        {
            CheckPrints.Clear();
            foreach (var checkPrint in _currentStorage.CheckPrints ?? new List<CheckPrint>())
                CheckPrints.Add(checkPrint);
        }

        // Reuse stored paper sizes when rescanning known files.
        var knownSizes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var docInfo in _currentStorage.Documents)
        {
            if (string.IsNullOrEmpty(docInfo.Size)) continue;
            foreach (var rev in docInfo.RevisionHistory.Values)
            {
                if (!string.IsNullOrEmpty(rev.FilePath))
                    knownSizes[rev.FilePath] = docInfo.Size;
            }
        }

        // Migration: if project_info is empty but project_data.json has legacy static fields
        if (string.IsNullOrEmpty(_projectInfo.ProjectNumber))
        {
            var legacyData = LoadLegacyStaticFields(storageFile);
            if (legacyData != null && !string.IsNullOrEmpty(legacyData.ProjectNumber))
            {
                Console.WriteLine("\n=== Migrating static fields from project_data.json to project_info.json ===");
                _projectInfo.ProjectNumber = legacyData.ProjectNumber;
                _projectInfo.ProjectName = legacyData.ProjectName;
                _projectInfo.Discipline = legacyData.Discipline;
                _projectInfo.RegisterNumber = legacyData.RegisterNumber;
                _projectInfo.ClientNumber = legacyData.ClientNumber;
                _projectInfo.Save(folderPath);
                Console.WriteLine($"Migrated: {_projectInfo.ProjectNumber} - {_projectInfo.ProjectName}");
            }
        }

        // Apply static fields from ProjectInfo to ProjectManager properties
        if (!reuseLoadedProject)
        {
            ProjectNumber = _projectInfo.ProjectNumber;
            ProjectName = _projectInfo.ProjectName;
            Discipline = _projectInfo.Discipline;
            RegisterNumber = _projectInfo.RegisterNumber;
            ClientNumber = _projectInfo.ClientNumber;
            RevisionScheme = _projectInfo.RevisionScheme;

            if (!string.IsNullOrWhiteSpace(_projectInfo.OrganizationId))
            {
                Organization = OrganizationRegistry.GetById(_projectInfo.OrganizationId);
            }
            else if (!string.IsNullOrWhiteSpace(_projectInfo.RegisterNumber))
            {
                Organization = OrganizationRegistry.DetectFrom(null, _projectInfo.RegisterNumber);
            }
            else
            {
                Organization = OrganizationRegistry.GetById(AppSettings.Current.DefaultOrganizationId);
            }

            Console.WriteLine($"\n=== Loaded project info: {ProjectNumber} - {ProjectName} - {Discipline} (RevisionScheme={RevisionScheme}, Org={Organization.ShortName}) ===");
        }

        // Rescans merge into recorded history; absence from a folder is not deletion of an issue.
        if (_currentStorage != null && _currentStorage.Documents != null)
        {
            Console.WriteLine($"\n=== Loading Documents From Storage (Count: {_currentStorage.Documents.Count}) ===");
            foreach (var docStorageInfo in _currentStorage.Documents)
            {
                // Avoid re-adding if it's somehow still in Documents (should only happen if logic elsewhere is flawed)
                if (!Documents.Any(d => d.DocumentNumber == docStorageInfo.DocumentNumber))
                {
                    var metadata = new DocumentMetadata
                    {
                        DocumentNumber = docStorageInfo.DocumentNumber,
                        Description = docStorageInfo.Description,
                        Package = docStorageInfo.Package,
                        DocumentType = docStorageInfo.DocumentType,
                        Size = docStorageInfo.Size,
                        ProjectNumber = string.IsNullOrEmpty(docStorageInfo.ProjectNumber) ? this.ProjectNumber : docStorageInfo.ProjectNumber,
                        ProjectName = this.ProjectName,
                        Discipline = this.Discipline,
                        RegisterNumber = this.RegisterNumber,
                        ClientNumber = this.ClientNumber,
                        DistributionCompanyIds = docStorageInfo.DistributionCompanyIds
                    };

                    foreach (var rev in docStorageInfo.RevisionHistory)
                    {
                        metadata.RevisionHistory[rev.Key] = new RevisionInfo
                        {
                            Revision = rev.Value.Revision,
                            Purpose = rev.Value.Purpose,
                            Method = rev.Value.Method,
                            IssuedBy = rev.Value.IssuedBy,
                            IsDistributed = rev.Value.IsDistributed,
                            IsSuperseded = rev.Value.IsSuperseded || string.Equals(
                                rev.Value.Purpose,
                                RevisionInfo.SupersededPurpose,
                                StringComparison.OrdinalIgnoreCase),
                            FilePath = rev.Value.FilePath
                        };
                    }
                    Documents.Add(metadata);

                    if (metadata.RevisionHistory.Any())
                    {
                        var latestRevisionEntry = metadata.RevisionHistory.OrderByDescending(kv => kv.Key).First();
                        metadata.FilePath = latestRevisionEntry.Value.FilePath;
                    }

                    // Recalculate paper size if missing and file exists
                    if (string.IsNullOrEmpty(metadata.Size) && !string.IsNullOrEmpty(metadata.FilePath) && File.Exists(metadata.FilePath))
                    {
                        metadata.Size = DetermineDrawingSize(metadata.FilePath);
                    }
                }
            }
        }

        var processedFolders = _currentStorage != null && _currentStorage.Projects != null
            ? new HashSet<string>(_currentStorage.Projects.Select(p => p.FolderPath), StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Console.WriteLine($"Found {processedFolders.Count} previously processed folders (based on current storage state)");


        // Scan for new files
        var allSubDirectories = Directory.GetDirectories(folderPath);
        List<string> directoriesToScan;

        if (isSpecificRescan)
        {
            directoriesToScan = allSubDirectories.Contains(specificFolderToRescanFullPath, StringComparer.OrdinalIgnoreCase)
                ? new List<string> { specificFolderToRescanFullPath }
                : new List<string>();
            Console.WriteLine(directoriesToScan.Any() ? $"Targeting specific folder for rescan: {Path.GetFileName(specificFolderToRescanFullPath)}" : $"Specified folder for rescan not found or invalid: {specificFolderToRescanFullPath}. Skipping scan for this path.");
        }
        else
        {
            directoriesToScan = allSubDirectories.ToList();
        }

        Console.WriteLine($"\n=== Starting Directory Scan (Source: {(isSpecificRescan ? "Specific Rescan" : "All Eligible")}) ===");
        // Filter directories that need processing - only process unprocessed folders
        var dateDirectories = directoriesToScan
            .Where(dir => 
            {
                var dirInfo = new DirectoryInfo(dir);
                
                // If NOT a specific rescan, skip if folder is already processed.
                // A targeted rescan explicitly revisits its processed folder.
                if (!isSpecificRescan && processedFolders.Contains(dir))
                {
                    var folderName = Path.GetFileName(dir);
                    Console.WriteLine($"⏩ Skipping previously processed directory: {folderName}");
                    OnFolderStatusUpdated?.Invoke(folderName, "Skipped");
                    return false;
                }
                
                Console.WriteLine($"\n🔍 Scanning directory: {Path.GetFileName(dir)}");
                // Remove any leading non-digit characters and handle underscore/dash separators
                var dirNameForLog = Path.GetFileName(dir);
                var dirNameToParse = Path.GetFileName(dir).Replace("_", "-").Trim();
                Console.WriteLine($"  Normalized name for parsing: {dirNameToParse}");
                
                var dateMatch = Regex.Match(dirNameToParse, @"(\d{8})");
                if (dateMatch.Success)
                {
                    var potentialDate = dateMatch.Groups[1].Value;
                    Console.WriteLine($"  ✅ Found date match: {potentialDate}");
                    
                    if (DateTime.TryParseExact(potentialDate, "yyyyMMdd", null, System.Globalization.DateTimeStyles.None, out var date))
                    {
                        Console.WriteLine($"  ✅ Valid date folder: {dirNameForLog} (parsed {date:yyyy-MM-dd})");
                        OnFolderStatusUpdated?.Invoke(dirNameForLog, "Processed");
                        return true;
                    }
                    else
                    {
                        Console.WriteLine($"  ❌ Failed parsing date from: {potentialDate}");
                        OnFolderStatusUpdated?.Invoke(dirNameForLog, "Error");
                    }
                }
                else
                {
                    Console.WriteLine($"  ❌ No 8-digit date found in directory name: {dirNameToParse}");
                }

                // Then try with common separators removed
                var cleanName = new string(dirNameToParse.TakeWhile(char.IsDigit).ToArray());
                Console.WriteLine($"  🧹 Cleaned name attempt: '{cleanName}'");
                
                if (cleanName.Length == 8 && DateTime.TryParseExact(cleanName, "yyyyMMdd", null, System.Globalization.DateTimeStyles.None, out var parsedDate))
                {
                    Console.WriteLine($"  ✅ Cleaned name valid: {parsedDate:yyyy-MM-dd}");
                    OnFolderStatusUpdated?.Invoke(Path.GetFileName(dir), "Processed");
                    return true;
                }
                
                Console.WriteLine($"  ❌ Failed to parse date from directory: {Path.GetFileName(dir)}");
                OnFolderStatusUpdated?.Invoke(dirNameForLog, "Error");
                return false;
            })
            .ToList();

        Console.WriteLine($"\n=== Directory Processing Results ===");
        Console.WriteLine($"Found {dateDirectories.Count} valid date directories:");
        foreach (var dir in dateDirectories)
        {
            Console.WriteLine($"✓ {Path.GetFileName(dir)}");
        }
        
        // Log directories that were skipped
        var skippedDirs = directoriesToScan.Except(dateDirectories).ToList();
        if (skippedDirs.Any())
        {
            Console.WriteLine($"\nSkipped {skippedDirs.Count} directories:");
            foreach (var dir in skippedDirs)
            {
                Console.WriteLine($"❌ {Path.GetFileName(dir)}");
            }
        }

        if (!isSpecificRescan && !dateDirectories.Any())
        {
            // If we already have loaded projects, every date folder was skipped as
            // already-processed — that's a valid "nothing new to scan" refresh, not
            // an error. Only warn when the user pointed at a folder with no date
            // subfolders at all and no prior scan.
            if (_currentStorage?.Projects?.Count > 0)
            {
                Console.WriteLine("No new date folders found — all existing folders already processed.");
                CompleteImport();
                return importResult;
            }
            importResult.Warning = "No valid new date folders found. Folders should start with a date in format YYYYMMDD.";
            return importResult;
        }

        // Taken before listing files, so a drawing copied in while this scan runs still looks new afterwards.
        var folderTimes = dateDirectories.ToDictionary(dir => dir, Directory.GetLastWriteTime, StringComparer.OrdinalIgnoreCase);

        // Only get PDF files from date directories (including any subdirectories within them)
        var pdfFiles = dateDirectories
            .SelectMany(dir => Directory.GetFiles(dir, "*.pdf", SearchOption.AllDirectories))
            .Where(path => !GeneratedReportName.IsMatch(Path.GetFileName(path)))
            .ToList();

        importResult.TotalPdfFiles = pdfFiles.Count;
        Console.WriteLine($"\n=== PDF File Processing ===");
        Console.WriteLine($"Found {pdfFiles.Count} PDF files in date directories");

        if (!pdfFiles.Any())
        {
            Console.WriteLine("No PDF files found in any of the processed date folders.");
            CompleteImport();
            return importResult;
        }

        // Pre-compute paper sizes for paths not already present in the stored cache.
        // Parallel.ForEach brings cold-scan from ~75ms/file sequential down to
        // whatever the disk + 4-8 cores can handle.
        var pathsNeedingSize = pdfFiles.Where(fp => !knownSizes.ContainsKey(fp)).ToList();
        var cacheHits = pdfFiles.Count - pathsNeedingSize.Count;
        if (pathsNeedingSize.Count > 0)
        {
            var sizeScanSw = Stopwatch.StartNew();
            var computed = new System.Collections.Concurrent.ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Parallel.ForEach(pathsNeedingSize, fp =>
            {
                computed[fp] = DetermineDrawingSize(fp);
            });
            foreach (var kv in computed) knownSizes[kv.Key] = kv.Value;
            PerfLog.Event("ProjectManager.PdfPig.ParallelScan", sizeScanSw.ElapsedMilliseconds, pathsNeedingSize.Count);
        }
        PerfLog.Event("ProjectManager.PdfPig.CacheHits", 0, cacheHits);

        var detectedProjectNumbers = pdfFiles
            .Select(pdf => new
            {
                FilePath = pdf,
                ProjectNumber = TryGetProjectNumberFromFileName(Path.GetFileNameWithoutExtension(pdf), out var projectNumber)
                    ? projectNumber
                    : string.Empty
            })
            .Where(item => !string.IsNullOrEmpty(item.ProjectNumber))
            .ToList();

        string? detectedProjectNo = detectedProjectNumbers.FirstOrDefault()?.ProjectNumber;

        if (string.IsNullOrWhiteSpace(_projectInfo?.OrganizationId) && pdfFiles.Any())
        {
            var detectedOrg = OrganizationRegistry.DetectFrom(pdfFiles.Select(Path.GetFileNameWithoutExtension), RegisterNumber);
            if (detectedOrg.Id != Organization.Id)
            {
                Organization = detectedOrg;
            }
        }

        if (string.IsNullOrEmpty(this.ProjectNumber) && !string.IsNullOrEmpty(detectedProjectNo))
        {
            ProjectNumber = detectedProjectNo;
        }
        else if (!string.IsNullOrEmpty(ProjectNumber) && detectedProjectNumbers.Any())
        {
            var hasMatchingProjectNumber = detectedProjectNumbers.Any(item => MatchesProjectOrClientNumber(item.ProjectNumber));
            var firstDisallowedMismatch = detectedProjectNumbers.FirstOrDefault(item =>
                !IsSerProjectNumberExceptionPath(item.FilePath) &&
                !IsOwnProjectNumber(item.ProjectNumber));

            if (!hasMatchingProjectNumber && firstDisallowedMismatch != null)
            {
                throw new Exception($"Project number mismatch. Storage has {ProjectNumber} but found {firstDisallowedMismatch.ProjectNumber} in PDF files.");
            }
        }
        var allIssueDates = dateDirectories
            .Select(dir => 
            {
                var dirName = Path.GetFileName(dir);
                var dateMatch = Regex.Match(dirName, @"(\d{8})");
                DateTime date;
                
                if (dateMatch.Success && 
                    DateTime.TryParseExact(dateMatch.Groups[1].Value, 
                                         "yyyyMMdd", 
                                         null, 
                                         System.Globalization.DateTimeStyles.None, 
                                         out date))
                {
                    // Preserve original folder date string including any suffix
                    var folderDatePart = dirName.Split(new[] { '_', ' ', '-' })[0];
                    if (folderDatePart.Length >= 8)
                    {
                        return DateTime.ParseExact(folderDatePart.Substring(0, 8), 
                                                 "yyyyMMdd", 
                                                 null, 
                                                 System.Globalization.DateTimeStyles.None);
                    }
                    return date;
                }
                return Directory.GetCreationTime(dir);
            })
            .OrderBy(d => d)
            .ToList();

        foreach (var filePath in pdfFiles)
        {
            var fileInfo = new FileInfo(filePath);
            var fileName = Path.GetFileNameWithoutExtension(filePath);

            // Get issue date from folder name (traverse up from file to find containing date folder)
            var parentFolder = Path.GetFileName(Path.GetDirectoryName(filePath));
            var issueDate = DateTime.Now;
            var foundDate = false;

            var checkDir = new DirectoryInfo(Path.GetDirectoryName(filePath) ?? string.Empty);
            while (checkDir != null && checkDir.FullName.Length >= folderPath.Length)
            {
                var dirDateMatch = Regex.Match(checkDir.Name, @"(\d{8})");
                if (dirDateMatch.Success && DateTime.TryParseExact(dirDateMatch.Groups[1].Value, "yyyyMMdd", null, System.Globalization.DateTimeStyles.None, out var parsedDate))
                {
                    issueDate = parsedDate;
                    foundDate = true;
                    break;
                }
                checkDir = checkDir.Parent;
            }

            if (!foundDate)
            {
                issueDate = fileInfo.CreationTime;
            }

            // Sanitize: collapse multiple consecutive hyphens to single, trim spaces around hyphens
            var sanitizedFileName = Regex.Replace(fileName, @"-{2,}", "-");
            sanitizedFileName = Regex.Replace(sanitizedFileName, @"\s*-\s*", "-");
            var allowSerProjectNumberMismatch = IsSerProjectNumberExceptionPath(filePath);

            // SER Document Register files (DocReg-<projectNo>-<yyyyMMdd>.pdf) — short-circuit
            // before the drawing regex. The SER process in Scotland requires this exact filename
            // format; see docs/superpowers/specs/2026-04-24-docreg-document-support-design.md.
            if (DocRegFilenameParser.TryParse(sanitizedFileName, out var docRegMatch))
            {
                if (!allowSerProjectNumberMismatch && !IsOwnProjectNumber(docRegMatch.ProjectNumber))
                {
                    importResult.SkippedFiles.Add(new SkippedFileInfo
                    {
                        FileName = fileName,
                        FilePath = filePath,
                        Reason = $"Project number mismatch (expected {ProjectNumber}, found {docRegMatch.ProjectNumber})"
                    });
                    continue;
                }

                var docRegNumber = fileName; // DocumentNumber = full base filename (see spec)
                var docRegPurpose = DeterminePurpose(filePath);
                var docRegMethod = DetermineMethodOfIssue(filePath);
                var docRegIssuedBy = DetermineIssuedBy(filePath);

                var docRegMetadata = new DocumentMetadata
                {
                    DocumentNumber = docRegNumber,
                    Description = "Document Register",
                    Package = string.Empty,
                    DocumentType = "DOCREG",
                    Size = knownSizes.TryGetValue(filePath, out var docRegCachedSize) ? docRegCachedSize : "A",
                    ProjectNumber = docRegMatch.ProjectNumber,
                    ProjectName = ProjectName,
                    Discipline = string.Empty,
                    RegisterNumber = RegisterNumber,
                    ClientNumber = ClientNumber,
                    PurposeOfIssue = docRegPurpose,
                    MethodOfIssue = docRegMethod,
                    IssuedBy = docRegIssuedBy
                };

                var docRegRevInfo = new RevisionInfo
                {
                    Revision = "-",
                    Purpose = docRegPurpose,
                    Method = docRegMethod,
                    IssuedBy = docRegIssuedBy,
                    IsDistributed = true,
                    FilePath = filePath
                };

                var existingDocReg = Documents.FirstOrDefault(d => d.DocumentNumber == docRegMetadata.DocumentNumber);
                if (existingDocReg != null)
                {
                    MergeScannedRevision(existingDocReg, issueDate, docRegRevInfo);

                    var docRegLatest = existingDocReg.RevisionHistory.OrderByDescending(kv => kv.Key).First();
                    existingDocReg.FilePath = docRegLatest.Value.FilePath;
                    existingDocReg.PurposeOfIssue = docRegLatest.Value.Purpose;
                    existingDocReg.MethodOfIssue = docRegLatest.Value.Method;
                    existingDocReg.IssuedBy = docRegLatest.Value.IssuedBy;
                }
                else
                {
                    MergeScannedRevision(docRegMetadata, issueDate, docRegRevInfo);
                    docRegMetadata.FilePath = filePath;
                    Documents.Add(docRegMetadata);
                }

                importResult.SuccessfullyParsed++;
                continue;
            }

            if (!DrawingFilenameParser.TryParse(sanitizedFileName, out var drawingIdentity))
            {
                importResult.SkippedFiles.Add(new SkippedFileInfo
                {
                    FileName = fileName,
                    FilePath = filePath,
                    Reason = "Filename format not recognised"
                });
                continue;
            }

            // Verify project number matches
            var fileProjectNo = drawingIdentity.ProjectNumber;
            if (!allowSerProjectNumberMismatch && !IsOwnProjectNumber(fileProjectNo))
            {
                importResult.SkippedFiles.Add(new SkippedFileInfo
                {
                    FileName = fileName,
                    FilePath = filePath,
                    Reason = $"Project number mismatch (expected {ProjectNumber}, found {fileProjectNo})"
                });
                continue;
            }

            var documentNumber = drawingIdentity.DocumentCode;
            
            // Get revision - if not in filename, try to detect from folder name
            string revision = "-";
            if (!string.IsNullOrEmpty(drawingIdentity.Revision))
            {
                revision = drawingIdentity.Revision.Trim();
            }
            else
            {
                // Look for revision in folder name
                var folderRevMatch = Regex.Match(parentFolder ?? "", @"REV[_\s-]*([A-Z]\d{2}|\d+[A-Z]|[A-Z]|\d+)$", RegexOptions.IgnoreCase);
                if (folderRevMatch.Success)
                {
                    revision = folderRevMatch.Groups[1].Value;
                }
                else
                {
                    revision = "-";  // Explicitly set to "-" if no revision found
                }
            }

            // Determine purpose based on revision code
            string purpose = DeterminePurpose(filePath);
            if (revision.Length > 0 && char.IsLetter(revision[0]))
            {
                if (revision.StartsWith("I") && revision.Length == 3)
                    purpose = "Information";
                else if (revision.StartsWith("C") && revision.Length == 3)
                    purpose = "Construction";
                else if (revision.StartsWith("T") && revision.Length == 3)
                    purpose = "Tender";
                else if (revision.StartsWith("P") && revision.Length == 3)
                    purpose = "Planning";
            }

            // Get description - remove the revision letter if it's at the end
            string description = "";
            if (!string.IsNullOrEmpty(drawingIdentity.Description))
            {
                description = drawingIdentity.Description
                    .Replace("-", " ")
                    .Replace("_", " ")
                    .Trim();
            }
            else
            {
                description = ParseDescription(fileName);
            }

            var metadata = new DocumentMetadata
            {
                DocumentNumber = documentNumber,
                Description = description,
                Package = drawingIdentity.Package,
                DocumentType = drawingIdentity.DocumentType,
                Size = knownSizes.TryGetValue(filePath, out var cachedSize) ? cachedSize : "A",
                ProjectNumber = fileProjectNo,
                ProjectName = ProjectName,
                Discipline = Discipline,
                RegisterNumber = RegisterNumber,
                ClientNumber = ClientNumber,
                PurposeOfIssue = purpose,
                MethodOfIssue = DetermineMethodOfIssue(filePath),
                IssuedBy = DetermineIssuedBy(filePath)
            };

            var revInfo = new RevisionInfo
            {
                Revision = revision,
                Purpose = purpose,
                Method = DetermineMethodOfIssue(filePath),
                IssuedBy = DetermineIssuedBy(filePath),
                IsDistributed = true,
                FilePath = filePath
            };

            var existingDoc = Documents.FirstOrDefault(d => d.DocumentNumber == metadata.DocumentNumber);
            if (existingDoc != null)
            {
                MergeScannedRevision(existingDoc, issueDate, revInfo);
                
                // After potentially adding/updating a revision, always ensure the 
                // document's main FilePath points to the one from the *latest* revision overall.
                var latestOverallRevision = existingDoc.RevisionHistory.OrderByDescending(kv => kv.Key).First();
                existingDoc.FilePath = latestOverallRevision.Value.FilePath;
                
                // Also update other metadata fields from the latest revision if needed
                existingDoc.PurposeOfIssue = latestOverallRevision.Value.Purpose;
                existingDoc.MethodOfIssue = latestOverallRevision.Value.Method;
                existingDoc.IssuedBy = latestOverallRevision.Value.IssuedBy;
            }
            else
            {
                MergeScannedRevision(metadata, issueDate, revInfo);
                metadata.FilePath = filePath; // Set initial FilePath
                Documents.Add(metadata);
            }

            importResult.SuccessfullyParsed++;
        }

        // After processing, update storage with processed directories
        foreach (var dir in dateDirectories)
        {
            var existingProject = _currentStorage?.Projects.FirstOrDefault(p => p.FolderPath == dir);
            
            if (existingProject == null)
            {
                _currentStorage?.Projects.Add(new DrawingProject
                {
                    FolderPath = dir,
                    LastModified = folderTimes[dir]
                });
            }
            else
            {
                existingProject.LastModified = folderTimes[dir];
            }
        }

        // Auto-detect revision scheme when it hasn't been set explicitly (Legacy = default/unset).
        // - If any revision matches \d+[A-Z] (e.g. 1A, 2B) → SubLetterNumeric
        // - Else if numeric-only revisions exist and no letter-prefixed revisions → Numeric
        if (RevisionScheme == RevisionScheme.Legacy)
        {
            var allRevisions = Documents
                .SelectMany(d => d.RevisionHistory.Values)
                .Select(r => r.Revision)
                .Where(r => !string.IsNullOrEmpty(r) && r != "-")
                .ToList();

            bool hasSubLetterRevisions = allRevisions.Any(r => Regex.IsMatch(r, "^\\d+[A-Z]$"));
            bool hasNumericRevisions = allRevisions.Any(r => r.All(char.IsDigit));
            bool hasLetterPrefixedRevisions = allRevisions.Any(r => r.Length > 0 && char.IsLetter(r[0]));

            if (hasSubLetterRevisions)
            {
                RevisionScheme = RevisionScheme.SubLetterNumeric;
                Console.WriteLine("\n=== Auto-detected sub-letter revision scheme (1A/1B → 1) ===");
            }
            else if (hasNumericRevisions && !hasLetterPrefixedRevisions)
            {
                RevisionScheme = RevisionScheme.Numeric;
                Console.WriteLine("\n=== Auto-detected numeric revision scheme (SSEN-style) ===");
            }
        }

        CompleteImport();
        return importResult;
    }

    private void CompleteImport()
    {
        // Renamed folders would otherwise linger in the rescan list.
        _currentStorage?.Projects.RemoveAll(p => !Directory.Exists(p.FolderPath));

        // Rebuild IssueDates from all documents currently in the collection
        IssueDates.Clear();
        var uniqueDatesFromDocs = Documents
            .SelectMany(d => d.RevisionHistory.Keys)
            .Select(dt => dt.Date) // Ensure only date part
            .Distinct()
            .OrderBy(d => d)
            .ToList();
        IssueDates.AddRange(uniqueDatesFromDocs);

        PerfLog.Event("ProjectManager.Documents.Count", 0, Documents.Count);

        SaveProjectData();
    }

    private static bool SamePath(string? first, string? second) =>
        !string.IsNullOrWhiteSpace(first) && !string.IsNullOrWhiteSpace(second) &&
        string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(first)),
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(second)), StringComparison.OrdinalIgnoreCase);

    private static void RebaseStoredPaths(ProjectStorage storage, string destination)
    {
        var original = storage.BaseFolderPath;
        if (string.IsNullOrWhiteSpace(original) || SamePath(original, destination))
            return;

        string Rebase(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
                return path;
            var relative = Path.GetRelativePath(original, path);
            if (Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar))
                return path;
            // Missing files still belong to the copied register; do not fall back to the original project.
            return Path.GetFullPath(Path.Combine(destination, relative));
        }

        foreach (var document in storage.Documents)
        {
            document.FilePath = Rebase(document.FilePath);
            foreach (var revision in document.RevisionHistory.Values)
                revision.FilePath = Rebase(revision.FilePath);
        }
        foreach (var project in storage.Projects)
            project.FolderPath = Rebase(project.FolderPath);
        foreach (var checkPrint in storage.CheckPrints ?? new List<CheckPrint>())
            checkPrint.FilePath = Rebase(checkPrint.FilePath);
        storage.CheckingFolderPath = Rebase(storage.CheckingFolderPath);
        storage.BaseFolderPath = destination;
    }

    private void MergeScannedRevision(DocumentMetadata document, DateTime date, RevisionInfo scanned)
    {
        var sameDay = document.RevisionHistory.Where(r => r.Key.Date == date.Date).ToList();
        if (sameDay.Any(r => SamePath(r.Value.FilePath, scanned.FilePath)))
            return;

        var folder = Path.GetDirectoryName(scanned.FilePath);
        var renamed = sameDay.Where(r =>
            SamePath(Path.GetDirectoryName(r.Value.FilePath), folder) &&
            string.Equals(r.Value.Revision, scanned.Revision, StringComparison.OrdinalIgnoreCase) &&
            !File.Exists(r.Value.FilePath)).ToList();
        if (renamed.Count == 1)
        {
            renamed[0].Value.FilePath = scanned.FilePath;
            return;
        }

        // The issue folder was renamed or re-dated in Explorer: move the issue, keeping
        // its edited details and recipients, rather than adding a duplicate.
        var moved = document.RevisionHistory.Where(r =>
            string.Equals(r.Value.Revision, scanned.Revision, StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(r.Value.FilePath) &&
            !Directory.Exists(Path.GetDirectoryName(r.Value.FilePath))).ToList();
        if (moved.Count == 1)
        {
            var (oldKey, issue) = (moved[0].Key, moved[0].Value);
            issue.FilePath = scanned.FilePath;
            if (oldKey.Date == date.Date)
                return;
            document.RevisionHistory.Remove(oldKey);
            if (document.DistributionCompanyIds.TryGetValue(oldKey.Date, out var recipients))
            {
                document.DistributionCompanyIds.TryAdd(date.Date, new List<string>(recipients));
                if (!document.RevisionHistory.Keys.Any(k => k.Date == oldKey.Date))
                    document.DistributionCompanyIds.Remove(oldKey.Date);
            }
            scanned = issue;
        }

        // Reuse persisted issue keys across documents. New issues get a free key,
        // never a process-dependent string hash or a key that overwrites history.
        var existingIssues = Documents.SelectMany(d => d.RevisionHistory)
            .Where(r => r.Key.Date == date.Date).ToList();
        var sameFolderKey = existingIssues
            .Where(r => SamePath(Path.GetDirectoryName(r.Value.FilePath), folder) &&
                !document.RevisionHistory.ContainsKey(r.Key))
            .Select(r => (DateTime?)r.Key)
            .FirstOrDefault();
        var key = sameFolderKey ?? date.Date.AddTicks(existingIssues
            .Concat(document.RevisionHistory.Where(r => r.Key.Date == date.Date))
            .Select(r => r.Key.TimeOfDay.Ticks).DefaultIfEmpty(-1).Max() + 1);
        if (key.Date != date.Date)
            throw new InvalidOperationException("No free revision key remains for this issue date.");
        document.RevisionHistory.Add(key, scanned);
    }

    // Clients such as Network Rail make us number drawings with their project number.
    private bool MatchesProjectOrClientNumber(string fileProjectNumber) =>
        fileProjectNumber == ProjectNumber ||
        (!string.IsNullOrWhiteSpace(ClientNumber) && fileProjectNumber == ClientNumber.Trim());

    private bool IsOwnProjectNumber(string fileProjectNumber)
    {
        if (MatchesProjectOrClientNumber(fileProjectNumber))
            return true;

        // A recorded Client No. makes any other number a genuine mismatch, so only ask while it is unset.
        var clientNumberUnset = string.IsNullOrWhiteSpace(ClientNumber) || ClientNumber.Trim() == "-";
        if (!clientNumberUnset || ConfirmClientProjectNumber == null
            || !_askedClientProjectNumbers.Add(fileProjectNumber)
            || !ConfirmClientProjectNumber(fileProjectNumber))
            return false;

        ClientNumber = fileProjectNumber;
        return true;
    }

    // Transmittals and registers this app exports into issue folders.
    private static readonly Regex GeneratedReportName = new(
        @"^(Transmittal|Register|DrawingRegister)[_\s]", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static bool IsGeneratedReport(string path) => GeneratedReportName.IsMatch(Path.GetFileName(path));

    // Same rule as the scan: the first eight-digit run in the folder name, read as yyyyMMdd.
    public static bool TryGetIssueFolderDate(string folder, out DateTime date)
    {
        date = default;
        var match = Regex.Match(Path.GetFileName(folder), @"(\d{8})");
        return match.Success && DateTime.TryParseExact(match.Value, "yyyyMMdd", null, System.Globalization.DateTimeStyles.None, out date);
    }

        private static bool TryGetProjectNumberFromFileName(string fileName, out string projectNumber)
    {
        var sanitizedFileName = Regex.Replace(fileName, @"-{2,}", "-");
        sanitizedFileName = Regex.Replace(sanitizedFileName, @"\s*-\s*", "-");

        if (DocRegFilenameParser.TryParse(sanitizedFileName, out var docRegMatch))
        {
            projectNumber = docRegMatch.ProjectNumber;
            return true;
        }

        var match = Regex.Match(sanitizedFileName, @"^(?<projectNo>\d{5,6})-");
        if (match.Success)
        {
            projectNumber = match.Groups["projectNo"].Value;
            return true;
        }

        projectNumber = string.Empty;
        return false;
    }

    private static bool IsSerProjectNumberExceptionPath(string filePath)
    {
        var pathParts = filePath.Split(
            new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar },
            StringSplitOptions.RemoveEmptyEntries);

        return pathParts.Any(part =>
            Regex.IsMatch(part, @"(^|[^A-Z0-9])SER([^A-Z0-9]|$)", RegexOptions.IgnoreCase));
    }

    public void StoreCheckPrintInventory(string folderPath, ApplyResult result)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folderPath);
        ArgumentNullException.ThrowIfNull(result);
        if (string.IsNullOrEmpty(_currentBasePath) || _currentStorage == null)
            throw new InvalidOperationException("Load a project before scanning check prints.");

        CheckPrints.Clear();
        foreach (var fact in result.Facts)
            CheckPrints.Add(fact);

        _currentStorage.CheckingFolderPath = folderPath;
        _currentStorage.CheckPrints = CheckPrints.ToList();
        _currentStorage.Save(Path.Combine(_currentBasePath, STORAGE_FILENAME), updateProcessedDate: false);
    }

    public void SaveProjectData()
    {
        using var _perf = PerfLog.Begin("ProjectManager.SaveProjectData");
        if (string.IsNullOrEmpty(_currentBasePath) || _currentStorage == null) return;

        // Save static project info to separate file (project_info.json)
        if (_projectInfo == null) _projectInfo = new ProjectInfo();
        _projectInfo.ProjectNumber = ProjectNumber;
        _projectInfo.ProjectName = ProjectName;
        _projectInfo.Discipline = Discipline;
        _projectInfo.RegisterNumber = RegisterNumber;
        _projectInfo.ClientNumber = ClientNumber;
        _projectInfo.UseNumericRevisions = UseNumericRevisions;
        _projectInfo.RevisionScheme = RevisionScheme;
        _projectInfo.OrganizationId = Organization.Id;
        _projectInfo.Save(_currentBasePath);

        // Save dynamic data only (static fields removed from ProjectStorage)
        _currentStorage.BaseFolderPath = _currentBasePath;
        _currentStorage.LastScanDate = DateTime.Now;
        _currentStorage.LastProcessedDate = DateTime.Now;

        _currentStorage.CheckPrints = CheckPrints.ToList();
        _currentStorage.Documents = Documents.Select(d => new DocumentStorageInfo
        {
            DocumentNumber = d.DocumentNumber,
            Description = d.Description,
            Package = d.Package,
            DocumentType = d.DocumentType,
            Size = d.Size,
            ProjectNumber = d.ProjectNumber,
            // Ensure FilePath on the main DocumentStorageInfo is also the latest
            FilePath = d.RevisionHistory.Any() ? d.RevisionHistory.OrderByDescending(kv => kv.Key).First().Value.FilePath : string.Empty,
            RevisionHistory = d.RevisionHistory.ToDictionary(
                kv => kv.Key,
                kv => new RevisionStorageInfo
                {
                    Revision = kv.Value.Revision,
                    Purpose = kv.Value.Purpose,
                    Method = kv.Value.Method,
                    IssuedBy = kv.Value.IssuedBy,
                    IsDistributed = kv.Value.IsDistributed,
                    IsSuperseded = kv.Value.IsSuperseded,
                    FilePath = kv.Value.FilePath
                }),
            DistributionCompanyIds = d.DistributionCompanyIds
        }).ToList();

        _currentStorage.Save(Path.Combine(_currentBasePath, STORAGE_FILENAME));

        // Save distribution data
        DistributionManager?.SaveCompanies();
    }

    private string DeterminePurpose(string filePath)
    {
        var folder = Path.GetFileName(filePath)?.ToUpper() ?? "";
        Console.WriteLine($"\n🔍 Determining purpose for folder: {folder}");
        
        // First check for exact matches with folder names from 01-DRAWING ISSUES.txt
        if (folder.Contains("WILL_REVIEW")) { Console.WriteLine("  ✓ Matched: WILL_REVIEW"); return "Review"; }
        if (folder.Contains("DSC ISSUE")) { Console.WriteLine("  ✓ Matched: DSC ISSUE"); return "DSC"; }
        if (folder.Contains("SETTING OUT")) { Console.WriteLine("  ✓ Matched: SETTING OUT"); return "Setting Out"; }
        if (folder.Contains("STRUCTURES")) { Console.WriteLine("  ✓ Matched: STRUCTURES"); return "Structures"; }
        if (folder.Contains("TENDER_ISSUE") || folder.Contains("TENDER ISSUE") || folder.Contains("TENDER-ISSUE")) { Console.WriteLine("  ✓ Matched: TENDER ISSUE"); return "Tender"; }
        if (folder.Contains("WARRANT-ISSUE") || folder.Contains("WARRANT ISSUE") || folder.Contains("WARRANT_ISSUE")) { Console.WriteLine("  ✓ Matched: WARRANT ISSUE"); return "Warrant"; }
        if (folder.Contains("TENDER_ISSUE_CIVIL") || folder.Contains("TENDER ISSUE CIVIL")) { Console.WriteLine("  ✓ Matched: TENDER ISSUE CIVIL"); return "Tender Civil"; }
        if (folder.Contains("WARRANT-ISSUE CIVIL") || folder.Contains("WARRANT ISSUE CIVIL")) { Console.WriteLine("  ✓ Matched: WARRANT ISSUE CIVIL"); return "Warrant Civil"; }
        
        // Then check for partial matches
        if (folder.Contains("WARRANT")) { Console.WriteLine("  ✓ Matched partial: WARRANT"); return "Warrant"; }
        if (folder.Contains("DRAFT")) { Console.WriteLine("  ✓ Matched partial: DRAFT"); return "Draft"; }
        if (folder.Contains("DSC")) { Console.WriteLine("  ✓ Matched partial: DSC"); return "DSC"; }
        if (folder.Contains("RFI")) { Console.WriteLine("  ✓ Matched partial: RFI"); return "Information"; }
        if (folder.Contains("INFORMATION")) { Console.WriteLine("  ✓ Matched partial: INFORMATION"); return "Information"; }
        if (folder.Contains("CONSTRUCTION")) { Console.WriteLine("  ✓ Matched partial: CONSTRUCTION"); return "Construction"; }
        if (folder.Contains("TENDER")) { Console.WriteLine("  ✓ Matched partial: TENDER"); return "Tender"; }
        if (folder.Contains("PLANNING")) { Console.WriteLine("  ✓ Matched partial: PLANNING"); return "Planning"; }
        if (folder.Contains("APPROVAL")) { Console.WriteLine("  ✓ Matched partial: APPROVAL"); return "Approval"; }
        if (folder.Contains("FEASIBILITY")) { Console.WriteLine("  ✓ Matched partial: FEASIBILITY"); return "Feasibility"; }
        
        Console.WriteLine("  ❌ No specific purpose match found, checking context...");
        
        // If no specific purpose found in folder name, try to determine from context
        if (folder.Contains("CONNECTION")) { Console.WriteLine("  ✓ Matched context: CONNECTION"); return "Information"; }
        if (folder.Contains("COMMENTS")) { Console.WriteLine("  ✓ Matched context: COMMENTS"); return "Information"; }
        if (folder.Contains("LOADS")) { Console.WriteLine("  ✓ Matched context: LOADS"); return "Information"; }
        if (folder.Contains("REPLACEMENT")) { Console.WriteLine("  ✓ Matched context: REPLACEMENT"); return "Construction"; }
        
        Console.WriteLine("  ⚠️ No matches found, defaulting to Information");
        return "Information"; // Default to Information
    }

    private string DetermineMethodOfIssue(string filePath)
    {
        var folder = Path.GetFileName(Path.GetDirectoryName(filePath))?.ToLower();
        if (folder?.Contains("sharepoint") == true) return "Sharepoint";
        return "Email"; // Default to Email
    }

    private string DetermineIssuedBy(string filePath)
    {
        var folder = Path.GetFileName(Path.GetDirectoryName(filePath))?.ToLower();
        
        // Try to extract initials from folder name
        if (folder?.Contains("chris_davidson") == true) return "CD";
        if (folder?.Contains("chivas") == true) return "CH";
        
        return "MJ"; // Default to MJ
    }

    private string ParseDescription(string fileName)
    {
        try
        {
            // Remove file extension and trim any trailing spaces
            fileName = Path.GetFileNameWithoutExtension(fileName).TrimEnd();

            // Split by hyphen and get the description part
            var parts = fileName.Split('-', StringSplitOptions.RemoveEmptyEntries)
                .Select(p => p.Trim()) // Trim each part
                .ToArray();

            if (parts.Length > 8)
            {
                var descParts = parts.Skip(8).ToList();
                if (descParts.Count > 0 && descParts.Last().Length == 1 && char.IsLetter(descParts.Last()[0]))
                {
                    descParts.RemoveAt(descParts.Count - 1);
                }
                return string.Join(" ", descParts).Replace("_", " ").Trim();
            }

            // If no description found in filename, try to parse from standard naming
            if (parts.Length >= 7)
            {
                var type = parts[4].Trim(); // DR, SK, etc.
                var discipline = parts[5].Trim(); // S, A, etc.
                var category = parts[6].Trim(); // 00, 20, etc.

                // Map common types and categories to descriptions
                var descriptions = new Dictionary<string, string>
                {
                    {"00", "GENERAL"},
                    {"20", "STRUCTURAL"},
                    {"28", "STEELWORK"},
                    {"16", "FOUNDATION"},
                    {"23", "SLAB"},
                };

                if (descriptions.TryGetValue(category, out var categoryDesc))
                {
                    return $"{categoryDesc} {GetDrawingTypeDescription(type)}";
                }
            }

            return "GENERAL ARRANGEMENT";
        }
        catch
        {
            return "GENERAL ARRANGEMENT";
        }
    }

    private string GetDrawingTypeDescription(string type)
    {
        switch (type.ToUpper())
        {
            case "DR": return "DRAWING";
            case "SK": return "SKETCH";
            case "SP": return "SPECIFICATION";
            case "DOCREG": return "DOCUMENT REGISTER";
            default: return type;
        }
    }

    // ISO A-series paper sizes in mm (short edge x long edge)
    private static readonly (string Name, double Width, double Height)[] PaperSizes =
    {
        ("A0", 841, 1189),
        ("A1", 594, 841),
        ("A2", 420, 594),
        ("A3", 297, 420),
        ("A4", 210, 297),
    };

    private string DetermineDrawingSize(string filePath)
    {
        try
        {
            using var document = UglyToad.PdfPig.PdfDocument.Open(filePath);
            if (document.NumberOfPages == 0) return "A";

            var (width, height) = FirstPageMediaBox(document) ?? FirstPageSize(document);
            // Convert points to mm (1 point = 25.4/72 mm)
            var widthMm = width * 25.4 / 72.0;
            var heightMm = height * 25.4 / 72.0;

            // Normalise to portrait (short edge x long edge)
            var shortEdge = Math.Min(widthMm, heightMm);
            var longEdge = Math.Max(widthMm, heightMm);

            // Find closest matching paper size
            string bestMatch = "A";
            double bestDistance = double.MaxValue;

            foreach (var (name, w, h) in PaperSizes)
            {
                var distance = Math.Abs(shortEdge - w) + Math.Abs(longEdge - h);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    bestMatch = name;
                }
            }

            // Only return a match if within reasonable tolerance (20mm total)
            return bestDistance <= 20 ? bestMatch : "A";
        }
        catch
        {
            return "A";
        }
    }

    // GetPage parses the whole drawing (~130 ms per A1 sheet); the MediaBox is all we need.
    private static (double Width, double Height)? FirstPageMediaBox(UglyToad.PdfPig.PdfDocument document)
    {
        IToken? Resolve(IToken? token) =>
            token is IndirectReferenceToken reference ? document.Structure.GetObject(reference.Data)?.Data : token;

        var node = Resolve(document.Structure.Catalog.CatalogDictionary.Data.GetValueOrDefault(NameToken.Pages.Data)) as DictionaryToken;
        ArrayToken? mediaBox = null;
        while (node != null)
        {
            if (Resolve(node.Data.GetValueOrDefault(NameToken.MediaBox.Data)) is ArrayToken box)
                mediaBox = box;
            if (Resolve(node.Data.GetValueOrDefault(NameToken.Kids.Data)) is not ArrayToken { Data.Count: > 0 } kids)
                break;
            node = Resolve(kids.Data[0]) as DictionaryToken;
        }

        if (mediaBox?.Data.Select(Resolve).OfType<NumericToken>().Select(n => n.Double).ToArray() is not { Length: 4 } c)
            return null;
        return (Math.Abs(c[2] - c[0]), Math.Abs(c[3] - c[1]));
    }

    private static (double Width, double Height) FirstPageSize(UglyToad.PdfPig.PdfDocument document)
    {
        var page = document.GetPage(1);
        return (page.Width, page.Height);
    }

    public void ScanDirectory(string directoryPath)
    {
        var storage = ProjectStorage.Load(Path.Combine(directoryPath, "project_data.json"));
        
        foreach (var folder in Directory.GetDirectories(directoryPath))
        {
            var dirInfo = new DirectoryInfo(folder);
            
            // Skip already processed folders that haven't changed
            if (dirInfo.LastWriteTime < storage.LastProcessedDate && 
                storage.Projects.Any(p => p.FolderPath == folder))
            {
                continue;
            }
            
            // Existing processing logic here...
        }
        
        storage.Save(Path.Combine(directoryPath, "project_data.json"));
    }

    object? GetPropertyValue(object obj, string propertyName)
    {
        return obj.GetType().GetProperty(propertyName)?.GetValue(obj);
    }

    /// <summary>
    /// Loads legacy static fields from project_data.json for migration to project_info.json.
    /// This supports backward compatibility with older project files.
    /// </summary>
    private LegacyProjectData? LoadLegacyStaticFields(string storageFilePath)
    {
        try
        {
            if (!File.Exists(storageFilePath)) return null;

            var json = File.ReadAllText(storageFilePath);
            return JsonSerializer.Deserialize<LegacyProjectData>(json);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Helper class to deserialize legacy static fields from old project_data.json format.
    /// </summary>
    private class LegacyProjectData
    {
        public string ProjectNumber { get; set; } = string.Empty;
        public string ProjectName { get; set; } = string.Empty;
        public string Discipline { get; set; } = string.Empty;
        public string RegisterNumber { get; set; } = string.Empty;
        public string ClientNumber { get; set; } = string.Empty;
    }
} 
