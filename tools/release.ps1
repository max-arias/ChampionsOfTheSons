# Cuts a release from main: bumps the version, packages, tags, pushes and publishes a GitHub release with the zip.
#   just release              # bump from the conventional commits since the last release
#   just release minor        # force patch | minor | major
#   just release-dry          # show the version and notes, change nothing
# Bump rules (since the last v* tag, or the last version change in manifest.json before the first tag):
#   feat: -> minor, fix: / perf: -> patch, "!" or "BREAKING CHANGE:" -> major (minor while the version is 0.x).
#   Other types (docs, test, chore, refactor, build...) and non-conventional subjects alone release nothing.
# Release notes: docs/release-notes/next.md when it exists (written for players, grouped by area; the release commit renames
# it to docs/release-notes/vX.Y.Z.md). Without it, notes are built from the commits: grouped by scope as an area, one entry
# per "- " bullet of a commit body (else its subject), without hashes, ticket ids or trailers.
param(
    [ValidateSet('auto', 'patch', 'minor', 'major')][string]$Bump = 'auto',
    [switch]$DryRun,
    [switch]$SkipChecks,
    # Dry run only: preview the notes from another tag (e.g. -Since v0.4.0 to see how a past release would read).
    [string]$Since
)
if ($Since -and -not $DryRun) { throw '-Since is for dry runs only' }
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
Set-Location $root
$manifestPath = 'src/ChampionsOfTheSons.Mod/manifest.json'

function Invoke-Git { $out = & git @args; if ($LASTEXITCODE) { throw "git $($args -join ' ') failed" }; $out }

# --- Preconditions: main, clean, in step with origin.
$branch = (Invoke-Git rev-parse --abbrev-ref HEAD).Trim()
$dirty = Invoke-Git status --porcelain
Invoke-Git fetch origin --tags --quiet | Out-Null
$behind = [int](Invoke-Git rev-list --count 'HEAD..origin/main')
$problems = @()
if ($branch -ne 'main') { $problems += "on branch '$branch', not main" }
if ($dirty) { $problems += 'uncommitted changes' }
if ($behind -gt 0) { $problems += "$behind commit(s) behind origin/main (pull first)" }
if ($problems -and -not $DryRun) { throw "can't release: $($problems -join '; ')" }
foreach ($p in $problems) { Write-Warning "$p (ignored for a dry run)" }

# --- Where the last release was.
$current = (Get-Content $manifestPath -Raw | ConvertFrom-Json).version
if ($current -notmatch '^(\d+)\.(\d+)\.(\d+)$') { throw "manifest version '$current' is not plain semver" }
$lastTag = if ($Since) { $Since } else { (& git describe --tags --abbrev=0 --match 'v*' 2>$null) }
if ($LASTEXITCODE -or -not $lastTag) {
    $lastTag = $null
    $base = (Invoke-Git log -1 --format=%H -G '"version"' -- $manifestPath).Trim()
    $baseLabel = "last version change ($($base.Substring(0, 7)), $current)"
} else {
    $base = $lastTag.Trim()
    $baseLabel = $base
}

# --- Commits since then, read as conventional commits.
$sep = '<<<cots-commit>>>'
$raw = (Invoke-Git log "$base..HEAD" --format="%H%n%s%n%b$sep") -join "`n"
$commits = foreach ($chunk in ($raw -split [regex]::Escape($sep))) {
    $lines = $chunk.Trim() -split "`n"
    if ($lines.Count -lt 2) { continue }
    $subject = $lines[1].Trim()
    $body = ($lines | Select-Object -Skip 2) -join "`n"
    if ($subject -match '^chore\(release\)') { continue }
    $c = [pscustomobject]@{ Hash = $lines[0].Substring(0, 7); Type = 'other'; Scope = ''; Breaking = $false; Text = $subject; Body = $body }
    if ($subject -match '^(?<type>[a-z]+)(\((?<scope>[^)]+)\))?(?<bang>!)?:\s*(?<text>.+)$') {
        $c.Type = $Matches.type; $c.Scope = $Matches.scope; $c.Text = $Matches.text; $c.Breaking = [bool]$Matches.bang
    }
    if ($body -match '(?m)^BREAKING[ -]CHANGE:') { $c.Breaking = $true }
    $c
}
if (-not $commits) { throw "nothing to release: no commits since $baseLabel" }

