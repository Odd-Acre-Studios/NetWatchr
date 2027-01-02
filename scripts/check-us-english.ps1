#Requires -Version 7.0
<#
.SYNOPSIS
    Fails when a file in the repository uses a British spelling listed in conventions/us-english-words.txt.

.DESCRIPTION
    Scans every file git tracks or would track (tracked plus untracked-but-not-ignored), with the extensions below,
    for whole-word, case-insensitive matches of the list's "wrong" words. Prints each hit as
    "path:line  wrong -> right" and exits 1 if there are any.

    The script and the word list are shared across Odd Acre Studios repos and kept identical, so nothing in here
    is specific to one engine or repo. Anything under a ThirdParty/ folder is skipped: it isn't ours to correct.

    It refuses to run if the list has fewer entries than $MinimumWordCount. A list that silently lost entries
    would still pass, and a check that has stopped looking is indistinguishable from one that found nothing.

.EXAMPLE
    pwsh scripts/check-us-english.ps1
#>
[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# Raise this when words are added to the list. Never lower it.
$MinimumWordCount = 242

$WordListPath = 'conventions/us-english-words.txt'

$Extensions = @(
    '.cs', '.md', '.asmdef', '.asmref', '.json', '.yml', '.yaml', '.ps1', '.sh',
    '.uxml', '.uss', '.shader', '.hlsl', '.cginc', '.txt'
)

$ExcludedFileNames = @('packages-lock.json')

# The word list names the words; CLAUDE.md may quote them as the rule. Nothing else belongs here: an exemption is
# how a rule quietly stops applying.
$ExemptPaths = @($WordListPath, 'CLAUDE.md')

# Names a third party owns, so they can't be respelled. Each is skipped only exactly as written here (case, parentheses
# and all); the same word anywhere else still fails. Only for a name there is no way around.
$ThirdPartyNames = @(
    'cancelled()' # GitHub Actions' status function, in a workflow's "if".
)

function Get-RepositoryRoot {
    $root = git rev-parse --show-toplevel 2>$null
    if ($LASTEXITCODE -ne 0 -or -not $root) {
        throw 'Not inside a git repository.'
    }
    return $root
}

function Read-WordList {
    param([Parameter(Mandatory)] [string] $Path)

    if (-not (Test-Path -LiteralPath $Path)) {
        throw "Word list not found: $Path"
    }

    $words = [ordered]@{}
    $lineNumber = 0
    foreach ($line in Get-Content -LiteralPath $Path -Encoding utf8) {
        $lineNumber++
        $trimmed = $line.Trim()
        if ($trimmed.Length -eq 0 -or $trimmed.StartsWith('#')) {
            continue
        }

        $parts = $trimmed -split '\s+'
        if ($parts.Count -ne 2) {
            throw "${Path}:${lineNumber}: expected 'wrong right', got '$trimmed'"
        }

        $wrong = $parts[0].ToLowerInvariant()
        if ($words.Contains($wrong)) {
            throw "${Path}:${lineNumber}: '$wrong' is listed twice"
        }
        $words[$wrong] = $parts[1]
    }
    return $words
}

function Get-ScannedFile {
    param([Parameter(Mandatory)] [string] $Root)

    $listed = git -C $Root ls-files --cached --others --exclude-standard -z
    if ($LASTEXITCODE -ne 0) {
        throw 'git ls-files failed.'
    }

    $seen = [System.Collections.Generic.HashSet[string]]::new()
    foreach ($relative in ($listed -split "`0")) {
        if (-not $relative -or -not $seen.Add($relative)) {
            continue
        }
        if ($ExemptPaths -contains $relative) {
            continue
        }
        if ($relative -match '(^|/)ThirdParty/') {
            continue
        }
        $name = [System.IO.Path]::GetFileName($relative)
        if ($ExcludedFileNames -contains $name) {
            continue
        }
        if ($Extensions -notcontains [System.IO.Path]::GetExtension($relative).ToLowerInvariant()) {
            continue
        }
        $full = Join-Path $Root $relative
        # Deleted but still in the index.
        if (-not (Test-Path -LiteralPath $full -PathType Leaf)) {
            continue
        }
        $relative
    }
}

function Find-BritishSpelling {
    param(
        [Parameter(Mandatory)] [string] $Root,
        [Parameter(Mandatory)] [System.Collections.Specialized.OrderedDictionary] $Words
    )

    $alternatives = ($Words.Keys | ForEach-Object { [regex]::Escape($_) }) -join '|'
    $pattern = [regex]::new("\b($alternatives)\b", 'IgnoreCase, Compiled')

    foreach ($relative in Get-ScannedFile -Root $Root) {
        $lineNumber = 0
        foreach ($line in [System.IO.File]::ReadLines((Join-Path $Root $relative))) {
            $lineNumber++
            foreach ($match in $pattern.Matches($line)) {
                $rest = $line.Substring($match.Index)
                if ($ThirdPartyNames | Where-Object { $rest.StartsWith($_, [System.StringComparison]::Ordinal) }) {
                    continue
                }
                $right = $Words[$match.Value.ToLowerInvariant()]
                "${relative}:${lineNumber}  $($match.Value) -> $right"
            }
        }
    }
}

$root = Get-RepositoryRoot
$words = Read-WordList -Path (Join-Path $root $WordListPath)

if ($words.Count -lt $MinimumWordCount) {
    Write-Host "FAIL: $WordListPath has $($words.Count) entries; the floor is $MinimumWordCount." -ForegroundColor Red
    Write-Host 'The list is append-only. Restore the missing entries from git history instead of lowering the floor.'
    exit 1
}

$hits = @(Find-BritishSpelling -Root $root -Words $words)

if ($hits.Count -gt 0) {
    $hits | ForEach-Object { Write-Host $_ }
    Write-Host "FAIL: $($hits.Count) British spelling(s). This repository is US English throughout: code, comments, docs, scripts and commit messages." -ForegroundColor Red
    exit 1
}

Write-Host "US English: OK ($($words.Count) words checked)."
exit 0
