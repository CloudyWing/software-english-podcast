<#
.SYNOPSIS
    Verifies that a podcast cover image meets the cover requirements.

.DESCRIPTION
    The script reads the image size with ffprobe and the pixels with ffmpeg (raw RGBA on a pipe), then prints one PASS or FAIL
    line per check:

      1. The image is square.
      2. The side length is at least 1400 pixels.
      3. The four corner pixels are fully opaque (alpha 255).
      4. The four corner pixels are not white (RGB channels are not all 250 or higher).
      5. In every row with an index of floor(2 * height / 3) or more, each channel of every pixel differs from the leftmost
         pixel of the same row by no more than -Tolerance. This means the lower third holds only the background gradient.

    Exit codes: 0 all checks passed, 1 at least one check failed or the image could not be read.
    ffmpeg and ffprobe must be available on PATH.

.PARAMETER Path
    Path of the image file to verify.

.PARAMETER Tolerance
    Largest allowed per channel difference between a pixel and the leftmost pixel of its row in the lower third. Default 8.

.EXAMPLE
    ./Test-CoverImage.ps1 -Path feed/cover.png
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string]$Path,

    [ValidateRange(0, 255)]
    [int]$Tolerance = 8
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$minimumSide = 1400
$channelCount = 4

if (-not ('CoverImageRowChecker' -as [type])) {
    Add-Type -TypeDefinition @'
public static class CoverImageRowChecker
{
    // Returns the index of the first row (from startRow) that holds a pixel whose channel differs from the leftmost pixel
    // of that row by more than tolerance, or -1 when every row is uniform within tolerance.
    public static int FindFirstNonUniformRow(byte[] data, int width, int height, int startRow, int tolerance)
    {
        int stride = width * 4;
        for (int row = startRow; row < height; row++)
        {
            int rowStart = row * stride;
            for (int x = 1; x < width; x++)
            {
                int offset = rowStart + x * 4;
                for (int c = 0; c < 4; c++)
                {
                    int difference = data[offset + c] - data[rowStart + c];
                    if (difference > tolerance || difference < -tolerance)
                    {
                        return row;
                    }
                }
            }
        }
        return -1;
    }
}
'@
}

$script:failed = $false

function Write-CheckResult {
    param(
        [Parameter(Mandatory)]
        [bool]$Passed,

        [Parameter(Mandatory)]
        [string]$Name,

        [string]$Detail = ''
    )

    $status = if ($Passed) { 'PASS' } else { 'FAIL' }
    $line = "${status}: $Name"
    if ($Detail) {
        $line = "$line ($Detail)"
    }
    Write-Host $line

    if (-not $Passed) {
        $script:failed = $true
    }
}

function Get-ImageSize {
    param(
        [Parameter(Mandatory)]
        [string]$ImagePath
    )

    $output = & ffprobe -v error -select_streams v:0 -show_entries stream=width,height -of csv=p=0:s=x $ImagePath 2>&1
    if ($LASTEXITCODE -ne 0) {
        throw "ffprobe failed with exit code ${LASTEXITCODE}: $output"
    }

    $text = ($output | Out-String).Trim()
    if ($text -notmatch '^(\d+)x(\d+)$') {
        throw "ffprobe returned an unexpected size '$text'."
    }

    return [pscustomobject]@{
        Width  = [int]$Matches[1]
        Height = [int]$Matches[2]
    }
}

function Read-RgbaPixel {
    param(
        [Parameter(Mandatory)]
        [string]$ImagePath
    )

    $startInfo = [System.Diagnostics.ProcessStartInfo]::new('ffmpeg')
    foreach ($argument in @('-v', 'error', '-i', $ImagePath, '-f', 'rawvideo', '-pix_fmt', 'rgba', 'pipe:1')) {
        $startInfo.ArgumentList.Add($argument)
    }
    $startInfo.RedirectStandardOutput = $true
    $startInfo.RedirectStandardError = $true
    $startInfo.UseShellExecute = $false

    $process = [System.Diagnostics.Process]::Start($startInfo)
    try {
        $errorTask = $process.StandardError.ReadToEndAsync()
        $memory = [System.IO.MemoryStream]::new()
        $process.StandardOutput.BaseStream.CopyTo($memory)
        $process.WaitForExit()
        $errorText = $errorTask.GetAwaiter().GetResult()

        if ($process.ExitCode -ne 0) {
            throw "ffmpeg failed with exit code $($process.ExitCode): $errorText"
        }

        return , $memory.ToArray()
    } finally {
        $process.Dispose()
    }
}

try {
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        throw "Image file '$Path' does not exist."
    }

    $size = Get-ImageSize -ImagePath $Path
    $width = $size.Width
    $height = $size.Height

    $data = Read-RgbaPixel -ImagePath $Path
    $expectedLength = [long]$width * $height * $channelCount
    if ($data.Length -ne $expectedLength) {
        throw "ffmpeg returned $($data.Length) bytes but a ${width}x${height} RGBA image needs $expectedLength bytes."
    }
} catch {
    Write-Host "FAIL: image could not be read ($($_.Exception.Message))"
    exit 1
}

Write-CheckResult -Passed ($width -eq $height) -Name 'Image is square' -Detail "${width}x${height}"
Write-CheckResult -Passed (($width -ge $minimumSide) -and ($height -ge $minimumSide)) -Name "Side length is at least $minimumSide" -Detail "${width}x${height}"

$corners = [ordered]@{
    'top-left'     = 0
    'top-right'    = ($width - 1) * $channelCount
    'bottom-left'  = ($height - 1) * $width * $channelCount
    'bottom-right' = (($height - 1) * $width + ($width - 1)) * $channelCount
}

$transparentCorners = @()
$whiteCorners = @()
foreach ($corner in $corners.GetEnumerator()) {
    $offset = $corner.Value
    if ($data[$offset + 3] -ne 255) {
        $transparentCorners += "$($corner.Key) alpha=$($data[$offset + 3])"
    }
    if ($data[$offset] -ge 250 -and $data[$offset + 1] -ge 250 -and $data[$offset + 2] -ge 250) {
        $whiteCorners += "$($corner.Key) rgb=$($data[$offset]),$($data[$offset + 1]),$($data[$offset + 2])"
    }
}

Write-CheckResult -Passed ($transparentCorners.Count -eq 0) -Name 'Corner pixels are opaque (alpha 255)' -Detail ($transparentCorners -join '; ')
Write-CheckResult -Passed ($whiteCorners.Count -eq 0) -Name 'Corner pixels are not white' -Detail ($whiteCorners -join '; ')

$startRow = [int][math]::Floor(2 * $height / 3)
$badRow = [CoverImageRowChecker]::FindFirstNonUniformRow($data, $width, $height, $startRow, $Tolerance)
$lowerDetail = if ($badRow -lt 0) { "rows $startRow-$($height - 1), tolerance $Tolerance" } else { "row $badRow differs from its leftmost pixel by more than $Tolerance" }
Write-CheckResult -Passed ($badRow -lt 0) -Name 'Lower third holds only the background gradient' -Detail $lowerDetail

if ($script:failed) {
    exit 1
}
exit 0