# --- The bump.
$null = $current -match '^(\d+)\.(\d+)\.(\d+)$'
$major = [int]$Matches[1]; $minor = [int]$Matches[2]; $patch = [int]$Matches[3]
$level = $Bump
if ($Bump -eq 'auto') {
    $level = if ($commits | Where-Object Breaking) { 'major' }
             elseif ($commits | Where-Object Type -eq 'feat') { 'minor' }
             elseif ($commits | Where-Object { $_.Type -in 'fix', 'perf' }) { 'patch' }
             else { $null }
    if (-not $level) { throw "nothing to release: no feat/fix/perf commits since $baseLabel (pass a bump to force one: just release patch)" }
    if ($level -eq 'major' -and $major -eq 0) { $level = 'minor' } # 0.x: breaking changes bump the minor
}
$next = switch ($level) {
    'major' { "$($major + 1).0.0" }
    'minor' { "$major.$($minor + 1).0" }
    'patch' { "$major.$minor.$($patch + 1)" }
}
$tag = "v$next"
if ((& git tag --list $tag) -and -not $Since) { throw "tag $tag already exists" }

# --- Release notes: the hand-written file, else built from the commits.
$notesDir = 'docs/release-notes'
$nextNotes = Join-Path $notesDir 'next.md'
$areaNames = @{
    hud = 'HUD'; ui = 'Interface'; inventory = 'Inventory'; host = 'Host settings'; qol = 'Quality of life'; spells = 'Spells'
    weapons = 'Weapons'; items = 'Items'; perks = 'Perks'; enemies = 'Enemies'; coop = 'Co-op'; net = 'Co-op'; sheet = 'Character sheet'
    pad = 'Gamepad'; gamepad = 'Gamepad'; loot = 'Loot'; world = 'World'; audio = 'Audio'; text = 'Translations'
}
function Clean-Text([string]$t) {
    $t = [regex]::Replace($t, '\s*\((COS-\d+)(,\s*COS-\d+)*\)', '')       # "(COS-12, COS-13)"
    $t = [regex]::Replace($t, '^(COS-\d+)(,\s*COS-\d+)*\s*:\s*', '')     # "COS-12: ..."
    $t = [regex]::Replace($t, '\s*\(\s*\)', '')
    $t = ($t -replace '\s+', ' ').Trim()
    if ($t) { $t = $t.Substring(0, 1).ToUpperInvariant() + $t.Substring(1) }
    if ($t -and $t -notmatch '[.!?:]$') { $t += '.' }
    $t
}
function Get-Entries($c) {
    # A body's "- " bullets (continuation lines joined) are the entries; trailers and plain paragraphs are left out.
    $items = @(); $cur = $null
    foreach ($line in ($c.Body -split "`n")) {
        if ($line -match '^[A-Za-z-]+:\s' -and $line -match '^(Co-Authored-By|Signed-off-by|BREAKING[ -]CHANGE)') { break }
        if ($line -match '^\s*[-*]\s+(.*)$') { if ($cur) { $items += $cur }; $cur = $Matches[1] }
        elseif ($cur -and $line -match '^\s+\S') { $cur += ' ' + $line.Trim() }
        elseif ($cur) { $items += $cur; $cur = $null }
    }
    if ($cur) { $items += $cur }
    # A fix told by its subject alone reads as one ("Fixed: bag filter hides other items."); body bullets say what changed.
    if (-not $items) { $items = @($(if ($c.Type -in 'fix', 'perf') { 'Fixed: ' + $c.Text } else { $c.Text })) }
    $items | ForEach-Object { Clean-Text $_ } | Where-Object { $_ }
}
$notesSource = $nextNotes
if (Test-Path $nextNotes) {
    $notesText = (Get-Content $nextNotes -Raw).Trim() + "`n"
} else {
    $notesSource = 'commits (no docs/release-notes/next.md)'
    $shown = @($commits | Where-Object { $_.Breaking -or $_.Type -in 'feat', 'fix', 'perf' })
    $notes = New-Object System.Text.StringBuilder
    $breaking = @($shown | Where-Object Breaking)
    if ($breaking) {
        [void]$notes.AppendLine('## Breaking changes').AppendLine()
        foreach ($c in $breaking) { foreach ($e in Get-Entries $c) { [void]$notes.AppendLine("- $e") } }
        [void]$notes.AppendLine()
    }
    [void]$notes.AppendLine("## What's new").AppendLine()
    $areas = [ordered]@{}
    foreach ($c in ($shown | Where-Object { -not $_.Breaking })) {
        $key = if ($c.Scope) { $c.Scope.ToLowerInvariant() } else { '' }
        $area = if ($areaNames.ContainsKey($key)) { $areaNames[$key] } elseif ($key) { (Get-Culture).TextInfo.ToTitleCase($key) } else { 'General' }
        if (-not $areas.Contains($area)) { $areas[$area] = New-Object System.Collections.ArrayList }
        foreach ($e in Get-Entries $c) { [void]$areas[$area].Add($e) }
    }
    foreach ($area in ($areas.Keys | Sort-Object { if ($_ -eq 'General') { 1 } else { 0 } }, { $_ })) {
        [void]$notes.AppendLine("### $area")
        foreach ($e in $areas[$area]) { [void]$notes.AppendLine("- $e") }
        [void]$notes.AppendLine()
    }
    $notesText = $notes.ToString()
}

