<#
.SYNOPSIS
    Builds the mod and makes the release zip for Nexus Mods and GitHub.

.DESCRIPTION
    Creates dist\FarmingInventoryCounters-<version>.zip containing

        mods\FarmingInventoryCounters\FarmingInventoryCounters.dll
        mods\FarmingInventoryCounters\README.txt     (from docs\release-readme.txt)
        mods\FarmingInventoryCounters\LICENSE.txt

    so extracting it into the game folder installs the mod. The version is read from FarmingInventoryCounters.csproj.
    Nothing from your own game folder (like your settings.json) goes into the zip.

.PARAMETER Publish
    Also create a GitHub release (tag v<version>) with the zip attached and the matching CHANGELOG.md section as the
    release notes. Needs the GitHub CLI (gh), logged in, and the commits already pushed.

.NOTES
    If PowerShell refuses to run this file ("not digitally signed"), run package.cmd instead, or run
    Unblock-File .\package.ps1 once. package.cmd passes its arguments on (package.cmd -Publish), and publish.cmd
    is the same with -Publish already added, for running it with a double-click.

.EXAMPLE
    ./package.ps1

.EXAMPLE
    ./package.ps1 -Publish
#>
param([switch]$Publish)

$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

$name = 'FarmingInventoryCounters'

# The version comes from the project file, so it is only written in one place.
[xml]$project = Get-Content "$name.csproj"
$version = ($project.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
if (-not $version) { throw "No <Version> found in $name.csproj." }

$dist  = Join-Path $PSScriptRoot 'dist'
$build = Join-Path $dist 'build'
$stage = Join-Path $dist 'stage'
$zip   = Join-Path $dist "$name-$version.zip"

if (Test-Path $dist) { Remove-Item $dist -Recurse -Force }
New-Item -ItemType Directory -Path $build | Out-Null
New-Item -ItemType Directory -Path (Join-Path $stage "mods\$name") | Out-Null

# Build into dist\build (not into the game folder), so the zip only gets what the build made.
Write-Host "Building $name $version..."
dotnet build "$name.csproj" -c Release -o $build
if ($LASTEXITCODE -ne 0) { throw 'The build failed.' }

$dll = Join-Path $build "$name.dll"
if (-not (Test-Path $dll)) { throw "The build did not produce $name.dll." }

Copy-Item $dll (Join-Path $stage "mods\$name")

# README.md is written for GitHub (contents, screenshots, build steps), so the README.txt in the zip is a separate plain-text
# file written for people who install the mod. It is saved with Windows line endings, so it also looks right in any Notepad.
$readme = (Get-Content (Join-Path $PSScriptRoot 'docs\release-readme.txt') -Raw) -replace "`r?`n", "`r`n"
[System.IO.File]::WriteAllText((Join-Path $stage "mods\$name\README.txt"), $readme, (New-Object System.Text.UTF8Encoding($false)))
Copy-Item 'LICENSE' (Join-Path $stage "mods\$name\LICENSE.txt")

# The zip is written file by file, with a forward slash in every path (the zip format requires forward slashes; zipping the
# whole folder at once can write backslashes, which some tools then read as one long file name).
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

$zipStream = [System.IO.File]::Open($zip, [System.IO.FileMode]::Create)
try {
    $writer = New-Object System.IO.Compression.ZipArchive($zipStream, [System.IO.Compression.ZipArchiveMode]::Create)
    try {
        Get-ChildItem -Path $stage -Recurse -File | ForEach-Object {
            $entryName = $_.FullName.Substring($stage.Length).TrimStart('\', '/').Replace('\', '/')
            [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
                $writer, $_.FullName, $entryName, [System.IO.Compression.CompressionLevel]::Optimal) | Out-Null
        }
    }
    finally { $writer.Dispose() }
}
finally { $zipStream.Dispose() }

# Check the result: what is inside, and that no path has a backslash.
Write-Host ''
Write-Host "Created $zip"
Write-Host 'Contents:'
$archive = [System.IO.Compression.ZipFile]::OpenRead($zip)
try {
    foreach ($entry in $archive.Entries) {
        Write-Host "  $($entry.FullName)"
        if ($entry.FullName.Contains('\')) { throw "The zip has a path with a backslash: $($entry.FullName)" }
    }
}
finally { $archive.Dispose() }

if ($Publish) {
    if (-not (Get-Command gh -ErrorAction SilentlyContinue)) {
        throw 'Publishing needs the GitHub CLI (gh): https://cli.github.com/'
    }

    # The release notes are the CHANGELOG.md section of this version.
    $notes = "Version $version"
    $changelog = Get-Content 'CHANGELOG.md' -Raw
    $pattern = '(?ms)^## ' + [regex]::Escape($version) + '\s*\r?\n(.*?)(?=^## |\z)'
    if ($changelog -match $pattern) { $notes = $Matches[1].Trim() }
    $notesFile = Join-Path $dist 'release-notes.md'
    [System.IO.File]::WriteAllText($notesFile, $notes, (New-Object System.Text.UTF8Encoding($false)))

    Write-Host ''
    Write-Host "Creating the GitHub release v$version..."
    gh release create "v$version" $zip --title "$name $version" --notes-file $notesFile
    if ($LASTEXITCODE -ne 0) { throw 'Creating the GitHub release failed.' }
}
