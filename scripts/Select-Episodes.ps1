<#
.SYNOPSIS
    Selects the episodes named by an episode specification from a list of transcript paths or from a transcript directory.

.DESCRIPTION
    The script reads either a list file (-ListFile, one XML path per line) or the Episode *.xml files of a directory
    (-InputDir), keeps the entries whose episode number is named by -Episodes, and writes them to -OutputFile in their
    input order. The episode number is taken from the file name pattern 'Episode NN - '. Entries that do not match the
    pattern are skipped with a warning. The input list is never modified. The output is UTF-8 without BOM with LF line endings.

    -ListFile and -InputDir are mutually exclusive and exactly one of them is required.

    Exit codes: 0 success, 1 invalid -Episodes format or invalid parameters, 2 the selection is empty (-OutputFile is not written).

.PARAMETER ListFile
    Text file with one transcript path per line.

.PARAMETER InputDir
    Directory that holds the Episode *.xml files, read in file name order.

.PARAMETER Episodes
    Comma separated pieces. Each piece is a two digit episode number (NN) or a range (NN-MM). Episode numbers run from 01 to 99
    and a range must not run backwards. Examples: 01-15, 01,03,07-09.

.PARAMETER OutputFile
    Path of the selection list to write.

.EXAMPLE
    ./Select-Episodes.ps1 -ListFile /tmp/changed_files.txt -Episodes 01-15 -OutputFile /tmp/selected_files.txt
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory, ParameterSetName = 'List')]
    [string]$ListFile,

    [Parameter(Mandatory, ParameterSetName = 'Dir')]
    [string]$InputDir,

    [Parameter(Mandatory)]
    [AllowEmptyString()]
    [string]$Episodes,

    [Parameter(Mandatory)]
    [string]$OutputFile
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function ConvertTo-EpisodeSet {
    param(
        [Parameter(Mandatory)]
        [AllowEmptyString()]
        [string]$Specification
    )

    if ([string]::IsNullOrEmpty($Specification)) {
        throw "-Episodes must not be empty. Use a form such as 01-15 or 01,03,07-09."
    }

    $numbers = [System.Collections.Generic.HashSet[int]]::new()

    foreach ($piece in $Specification.Split(',')) {
        if ($piece -match '^(\d{2})$') {
            $first = [int]$Matches[1]
            $last = $first
        } elseif ($piece -match '^(\d{2})-(\d{2})$') {
            $first = [int]$Matches[1]
            $last = [int]$Matches[2]
        } else {
            throw "Invalid piece '$piece' in -Episodes '$Specification'. Each piece must be NN or NN-MM with two digits."
        }

        if ($first -lt 1 -or $last -lt 1) {
            throw "Episode numbers start at 01, but -Episodes '$Specification' contains '$piece'."
        }
        if ($first -gt $last) {
            throw "Range '$piece' in -Episodes '$Specification' runs backwards."
        }

        for ($number = $first; $number -le $last; $number++) {
            $null = $numbers.Add($number)
        }
    }

    return , $numbers
}

try {
    $selectedNumbers = ConvertTo-EpisodeSet -Specification $Episodes

    if ($PSCmdlet.ParameterSetName -eq 'List') {
        if (-not (Test-Path -LiteralPath $ListFile -PathType Leaf)) {
            throw "List file '$ListFile' does not exist."
        }
        $entries = @(Get-Content -LiteralPath $ListFile -Encoding UTF8 | ForEach-Object { $_.Trim() } | Where-Object { $_.Length -gt 0 })
    } else {
        if (-not (Test-Path -LiteralPath $InputDir -PathType Container)) {
            throw "Input directory '$InputDir' does not exist."
        }
        $entries = @(
            Get-ChildItem -LiteralPath $InputDir -File -Filter 'Episode *.xml' |
                Sort-Object -Property Name |
                ForEach-Object { Join-Path $InputDir $_.Name }
        )
    }

    $selected = @()
    foreach ($entry in $entries) {
        $fileName = ($entry -split '[\\/]')[-1]
        if ($fileName -notmatch '^Episode (\d{2}) - ') {
            Write-Warning "Skipped '$entry' because its file name does not match 'Episode NN - '."
            continue
        }
        if ($selectedNumbers.Contains([int]$Matches[1])) {
            $selected += $entry
        }
    }

    if ($selected.Count -eq 0) {
        Write-Host "No episode matches -Episodes '$Episodes'. The output file was not written."
        exit 2
    }

    $fullOutputPath = [System.IO.Path]::GetFullPath($OutputFile)
    $outputDirectory = Split-Path -Parent $fullOutputPath
    if ($outputDirectory -and -not (Test-Path -LiteralPath $outputDirectory -PathType Container)) {
        $null = New-Item -ItemType Directory -Path $outputDirectory -Force
    }

    $text = ($selected -join "`n") + "`n"
    [System.IO.File]::WriteAllText($fullOutputPath, $text, [System.Text.UTF8Encoding]::new($false))

    Write-Host "Selected $($selected.Count) of $($entries.Count) entries for -Episodes '$Episodes'."
    exit 0
} catch {
    [Console]::Error.WriteLine("Select-Episodes failed: $($_.Exception.Message)")
    exit 1
}