Write-Host "release: $current -> $next ($level, from $($commits.Count) commit(s) since $baseLabel)"
Write-Host "notes: $notesSource"
Write-Host ''
Write-Host $notesText
if ($DryRun) { Write-Host 'dry run: nothing changed'; return }

# --- Bump, package, commit, tag, push, publish.
$text = Get-Content $manifestPath -Raw
$bumped = [regex]::Replace($text, '("version"\s*:\s*")[^"]+(")', "`${1}$next`${2}", 1)
[System.IO.File]::WriteAllText((Join-Path $root $manifestPath), $bumped)
try {
    & (Join-Path $PSScriptRoot 'package-release.ps1') -SkipChecks:$SkipChecks
    if ($LASTEXITCODE) { throw 'packaging failed' }
} catch {
    Invoke-Git checkout -- $manifestPath | Out-Null
    throw "packaging failed, version left at $current`: $_"
}
$zip = Join-Path $root "dist/ChampionsOfTheSons-$next.zip"
if (-not (Test-Path $zip)) { throw "no zip at $zip" }
$hash = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant()

Invoke-Git add -- $manifestPath | Out-Null
if (Test-Path $nextNotes) {
    # The hand-written notes stay in the repo under their version.
    Invoke-Git mv -- $nextNotes (Join-Path $notesDir "$tag.md") | Out-Null
}
Invoke-Git commit -q -m "chore(release): $tag" | Out-Null
Invoke-Git tag -a $tag -m "Champions of the Sons $next" | Out-Null
Invoke-Git push --atomic origin main $tag | Out-Null

$notesFile = Join-Path ([System.IO.Path]::GetTempPath()) "cots-release-$next.md"
[System.IO.File]::WriteAllText($notesFile, $notesText)
& gh release create $tag $zip --title "Champions of the Sons $next" --notes-file $notesFile
if ($LASTEXITCODE) { throw "pushed $tag, but creating the GitHub release failed: rerun 'gh release create $tag $zip --notes-file $notesFile'" }
Remove-Item $notesFile
Write-Host "released ${tag}: $zip (sha256 $hash)"
