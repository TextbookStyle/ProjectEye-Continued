[CmdletBinding()]
param([string]$PackageDirectory = 'artifacts/ci/publish')

$ErrorActionPreference = 'Stop'
$version = (Get-Content -LiteralPath (Join-Path $PackageDirectory 'version.txt') -Raw).Trim()
$commit = $env:GITHUB_SHA
$repository = $env:GITHUB_REPOSITORY
if ($version -notmatch '^\d+\.\d+\.\d+$' -or $commit -notmatch '^[a-f0-9]{40}$' -or !$repository) {
    throw 'Invalid build metadata.'
}

function Get-StableCommit {
    $remote = "https://github.com/$repository.git"
    $refs = @(& git ls-remote --tags $remote "refs/tags/$version" "refs/tags/$version^{}")
    if ($LASTEXITCODE -ne 0) { throw "Could not inspect stable tag $version." }
    # The peeled ref follows the annotated tag. Lightweight tags have one ref.
    if ($refs.Count -gt 0) { return ($refs[-1] -split '\s+')[0] }
}

$archive = Join-Path $PackageDirectory 'ProjectEye.zip'
$checksum = Join-Path $PackageDirectory 'ProjectEye.zip.sha256'
$expected = (Get-Content -LiteralPath $checksum -Raw).Trim() -split '\s+'
$actual = (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash
if ($expected[0] -ne $actual) { throw 'Release package checksum mismatch.' }

$stableCommit = Get-StableCommit
if (!$stableCommit) {
    # Creating the ref is atomic when different builds of the same version finish together.
    & gh api --method POST "repos/$repository/git/refs" -f "ref=refs/tags/$version" -f "sha=$commit" 2>$null | Out-Null
    $stableCommit = Get-StableCommit
    if (!$stableCommit) { throw "Could not create stable tag $version." }
}
if ($stableCommit -eq $commit) {
    $tag = $version
    $releaseFlags = @('--verify-tag')
}
else {
    $tag = "$version-ci.$($commit.Substring(0,12))"
    $releaseFlags = @('--prerelease', '--latest=false', '--target', $commit)
}

& gh release view $tag --repo $repository --json tagName 2>$null | Out-Null
if ($LASTEXITCODE -eq 0) {
    Write-Output "Release $tag already exists."
    return
}
$notesPath = Join-Path $PSScriptRoot "../.github/release-notes/$version.md"
$notesFlags = @('--generate-notes')
if ($tag -eq $version -and (Test-Path -LiteralPath $notesPath -PathType Leaf)) {
    $notesFlags = @('--notes-file', $notesPath)
}

& gh release create $tag $archive $checksum --repo $repository --title "ProjectEye(Continued) $tag" @releaseFlags @notesFlags
if ($LASTEXITCODE -ne 0) { throw "Could not publish release $tag." }
