param(
    [Parameter(Mandatory = $true)][string] $ContentRoot,
    [Parameter(Mandatory = $true)][string] $Ledger
)

$ErrorActionPreference = 'Stop'
$root = [System.IO.Path]::GetFullPath($ContentRoot).TrimEnd('\', '/') + [System.IO.Path]::DirectorySeparatorChar
$inventory = Get-Content -LiteralPath $Ledger -Raw -Encoding UTF8 | ConvertFrom-Json
$missing = @()
$changed = @()
$members = 0
foreach ($entry in $inventory.entries) {
    if ($entry.family -ne 'release') { continue }
    foreach ($member in $entry.members) {
        if ($member.platform -ne 'windows-x64') { continue }
        $members++
        $path = [System.IO.Path]::GetFullPath((Join-Path $root $entry.path))
        if (-not $path.StartsWith($root, [System.StringComparison]::OrdinalIgnoreCase)) {
            throw "Release member falls outside the content root: $($entry.path)"
        }
        if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
            $missing += $entry.path
            continue
        }
        $sha256 = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant()
        if ($sha256 -ne $member.sha256) {
            $changed += [ordered]@{ path = $entry.path; expected = $member.sha256; actual = $sha256 }
        }
    }
}
if ($members -eq 0) { throw 'The ledger has no windows-x64 release members.' }

$matches = $members - $missing.Count - $changed.Count
[ordered]@{
    platform = 'windows-x64'
    members = $members
    matches = $matches
    missing = $missing
    changed = $changed
} | ConvertTo-Json -Depth 4 -Compress
if ($matches -ne $members) { exit 1 }
