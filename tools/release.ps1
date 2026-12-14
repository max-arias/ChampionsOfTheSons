# Cuts a release from main: bumps the version, packages, tags, pushes and publishes a GitHub release with the zip.
#   just release              # bump from the conventional commits since the last release
#   just release minor        # force patch | minor | major
#   just release-dry          # show the version and notes, change nothing
# Bump rules (since the last v* tag, or the last version change in manifest.json before the first tag):
#   feat: -> minor, fix: / perf: -> patch, "!" or "BREAKING CHANGE:" -> major (minor while the version is 0.x).
#   Other types (docs, test, chore, refactor, build...) and non-conventional subjects alone release nothing.
param(
    [ValidateSet('auto', 'patch', 'minor', 'major')][string]$Bump = 'auto',
    [switch]$DryRun,
    [switch]$SkipChecks
)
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
$lastTag = (& git describe --tags --abbrev=0 --match 'v*' 2>$null)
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
    $c = [pscustomobject]@{ Hash = $lines[0].Substring(0, 7); Type = 'other'; Scope = ''; Breaking = $false; Text = $subject }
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
if (& git tag --list $tag) { throw "tag $tag already exists" }

# --- Release notes, grouped.
function Format-Line($c) { $s = if ($c.Scope) { "**$($c.Scope):** " } else { '' }; "- $s$($c.Text) ($($c.Hash))" }
$sections = [ordered]@{
    'Breaking changes' = @($commits | Where-Object Breaking)
    'Features'         = @($commits | Where-Object { $_.Type -eq 'feat' -and -not $_.Breaking })
    'Fixes'            = @($commits | Where-Object { $_.Type -in 'fix', 'perf' -and -not $_.Breaking })
    'Other changes'    = @($commits | Where-Object { $_.Type -notin 'feat', 'fix', 'perf', 'docs', 'test', 'chore', 'ci', 'style', 'build' -and -not $_.Breaking })
}
$notes = New-Object System.Text.StringBuilder
foreach ($name in $sections.Keys) {
    if (-not $sections[$name].Count) { continue }
    [void]$notes.AppendLine("## $name").AppendLine()
    foreach ($c in $sections[$name]) { [void]$notes.AppendLine((Format-Line $c)) }
    [void]$notes.AppendLine()
}
[void]$notes.AppendLine('## Install').AppendLine()
[void]$notes.AppendLine('Needs RedLoader 0.8.6. Extract the zip into the Sons of the Forest folder. Every player (and a dedicated server) needs the same version.')

Write-Host "release: $current -> $next ($level, from $($commits.Count) commit(s) since $baseLabel)"
Write-Host ''
Write-Host $notes.ToString()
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
[void]$notes.AppendLine().AppendLine("SHA-256 of ChampionsOfTheSons-$next.zip: ``$hash``")

Invoke-Git add -- $manifestPath | Out-Null
Invoke-Git commit -q -m "chore(release): $tag" | Out-Null
Invoke-Git tag -a $tag -m "Champions of the Sons $next" | Out-Null
Invoke-Git push --atomic origin main $tag | Out-Null

$notesFile = Join-Path ([System.IO.Path]::GetTempPath()) "cots-release-$next.md"
[System.IO.File]::WriteAllText($notesFile, $notes.ToString())
& gh release create $tag $zip --title "Champions of the Sons $next" --notes-file $notesFile
if ($LASTEXITCODE) { throw "pushed $tag, but creating the GitHub release failed: rerun 'gh release create $tag $zip --notes-file $notesFile'" }
Remove-Item $notesFile
Write-Host "released ${tag}: $zip (sha256 $hash)"
