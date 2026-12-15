<#
.SYNOPSIS
    Synthesizes every episode listed in a change list, one episode at a time, without stopping on a failed episode.

.DESCRIPTION
    Each episode is converted by Convert-Podcast.ps1 (or the script given by -ConvertScript). The credentials are read by the
    converter from the TTS_KEY and TTS_REGION environment variables and are never passed on a command line.

    Exit code classification: 0 is pass, 3 is gate-failed (deterministic, outputs are kept, no retry), every other code is failed.
    Only exit codes 1 and 4 are retried, up to -MaxRetry attempts in total. Exit codes 2, 3 and 5 are deterministic and are not retried.
    Retries reuse the same -CacheDir, so cues that were already paid for are not synthesized again.

    A result file is written with one entry per episode. The script exits with 0 only when every episode passed, otherwise 1.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string]$ChangedList,

    [Parameter(Mandatory)]
    [string]$OutputDir,

    [Parameter(Mandatory)]
    [string]$CacheDir,

    [Parameter(Mandatory)]
    [string]$ReportDir,

    [Parameter(Mandatory)]
    [string]$ResultFile,

    [string]$ToolPath,

    [string]$ConvertScript = (Join-Path $PSScriptRoot 'Convert-Podcast.ps1'),

    [ValidateRange(1, 10)]
    [int]$MaxRetry = 3,

    [ValidateRange(0, 3600)]
    [int]$RetryDelaySeconds = 5
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Get-EpisodeStatus {
    param(
        [Parameter(Mandatory)]
        [int]$ExitCode
    )

    switch ($ExitCode) {
        0 { 'pass' }
        3 { 'gate-failed' }
        default { 'failed' }
    }
}

function Get-FailedGates {
    param(
        [Parameter(Mandatory)]
        [string]$ReportPath
    )

    if (-not (Test-Path -LiteralPath $ReportPath -PathType Leaf)) {
        return @()
    }

    try {
        $report = Get-Content -LiteralPath $ReportPath -Raw -Encoding UTF8 | ConvertFrom-Json
        if ($report.PSObject.Properties.Name -contains 'failedGates') {
            return @($report.failedGates)
        }
    } catch {
        Write-Warning "Could not read failed gates from ${ReportPath}: $($_.Exception.Message)"
    }

    return @()
}

function Invoke-EpisodeConversion {
    param(
        [Parameter(Mandatory)]
        [string]$File,

        [Parameter(Mandatory)]
        [string]$BaseName
    )

    $converterArguments = @{
        InputFile  = $File
        OutputFile = Join-Path $OutputDir "$BaseName.mp3"
        VttFile    = Join-Path $OutputDir "$BaseName.vtt"
        ReportFile = Join-Path $ReportDir "$BaseName.report.json"
        CacheDir   = $CacheDir
    }
    if ($ToolPath) {
        $converterArguments['ToolPath'] = $ToolPath
    }

    $global:LASTEXITCODE = 0
    try {
        # The converter output goes to the console only, so the function returns nothing but the exit code.
        & $ConvertScript @converterArguments | Out-Host
        return [int]$global:LASTEXITCODE
    } catch {
        Write-Warning "Converter threw for ${File}: $($_.Exception.Message)"
        return 1
    }
}

foreach ($directory in @($OutputDir, $CacheDir, $ReportDir, (Split-Path -Parent ([System.IO.Path]::GetFullPath($ResultFile))))) {
    if ($directory) {
        $null = New-Item -ItemType Directory -Path $directory -Force
    }
}

$files = @(Get-Content -LiteralPath $ChangedList -Encoding UTF8 | ForEach-Object { $_.Trim() } | Where-Object { $_.Length -gt 0 })
$results = @()

foreach ($file in $files) {
    $baseName = [System.IO.Path]::GetFileNameWithoutExtension($file)
    $episode = if ($baseName -match '^Episode (\d{2}) - ') { $Matches[1] } else { '' }
    $attempts = 0
    $exitCode = 1

    while ($attempts -lt $MaxRetry) {
        $attempts++
        Write-Host "Converting $file (attempt $attempts/$MaxRetry)..."
        $exitCode = Invoke-EpisodeConversion -File $file -BaseName $baseName

        if ($exitCode -notin 1, 4) {
            break
        }
        if ($attempts -lt $MaxRetry) {
            Write-Host "Exit code $exitCode for $file, retrying in $RetryDelaySeconds seconds."
            Start-Sleep -Seconds $RetryDelaySeconds
        }
    }

    $status = Get-EpisodeStatus -ExitCode $exitCode
    $failedGates = Get-FailedGates -ReportPath (Join-Path $ReportDir "$baseName.report.json")
    Write-Host "Result: $baseName exitCode=$exitCode status=$status attempts=$attempts"

    $results += [pscustomobject]@{
        file        = $file
        episode     = $episode
        exitCode    = $exitCode
        attempts    = $attempts
        status      = $status
        failedGates = $failedGates
    }
}

$json = ConvertTo-Json -InputObject @($results) -Depth 5
[System.IO.File]::WriteAllText([System.IO.Path]::GetFullPath($ResultFile), $json, [System.Text.UTF8Encoding]::new($false))

$notPassed = @($results | Where-Object { $_.status -ne 'pass' })
if ($notPassed.Count -gt 0) {
    Write-Host "Episodes that did not pass: $($notPassed.Count) of $($results.Count)"
    exit 1
}

Write-Host "All $($results.Count) episodes passed."
exit 0
