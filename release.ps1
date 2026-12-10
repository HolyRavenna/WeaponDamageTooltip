<#
.SYNOPSIS
  Builds the mod, tags the version from Info.json on main and publishes a GitHub release with the zip.

.DESCRIPTION
  1. Checks: on main, nothing uncommitted, main pushed (local main == origin/main),
     tag v<version> not released yet, gh logged in.
  2. Builds Release; the build packs release\<Name>-<version>.zip and fails if the
     Info.json version differs from <Version> in the project file.
  3. Creates and pushes the tag v<version> on the current commit.
  4. Creates the GitHub release with the zip as its only asset.

  If the tag was pushed but creating the release failed, just run the script again:
  it reuses the tag when it points at the current commit.

  Requires: git, .NET SDK, GitHub CLI (gh) logged in once with "gh auth login".

.PARAMETER Notes
  Release notes text (shown by GitHub and by ModFinder as the changelog).

.PARAMETER NotesFile
  Path to a file with the release notes (Markdown).

.PARAMETER DryRun
  Runs all checks and the build, prints what would be released, and stops before tagging.

.EXAMPLE
  .\release.ps1 -DryRun
.EXAMPLE
  .\release.ps1 -Notes "Fixed the burst number for melee weapons."
.EXAMPLE
  .\release.ps1 -NotesFile .\notes.md
#>
[CmdletBinding()]
param(
  [string]$Notes,
  [string]$NotesFile,
  [switch]$DryRun
)

$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot

function Assert-ExitCode([string]$What) {
  if ($LASTEXITCODE -ne 0) { throw "$What failed (exit code $LASTEXITCODE)." }
}

# Runs a native command whose stderr is discarded. Windows PowerShell 5.1 would otherwise turn
# redirected stderr output into a terminating error under $ErrorActionPreference = 'Stop'.
function Invoke-Quiet([scriptblock]$Block) {
  $previousPreference = $ErrorActionPreference
  $ErrorActionPreference = 'Continue'
  try { & $Block } finally { $ErrorActionPreference = $previousPreference }
}

function Get-GhPath {
  $cmd = Get-Command gh -ErrorAction SilentlyContinue
  if ($cmd) { return $cmd.Source }
  $default = Join-Path $env:ProgramFiles 'GitHub CLI\gh.exe'
  if (Test-Path -LiteralPath $default) { return $default }
  throw 'GitHub CLI (gh) not found. Install it with: winget install --id GitHub.cli -e'
}

# --- Project and version -----------------------------------------------------
$projects = @(Get-ChildItem -Path . -Filter *.csproj)
if ($projects.Count -ne 1) { throw "Expected exactly one .csproj in $PSScriptRoot, found $($projects.Count)." }
$name = $projects[0].BaseName

$info = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'Info.json') -Raw | ConvertFrom-Json
$version = [string]$info.Version
if (-not $version) { throw 'No Version in Info.json.' }
$tag = "v$version"
$zip = Join-Path $PSScriptRoot "release\$name-$version.zip"

Write-Host "Releasing $name $version (tag $tag)" -ForegroundColor Cyan

# --- Git checks --------------------------------------------------------------
$branch = (git rev-parse --abbrev-ref HEAD).Trim(); Assert-ExitCode 'git rev-parse'
if ($branch -ne 'main') { throw "Releases are made from main, but the current branch is '$branch'." }

$dirty = git status --porcelain; Assert-ExitCode 'git status'
if ($dirty) { throw "There are uncommitted changes. Commit or stash them first:`n$($dirty -join "`n")" }

Invoke-Quiet { git fetch origin --tags --quiet }; Assert-ExitCode 'git fetch'
$head = (git rev-parse HEAD).Trim()
$remoteMain = (git rev-parse origin/main).Trim(); Assert-ExitCode 'git rev-parse origin/main'
if ($head -ne $remoteMain) { throw 'Local main and origin/main differ. Push (or pull) first so the release matches GitHub.' }

$gh = $null
$tagExists = [bool](git tag --list $tag)
$reuseTag = $false
if ($tagExists) {
  $tagCommit = (git rev-parse "$tag^{commit}").Trim()
  if ($tagCommit -ne $head) { throw "Tag $tag already exists on another commit. Bump the version in Info.json and the .csproj." }
  $gh = Get-GhPath
  Invoke-Quiet { & $gh release view $tag *> $null }
  if ($LASTEXITCODE -eq 0) { throw "Release $tag already exists on GitHub. Bump the version in Info.json and the .csproj." }
  $reuseTag = $true
  Write-Host "Tag $tag already points at this commit; only the GitHub release will be created." -ForegroundColor Yellow
}

if (-not $DryRun) {
  if (-not $gh) { $gh = Get-GhPath }
  Invoke-Quiet { & $gh auth status *> $null }
  if ($LASTEXITCODE -ne 0) { throw 'GitHub CLI is not logged in. Run "gh auth login" once.' }
}

# --- Build (also packs the zip) ----------------------------------------------
dotnet build -c Release -nologo -v q -p:InstallMod=false
Assert-ExitCode 'dotnet build'
if (-not (Test-Path -LiteralPath $zip)) { throw "Build succeeded but $zip was not created." }

# --- Release notes -----------------------------------------------------------
if ($NotesFile) {
  # Windows PowerShell 5.1 would read a UTF-8 file without BOM as ANSI and garble e.g. umlauts.
  $notesText = Get-Content -LiteralPath $NotesFile -Raw -Encoding UTF8
} elseif ($Notes) {
  $notesText = $Notes
} else {
  # Default: commit subjects since the previous tag.
  $previous = Invoke-Quiet { git describe --tags --abbrev=0 "HEAD^" 2>$null }
  if ($LASTEXITCODE -eq 0 -and $previous) {
    $log = git log "$($previous.Trim())..HEAD" --pretty=format:'- %s'
  } else {
    $log = git log --pretty=format:'- %s'
  }
  $notesText = ($log -join "`n")
}
if (-not $notesText) { $notesText = "$name $version" }

Write-Host ''
Write-Host "Zip:   $zip"
Write-Host "Tag:   $tag on $($head.Substring(0, 7))"
Write-Host 'Notes:'
Write-Host $notesText
Write-Host ''

if ($DryRun) {
  Write-Host 'Dry run: nothing was tagged, pushed or published.' -ForegroundColor Yellow
  return
}

# --- Tag and publish ---------------------------------------------------------
if (-not $reuseTag) {
  git tag -a $tag -m "$name $version"; Assert-ExitCode 'git tag'
}
# git reports progress on stderr even on success; see Invoke-Quiet.
Invoke-Quiet { git push --quiet origin $tag }; Assert-ExitCode 'git push of the tag'

$notesPath = [System.IO.Path]::GetTempFileName()
try {
  [System.IO.File]::WriteAllText($notesPath, $notesText, (New-Object System.Text.UTF8Encoding($false)))
  Invoke-Quiet { & $gh release create $tag $zip --verify-tag --title "$name $version" --notes-file $notesPath }
  Assert-ExitCode 'gh release create'
} finally {
  Remove-Item -LiteralPath $notesPath -ErrorAction SilentlyContinue
}

Write-Host "Released $name $version." -ForegroundColor Green
