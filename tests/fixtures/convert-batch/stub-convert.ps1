<#
.SYNOPSIS
    Test double for Convert-Podcast.ps1. It exits with the code that exit-map.json assigns to the episode number.
    Exit codes 0 and 3 write the mp3, vtt and report files, every other code writes none of them.
    It also writes one line to the success output stream, as a converter does when the synthesis tool prints to standard output.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string]$InputFile,

    [string]$ApiKey,

    [string]$Region,

    [string]$OutputFile,

    [string]$VttFile,

    [string]$ReportFile,

    [string]$CacheDir,

    [string]$ToolPath
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$episode = if ((Split-Path -Leaf $InputFile) -match '^Episode (\d{2}) - ') { $Matches[1] } else { throw "Unexpected input name: $InputFile" }
$exitMap = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'exit-map.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$code = [int]$exitMap.$episode

Write-Output "stub-convert: episode $episode"

if ($code -in 0, 3) {
    [System.IO.File]::WriteAllText($OutputFile, 'stub-mp3')
    [System.IO.File]::WriteAllText($VttFile, "WEBVTT`n`n1`n00:00:00.000 --> 00:00:01.000`nstub`n`n")
    $failedGates = if ($code -eq 3) { @('A3') } else { @() }
    $report = [ordered]@{ status = $(if ($code -eq 0) { 'pass' } else { 'gate-failed' }); exitCode = $code; failedGates = $failedGates }
    [System.IO.File]::WriteAllText($ReportFile, ($report | ConvertTo-Json -Depth 3))
}

exit $code
