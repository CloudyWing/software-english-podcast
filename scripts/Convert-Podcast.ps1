<#
.SYNOPSIS
    Synthesizes one Episode SSML XML into an MP3, a WebVTT caption file and a report by running the PodcastSynthesis tool.

.DESCRIPTION
    The script is a thin wrapper. It passes the credentials to the tool through the SPEECH_KEY and SPEECH_REGION
    environment variables, runs the tool, and returns the tool's exit code unchanged. It never deletes any output.

    Tool exit codes: 0 pass, 1 unexpected error, 2 invalid input, 3 validation gate failed (outputs are kept),
    4 synthesis failed, 5 ffmpeg failed.

.PARAMETER ApiKey
    Azure Speech key. Defaults to the TTS_KEY environment variable.

.PARAMETER Region
    Azure Speech region. Defaults to the TTS_REGION environment variable.

.PARAMETER ToolPath
    Path of the published PodcastSynthesis.dll. When the file does not exist the script runs the tool project with dotnet run.

.PARAMETER MaxRequestsPerMinute
    Upper limit of requests sent to Azure within any 60 second window, passed to the tool as --max-requests-per-minute.
    Defaults to the TTS_MAX_REQUESTS_PER_MINUTE environment variable. A blank value passes no option, so the tool does not
    limit the request rate. A non-blank value must be a positive integer, otherwise the script stops before starting the
    tool. The Azure Speech free tier (F0) accepts 20 requests per 60 seconds, so 18 is a suitable value for it.

.EXAMPLE
    ./Convert-Podcast.ps1 -InputFile 'transcripts/Episode 01 - Title.xml' -OutputFile out/ep01.mp3 -VttFile out/ep01.vtt -ReportFile out/ep01.report.json -CacheDir cue-cache -MaxRequestsPerMinute 18 -ToolPath artifacts/podcast-synthesis/PodcastSynthesis.dll
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string]$InputFile,

    [string]$ApiKey = $env:TTS_KEY,

    [string]$Region = $env:TTS_REGION,

    [string]$OutputFile,

    [string]$VttFile,

    [string]$ReportFile,

    [string]$CacheDir,

    [string]$ToolPath,

    [string]$MaxRequestsPerMinute = $env:TTS_MAX_REQUESTS_PER_MINUTE
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$passMaxRequests = -not [string]::IsNullOrWhiteSpace($MaxRequestsPerMinute)
if ($passMaxRequests -and $MaxRequestsPerMinute -notmatch '^[1-9][0-9]*$') {
    throw "MaxRequestsPerMinute must be a positive integer, but was '$MaxRequestsPerMinute'."
}

if (-not $OutputFile) {
    $OutputFile = [System.IO.Path]::ChangeExtension($InputFile, '.mp3')
}
if (-not $VttFile) {
    $VttFile = [System.IO.Path]::ChangeExtension($OutputFile, '.vtt')
}
if (-not $ReportFile) {
    $ReportFile = [System.IO.Path]::ChangeExtension($OutputFile, '.report.json')
}

foreach ($path in @($OutputFile, $VttFile, $ReportFile)) {
    $directory = [System.IO.Path]::GetDirectoryName([System.IO.Path]::GetFullPath($path))
    $null = New-Item -ItemType Directory -Path $directory -Force
}

$toolArguments = @('synthesize', '--input', $InputFile, '--mp3', $OutputFile, '--vtt', $VttFile, '--report', $ReportFile)
if ($CacheDir) {
    $toolArguments += @('--cache-dir', $CacheDir)
}
if ($passMaxRequests) {
    $toolArguments += @('--max-requests-per-minute', $MaxRequestsPerMinute)
}

if ($ToolPath -and (Test-Path -LiteralPath $ToolPath -PathType Leaf)) {
    $command = @('dotnet', $ToolPath) + $toolArguments
} else {
    $projectPath = Join-Path (Join-Path (Split-Path -Parent $PSScriptRoot) 'tools') 'PodcastSynthesis'
    $command = @('dotnet', 'run', '--project', $projectPath, '-c', 'Release', '--') + $toolArguments
}

$previousKey = $env:SPEECH_KEY
$previousRegion = $env:SPEECH_REGION
try {
    $env:SPEECH_KEY = $ApiKey
    $env:SPEECH_REGION = $Region
    Write-Host "Synthesizing: $InputFile"
    & $command[0] @($command[1..($command.Count - 1)])
    $exitCode = $LASTEXITCODE
} finally {
    $env:SPEECH_KEY = $previousKey
    $env:SPEECH_REGION = $previousRegion
}

exit $exitCode
