<#
Ships Drawing Register through Velopack to GitHub: bump, test, commit, push, publish, pack, upload, verify.
  pwsh tools/release/Release.ps1 -Version 1.7.2 -Notes "What users will notice"
  pwsh tools/release/Release.ps1 -Version 1.7.2 -Notes "..." -DryRun   # builds and packs locally, changes nothing remote
Installed users auto-update from the public release, so every gate below stops the script rather than warning.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version,
    [Parameter(Mandatory)][string]$Notes,
    [switch]$DryRun
)

$ErrorActionPreference = 'Stop'
$repo = 'kyle93afc/drawingregisterMJ'
$repoUrl = "https://github.com/$repo"
$tag = "v$Version"
$csproj = 'DrawingRegister.App/DrawingRegister.App.csproj'

function Fail([string]$why) { throw "release ${tag}: $why" }
function Run([string]$exe) {
    & $exe @args
    if ($LASTEXITCODE -ne 0) { Fail "'$exe $args' exited $LASTEXITCODE" }
}

Set-Location (git -C $PSScriptRoot rev-parse --show-toplevel)

# Preflight: right branch, clean tree, in sync with GitHub, version strictly newer than the public one.
$gate = { param($ok, $why) if (-not $ok) { if ($DryRun) { Write-Warning $why } else { Fail $why } } }
& $gate ((git branch --show-current) -eq 'working-version') 'ship from working-version'
& $gate (-not (git status --porcelain --untracked-files=no)) 'commit or set aside tracked changes first'
Run git fetch origin working-version --tags --quiet
& $gate ((git rev-parse HEAD) -eq (git rev-parse origin/working-version)) 'HEAD must equal origin/working-version'

$released = git ls-remote --tags --refs origin 'v*' |
    ForEach-Object { ($_ -split 'refs/tags/v')[1] } |
    Where-Object { $_ -match '^\d+\.\d+\.\d+$' } |
    Sort-Object { [version]$_ }
$previous = $released | Select-Object -Last 1
if ($released -contains $Version) { Fail "$tag already exists on GitHub" }
if ($previous -and [version]$Version -le [version]$previous) { Fail "$Version is not newer than released v$previous" }
Write-Host "Releasing $previous -> $Version"

# The csproj <Version> is the only version in source: window title, About box and assembly versions derive from it.
$text = Get-Content $csproj -Raw
$bumped = $text -replace '<Version>[^<]*</Version>', "<Version>$Version</Version>"
if ($bumped -ne $text) { [IO.File]::WriteAllText((Resolve-Path $csproj), $bumped) }

try {
    Run dotnet test drawingregisterMJ.sln -c Release

    if (-not $DryRun -and $bumped -ne $text) {
        Run git add $csproj
        Run git commit -m "release: $tag - $Notes"
        Run git push origin working-version
    }
    $commit = git rev-parse HEAD

    Remove-Item publish -Recurse -Force -ErrorAction SilentlyContinue
    Run dotnet publish DrawingRegister.App -c Release --self-contained -r win-x64 -o ./publish

    if (-not $DryRun) {
        . "$PSScriptRoot/Import-ReleaseEnvironment.ps1"
        Run gh auth status
    }
    $token = if ($env:GITHUB_TOKEN) { @('--token', $env:GITHUB_TOKEN) } else { @() }

    # The previous full package must sit in Releases/ or vpk cannot build the delta.
    Run vpk -x download github --repoUrl $repoUrl @token -o Releases
    Run vpk -x pack --packId DrawingRegister --packVersion $Version --packDir ./publish --mainExe DrawingRegister.App.exe -o Releases

    $full = Get-Item "Releases/DrawingRegister-$Version-full.nupkg"
    if ($full.Length -lt 60MB) { Fail "full package is $([int]($full.Length / 1MB)) MB; a self-contained win-x64 build is ~80 MB" }
    if (-not (Test-Path "Releases/DrawingRegister-$Version-delta.nupkg")) { Fail 'no delta package was produced' }
    if ($DryRun) { Write-Host "Dry run OK: packed $Version in Releases/. Nothing was committed, pushed or uploaded."; return }

    Run vpk -x upload github --repoUrl $repoUrl --token $env:GITHUB_TOKEN -o Releases --publish --tag $tag --releaseName $tag --targetCommitish $commit
    Run gh release edit $tag --repo $repo --draft=false --latest --title $tag --notes $Notes

    $assets = (gh release view $tag --repo $repo --json assets | ConvertFrom-Json).assets.name
    $missing = @("DrawingRegister-$Version-full.nupkg", "DrawingRegister-$Version-delta.nupkg", 'RELEASES',
        'releases.win.json', 'DrawingRegister-win-Setup.exe', 'DrawingRegister-win-Portable.zip') |
        Where-Object { $_ -notin $assets }
    if ($missing) { Fail "release is missing assets: $($missing -join ', ')" }

    $tagged = (git ls-remote origin "refs/tags/$tag") -split '\s' | Select-Object -First 1
    if ($tagged -ne $commit) { Fail "tag $tag points at $tagged, expected $commit" }

    Run powershell -ExecutionPolicy Bypass -File "$PSScriptRoot/Verify-UpdateFeed.ps1" -PreviousVersion $previous -ExpectedVersion $Version
    Write-Host "Released $tag. Installed $previous users are offered $Version."
}
finally {
    if ($DryRun -and $bumped -ne $text) { [IO.File]::WriteAllText((Resolve-Path $csproj), $text) }
}
