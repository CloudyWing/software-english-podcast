<#
.SYNOPSIS
    Tells which local episode files a GitHub Release already holds, comparing by asset identity instead of by file name.

.DESCRIPTION
    GitHub rewrites an uploaded asset name (a space becomes '.'), so 'Episode 02 - B.mp3' is stored as 'Episode.02.-.B.mp3'
    and an exact name comparison reports it as missing. Both sides are therefore compared by the same normalization that
    Build-Feed.ps1 applies to release asset names (runs of characters outside A-Z, a-z, 0-9, '.', '_' and '-' become one
    '.', consecutive dots collapse, and the extension is compared in lower case). The RSS enclosure address is built with
    that rule too, so a name this script treats as present is the name the feed points at.

    The comparison uses the complete name, including the episode title. An asset 'Episode.05.-.Old.Title.mp3' does not
    stand in for a local 'Episode 05 - New Title.mp3': the local file is reported as missing, so that the file the RSS
    refers to gets uploaded.

    For every local file of -LocalDir with the extension -Extension, in file name order, the script writes one line
    'present<TAB>file name' when the release holds an asset with the same identity and 'missing<TAB>file name' otherwise.
    Output lines are separated by LF on Linux. The release workflow uses this script to decide which carried-over or
    assembled assets still have to be uploaded.

    With -CheckReleaseAssets the comparison runs the other way around. For every asset of -ExistingAssetsFile with the
    extension -Extension, in name order, the script writes 'present<TAB>asset name' when -LocalDir holds a file with the
    same identity and 'missing<TAB>asset name' otherwise. The release workflow uses this to confirm that every asset it
    listed was downloaded.

    Exit codes: 0 success, 1 invalid parameters.

.PARAMETER ExistingAssetsFile
    Text file with one release asset name per line, as printed by 'gh release view --json assets --jq .assets[].name'.

.PARAMETER LocalDir
    Directory whose top level files are checked.

.PARAMETER Extension
    File extension to check, without the dot.

.PARAMETER CheckReleaseAssets
    Reports, for each release asset with the extension, whether -LocalDir holds a file with the same identity. Without
    the switch the script reports, for each local file, whether the release holds an asset with the same identity.

.EXAMPLE
    ./Get-ReleaseAssetPlan.ps1 -ExistingAssetsFile /tmp/existing.txt -LocalDir archive-mp3 -Extension mp3
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string]$ExistingAssetsFile,

    [Parameter(Mandatory)]
    [string]$LocalDir,

    [Parameter(Mandatory)]
    [ValidateSet('mp3', 'vtt')]
    [string]$Extension,

    [switch]$CheckReleaseAssets
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Get-AssetIdentity {
    param(
        [Parameter(Mandatory)]
        [string]$Name
    )

    $normalizedName = [regex]::Replace($Name, '[^A-Za-z0-9._-]+', '.')
    $normalizedName = [regex]::Replace($normalizedName, '\.+', '.')

    if ($normalizedName -match '^(.*)\.([A-Za-z0-9]+)$') {
        return ('{0}.{1}' -f $Matches[1], $Matches[2].ToLowerInvariant())
    }

    return $normalizedName
}

if (-not (Test-Path -LiteralPath $ExistingAssetsFile -PathType Leaf)) {
    [Console]::Error.WriteLine("Existing assets file not found: $ExistingAssetsFile")
    exit 1
}

if (-not (Test-Path -LiteralPath $LocalDir -PathType Container)) {
    [Console]::Error.WriteLine("Local directory not found: $LocalDir")
    exit 1
}

$existingNames = [System.Collections.Generic.List[string]]::new()
$existingIdentities = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
foreach ($line in [System.IO.File]::ReadAllLines((Resolve-Path -LiteralPath $ExistingAssetsFile).Path)) {
    $name = $line.Trim()
    if ($name.Length -gt 0) {
        $existingNames.Add($name)
        $null = $existingIdentities.Add((Get-AssetIdentity -Name $name))
    }
}

$localFiles = @(Get-ChildItem -LiteralPath $LocalDir -File -Filter "*.$Extension" | Sort-Object -Property Name -CaseSensitive)

if ($CheckReleaseAssets) {
    $localIdentities = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
    foreach ($file in $localFiles) {
        $null = $localIdentities.Add((Get-AssetIdentity -Name $file.Name))
    }

    $assetNames = @($existingNames | Where-Object { $_.EndsWith(".$Extension", [System.StringComparison]::OrdinalIgnoreCase) } | Sort-Object -CaseSensitive)
    foreach ($assetName in $assetNames) {
        $state = if ($localIdentities.Contains((Get-AssetIdentity -Name $assetName))) { 'present' } else { 'missing' }
        Write-Output ("{0}`t{1}" -f $state, $assetName)
    }

    exit 0
}

foreach ($file in $localFiles) {
    $state = if ($existingIdentities.Contains((Get-AssetIdentity -Name $file.Name))) { 'present' } else { 'missing' }
    Write-Output ("{0}`t{1}" -f $state, $file.Name)
}

exit 0
