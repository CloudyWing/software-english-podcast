#Requires -Version 7.0
<#
.SYNOPSIS
    Uploads the WebVTT caption track to the YouTube video of each podcast episode and deletes the older videos of the same episode.

.DESCRIPTION
    The script reads the published RSS feed, compares the content version in every item guid (sep-episode-NN-<8 hex>)
    with the sync state file, and synchronizes the episodes whose version changed or whose old videos are still waiting
    to be deleted. Episodes that are up to date cost no YouTube API call. When every episode is up to date the script
    does not even request an access token.

    For an episode to synchronize, the script
      1. lists the channel videos once per run,
      2. picks the current video: title 'Episode N - ...' and a description line 'content-version: <version>'
         (the newest one when several exist),
      3. requires the current video to be public,
      4. reuses the existing zh-TW caption track or uploads the VTT named by podcast:transcript (captions.insert),
      5. deletes the other videos of the same episode whose description has no marker or a different marker and that were
         published before the current video (videos.delete), only after steps 3 and 4 succeeded. A video that is not older
         than the current one is kept and reported as a warning,
      6. writes the state file.

    The script never uploads videos (no video creation call exists in it). The only HTTP exit for YouTube is Invoke-YouTubeApi, which counts every call
    and its quota cost. A request that is sent again after a transient failure (no response, 429, 5xx) is charged its
    quota cost again.

    Modes:
      sync        Default. Synchronizes the episodes described above.
      verify      Read only. Lists the video count, public state and caption track count of every episode and exits
                  with 1 when any episode is not exactly one public video with one caption track. Captions that YouTube
                  generates automatically (trackKind ASR) are not counted.
      auth-check  Calls channels.list once (1 quota unit) and prints the channel title.

    -FixtureDir switches to the offline plan mode. The feed, the channel videos and the caption tracks are read from
    the JSON files in that directory, nothing is sent to the network, write calls are only printed as PLAN lines, and the
    state file is written as if the plan had succeeded. -WhatIf is the online counterpart: read calls are real, write
    calls are only printed, and the state file is not written.

    Secrets (environment variables, online mode only): YOUTUBE_CLIENT_ID, YOUTUBE_CLIENT_SECRET, YOUTUBE_REFRESH_TOKEN.
    OAuth scope: https://www.googleapis.com/auth/youtube.force-ssl.

    Exit codes: 0 success (including 'quota budget reached' and 'quota exceeded', which stop the run with a warning),
    1 any error: invalid feed, authentication failure, or at least one episode that could not be synchronized
    (non-public current video, unavailable VTT, failed caption upload, failed verify check).

.PARAMETER FeedUrl
    Published RSS feed that defines the expected state.

.PARAMETER StateFile
    Path of the sync state file (youtube-sync-state.v1). A missing file means an empty state. In -FixtureDir mode a missing
    file is seeded from state.json in the fixture directory when that file exists; the fixture file is never modified.

.PARAMETER QuotaBudget
    Quota units the run may spend. Before an episode starts, its worst case cost (captions.list, captions.insert and one
    videos.delete per stale video) is added to the units already spent. When the sum exceeds the budget, the remaining
    episodes are left for the next run and the exit code stays 0.

.PARAMETER Mode
    sync, verify or auth-check.

.PARAMETER FixtureDir
    Directory with rss.xml, videos.json, captions.json, optional state.json and optional vtt-unavailable.json
    (array of two digit episode numbers whose VTT download fails).

.EXAMPLE
    ./Sync-YouTubeCaptions.ps1 -FixtureDir tests/fixtures/youtube-sync/case-pending -StateFile ./state.json

.EXAMPLE
    ./Sync-YouTubeCaptions.ps1 -Mode sync -StateFile state/youtube-sync-state.json
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [ValidatePattern('^https://')]
    [string]$FeedUrl = 'https://cloudywing.github.io/software-english-podcast/rss.xml',

    [string]$StateFile = 'state/youtube-sync-state.json',

    [ValidateRange(1, 1000000)]
    [int]$QuotaBudget = 8000,

    [ValidateSet('sync', 'verify', 'auth-check')]
    [string]$Mode = 'sync',

    [string]$FixtureDir
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

class YouTubeApiException : System.Exception {
    # Kind: Auth, Quota, NotFound or Http.
    [string]$Kind
    [int]$StatusCode

    YouTubeApiException([string]$kind, [int]$statusCode, [string]$message) : base($message) {
        $this.Kind = $kind
        $this.StatusCode = $statusCode
    }
}

$script:ExpectedEpisodeCount = 30
$script:StateSchema = 'youtube-sync-state.v1'
$script:CaptionLanguage = 'zh-TW'
$script:CaptionName = 'Software English Podcast'
$script:PodcastNamespace = 'https://podcastindex.org/namespace/1.0'

# Quota units per method, from "Quota cost for specific API requests" in the YouTube Data API documentation
# (channels.list, playlistItems.list and videos.list 1; captions.list 50; captions.insert 400; videos.delete 50).
$script:QuotaCost = @{
    'channels.list'      = 1
    'playlistItems.list' = 1
    'videos.list'        = 1
    'captions.list'      = 50
    'captions.insert'    = 400
    'videos.delete'      = 50
}
$script:WriteEndpoints = @('captions.insert', 'videos.delete')
$script:ApiBase = 'https://www.googleapis.com/youtube/v3'
$script:UploadBase = 'https://www.googleapis.com/upload/youtube/v3'

$script:IsFixture = -not [string]::IsNullOrWhiteSpace($FixtureDir)
$script:WhatIfMode = [bool]$WhatIfPreference
$script:TotalCalls = 0
$script:WriteCalls = 0
$script:QuotaUsed = 0
$script:HadError = $false
$script:AccessToken = $null
$script:Fixture = @{}

function Write-ErrorLine {
    param([Parameter(Mandatory)][string]$Message)

    $script:HadError = $true
    Write-Host "ERROR: $Message"
}

function Read-JsonFile {
    param([Parameter(Mandatory)][string]$Path)

    $text = [System.IO.File]::ReadAllText($Path, [System.Text.UTF8Encoding]::new($false))
    ConvertFrom-Json -InputObject $text -AsHashtable
}

function ConvertTo-Timestamp {
    # ConvertFrom-Json turns ISO 8601 strings into DateTime values, so both forms are accepted.
    param([Parameter(Mandatory)][AllowNull()][object]$Value)

    if ($Value -is [DateTime]) {
        return [DateTimeOffset]::new($Value.ToUniversalTime(), [TimeSpan]::Zero)
    }
    [DateTimeOffset]::Parse([string]$Value, [System.Globalization.CultureInfo]::InvariantCulture)
}

function Import-Fixture {
    $directory = (Resolve-Path -LiteralPath $FixtureDir).Path
    foreach ($name in @('rss.xml', 'videos.json', 'captions.json')) {
        if (-not (Test-Path -LiteralPath (Join-Path $directory $name) -PathType Leaf)) {
            throw "Fixture file '$name' is missing in '$directory'."
        }
    }

    $script:Fixture = @{
        Directory = $directory
        Videos = @(Read-JsonFile -Path (Join-Path $directory 'videos.json'))
        Captions = Read-JsonFile -Path (Join-Path $directory 'captions.json')
        VttUnavailable = @()
    }

    $unavailablePath = Join-Path $directory 'vtt-unavailable.json'
    if (Test-Path -LiteralPath $unavailablePath -PathType Leaf) {
        $script:Fixture.VttUnavailable = @(Read-JsonFile -Path $unavailablePath)
    }
}

function Get-FixtureResponse {
    param(
        [Parameter(Mandatory)][string]$Endpoint,
        [hashtable]$Query = @{},
        [string]$Description = ''
    )

    switch ($Endpoint) {
        'channels.list' {
            return @{
                items = @(
                    @{
                        id = 'UCFIXTURE'
                        snippet = @{ title = 'Fixture Channel' }
                        contentDetails = @{ relatedPlaylists = @{ uploads = 'UUFIXTURE' } }
                    }
                )
            }
        }
        'playlistItems.list' {
            $pageSize = 50
            $offset = if ($Query.ContainsKey('pageToken')) { [int]$Query['pageToken'] } else { 0 }
            $videos = @($script:Fixture.Videos)
            $page = @($videos | Select-Object -Skip $offset -First $pageSize)
            $response = @{
                items = @($page | ForEach-Object { @{ contentDetails = @{ videoId = $_['id'] } } })
            }
            if ($offset + $pageSize -lt $videos.Count) {
                $response['nextPageToken'] = [string]($offset + $pageSize)
            }
            return $response
        }
        'videos.list' {
            $ids = @(([string]$Query['id']).Split(','))
            return @{ items = @(@($script:Fixture.Videos) | Where-Object { $ids -contains $_['id'] }) }
        }
        'captions.list' {
            $videoId = [string]$Query['videoId']
            $tracks = @()
            if ($script:Fixture.Captions.ContainsKey($videoId)) {
                $tracks = @($script:Fixture.Captions[$videoId])
            }
            return @{ items = $tracks }
        }
        'captions.insert' {
            Write-Host "PLAN captions.insert $Description"
            return @{ id = "plan-caption-$($Query['videoId'])" }
        }
        'videos.delete' {
            Write-Host "PLAN videos.delete $Description"
            return $null
        }
    }
}

function ConvertTo-ApiException {
    param(
        [Parameter(Mandatory)][int]$StatusCode,
        [string]$Content
    )

    $reason = ''
    $message = ''
    if (-not [string]::IsNullOrWhiteSpace($Content)) {
        try {
            $parsed = ConvertFrom-Json -InputObject $Content -AsHashtable
            if ($parsed -is [hashtable] -and $parsed.ContainsKey('error')) {
                $errorNode = $parsed['error']
                if ($errorNode -is [hashtable]) {
                    if ($errorNode.ContainsKey('message')) { $message = [string]$errorNode['message'] }
                    if ($errorNode.ContainsKey('errors') -and @($errorNode['errors']).Count -gt 0) {
                        $reason = [string]@($errorNode['errors'])[0]['reason']
                    }
                } elseif ($errorNode -is [string]) {
                    $reason = $errorNode
                    if ($parsed.ContainsKey('error_description')) { $message = [string]$parsed['error_description'] }
                }
            }
        } catch {
            $message = $Content
        }
    }

    $kind = 'Http'
    if ($StatusCode -eq 401 -or $reason -eq 'invalid_grant') {
        $kind = 'Auth'
    } elseif ($StatusCode -eq 403 -and $reason -in @('quotaExceeded', 'dailyLimitExceeded')) {
        $kind = 'Quota'
    } elseif ($StatusCode -eq 404) {
        $kind = 'NotFound'
    }

    [YouTubeApiException]::new($kind, $StatusCode, (Protect-SecretText -Text "HTTP $StatusCode $reason $message".Trim()))
}

function Protect-SecretText {
    # Masks the client secret, the refresh token and the access token in text that is about to be shown.
    param([string]$Text)

    $secrets = @($env:YOUTUBE_CLIENT_SECRET, $env:YOUTUBE_REFRESH_TOKEN, $script:AccessToken)
    foreach ($secret in $secrets) {
        if (-not [string]::IsNullOrEmpty($secret)) {
            $Text = $Text.Replace($secret, '***')
        }
    }
    $Text
}

function Get-ExceptionText {
    # Exception type and message, followed by the inner exceptions (the socket or DNS error sits there).
    param([Parameter(Mandatory)][System.Exception]$Exception)

    $parts = [System.Collections.Generic.List[string]]::new()
    $current = $Exception
    for ($depth = 0; $null -ne $current -and $depth -lt 4; $depth++) {
        $parts.Add("$($current.GetType().Name): $($current.Message)")
        $current = $current.InnerException
    }
    Protect-SecretText -Text ($parts -join ' -> ')
}

function Send-YouTubeHttp {
    param(
        [Parameter(Mandatory)][string]$Method,
        [Parameter(Mandatory)][string]$Uri,
        [hashtable]$Headers = @{},
        [object]$Body,
        [string]$ContentType,
        # Quota units charged again for every retried request. The first request of a call is counted by Invoke-YouTubeApi.
        [int]$RetryQuotaCost = 0
    )

    $attempt = 0
    while ($true) {
        $parameters = @{
            Method = $Method
            Uri = $Uri
            Headers = $Headers
            SkipHttpErrorCheck = $true
        }
        if ($null -ne $Body) { $parameters['Body'] = $Body }
        if (-not [string]::IsNullOrEmpty($ContentType)) { $parameters['ContentType'] = $ContentType }

        $statusCode = 0
        $response = $null
        $transportError = ''
        try {
            $response = Invoke-WebRequest @parameters
            $statusCode = [int]$response.StatusCode
        } catch {
            $statusCode = 0
            $transportError = Get-ExceptionText -Exception $_.Exception
        }

        if ($statusCode -ge 200 -and $statusCode -lt 300) {
            return $response
        }

        $transient = $statusCode -eq 0 -or $statusCode -eq 429 -or $statusCode -ge 500
        if ($transient -and $attempt -lt 3) {
            Start-Sleep -Seconds (2 -shl $attempt)
            $attempt++
            if ($RetryQuotaCost -gt 0) { $script:QuotaUsed += $RetryQuotaCost }
            continue
        }

        if ($statusCode -eq 0) {
            throw [YouTubeApiException]::new('Http', 0, "No HTTP response was received ($transportError).")
        }

        $content = if ($null -ne $response) { [string]$response.Content } else { '' }
        throw (ConvertTo-ApiException -StatusCode $statusCode -Content $content)
    }
}

function Get-AccessToken {
    foreach ($name in @('YOUTUBE_CLIENT_ID', 'YOUTUBE_CLIENT_SECRET', 'YOUTUBE_REFRESH_TOKEN')) {
        if ([string]::IsNullOrWhiteSpace([Environment]::GetEnvironmentVariable($name))) {
            throw [YouTubeApiException]::new('Auth', 0, "Environment variable $name is not set.")
        }
    }

    $body = @{
        client_id = $env:YOUTUBE_CLIENT_ID
        client_secret = $env:YOUTUBE_CLIENT_SECRET
        refresh_token = $env:YOUTUBE_REFRESH_TOKEN
        grant_type = 'refresh_token'
    }

    try {
        $response = Send-YouTubeHttp -Method 'POST' -Uri 'https://oauth2.googleapis.com/token' -Body $body
    } catch [YouTubeApiException] {
        # A request that never reached Google (no HTTP response) is not an authentication failure.
        $failureKind = if ($_.Exception.StatusCode -eq 0 -and $_.Exception.Kind -eq 'Http') { 'Http' } else { 'Auth' }
        throw [YouTubeApiException]::new($failureKind, $_.Exception.StatusCode, "Could not exchange the refresh token for an access token. $($_.Exception.Message)")
    }

    $token = ConvertFrom-Json -InputObject ([string]$response.Content) -AsHashtable
    if (-not $token.ContainsKey('access_token')) {
        throw [YouTubeApiException]::new('Auth', 0, 'The token response did not contain an access_token.')
    }
    [string]$token['access_token']
}

function Invoke-YouTubeApi {
    # The only exit to YouTube. Counts every call and its quota cost before the call is made.
    param(
        [Parameter(Mandatory)]
        [ValidateSet('channels.list', 'playlistItems.list', 'videos.list', 'captions.list', 'captions.insert', 'videos.delete')]
        [string]$Endpoint,

        [hashtable]$Query = @{},

        [byte[]]$UploadBytes,

        [string]$Description = ''
    )

    $isWrite = $script:WriteEndpoints -contains $Endpoint
    $script:TotalCalls++
    $script:QuotaUsed += $script:QuotaCost[$Endpoint]
    if ($isWrite) { $script:WriteCalls++ }

    if ($script:IsFixture) {
        return Get-FixtureResponse -Endpoint $Endpoint -Query $Query -Description $Description
    }

    if ($isWrite -and $script:WhatIfMode) {
        Write-Host "PLAN $Endpoint $Description"
        if ($Endpoint -eq 'captions.insert') { return @{ id = "plan-caption-$($Query['videoId'])" } }
        return $null
    }

    if ($null -eq $script:AccessToken) {
        $script:AccessToken = Get-AccessToken
    }
    $headers = @{ Authorization = "Bearer $($script:AccessToken)" }

    $queryText = (@($Query.GetEnumerator() | ForEach-Object {
        "$([System.Uri]::EscapeDataString([string]$_.Key))=$([System.Uri]::EscapeDataString([string]$_.Value))"
    }) -join '&')

    switch ($Endpoint) {
        'videos.delete' {
            $null = Send-YouTubeHttp -Method 'DELETE' -Uri "$($script:ApiBase)/videos?$queryText" -Headers $headers -RetryQuotaCost $script:QuotaCost[$Endpoint]
            return $null
        }
        'captions.insert' {
            # Resumable upload: the first request carries the metadata and returns the session URI, the second one the bytes.
            $metadata = @{
                snippet = @{
                    videoId = [string]$Query['videoId']
                    language = $script:CaptionLanguage
                    name = $script:CaptionName
                    isDraft = $false
                }
            } | ConvertTo-Json -Depth 5 -Compress
            $startHeaders = $headers.Clone()
            $startHeaders['X-Upload-Content-Type'] = 'application/octet-stream'
            $startHeaders['X-Upload-Content-Length'] = [string]$UploadBytes.Length
            $start = Send-YouTubeHttp -Method 'POST' -Uri "$($script:UploadBase)/captions?uploadType=resumable&part=snippet" `
                -Headers $startHeaders -Body ([System.Text.Encoding]::UTF8.GetBytes($metadata)) -ContentType 'application/json; charset=UTF-8' `
                -RetryQuotaCost $script:QuotaCost[$Endpoint]
            $sessionUri = @($start.Headers['Location'])[0]
            if ([string]::IsNullOrWhiteSpace($sessionUri)) {
                throw [YouTubeApiException]::new('Http', 0, 'The upload session response did not contain a Location header.')
            }

            $upload = Send-YouTubeHttp -Method 'PUT' -Uri $sessionUri -Headers $headers -Body $UploadBytes -ContentType 'application/octet-stream' -RetryQuotaCost $script:QuotaCost[$Endpoint]
            return ConvertFrom-Json -InputObject ([string]$upload.Content) -AsHashtable
        }
        default {
            $path = $Endpoint.Split('.')[0]
            $response = Send-YouTubeHttp -Method 'GET' -Uri "$($script:ApiBase)/${path}?$queryText" -Headers $headers -RetryQuotaCost $script:QuotaCost[$Endpoint]
            return ConvertFrom-Json -InputObject ([string]$response.Content) -AsHashtable
        }
    }
}

function Get-FeedEpisodes {
    if ($script:IsFixture) {
        $text = [System.IO.File]::ReadAllText((Join-Path $script:Fixture.Directory 'rss.xml'), [System.Text.UTF8Encoding]::new($false))
    } else {
        try {
            $text = [string](Invoke-WebRequest -Uri $FeedUrl -Method Get).Content
        } catch {
            throw "Could not download the feed '$FeedUrl'. $($_.Exception.Message)"
        }
    }

    $document = [xml]::new()
    try {
        $document.LoadXml($text.TrimStart([char]0xFEFF))
    } catch {
        throw "The feed is not valid XML. $($_.Exception.Message)"
    }

    $namespaces = [System.Xml.XmlNamespaceManager]::new($document.NameTable)
    $namespaces.AddNamespace('podcast', $script:PodcastNamespace)
    $items = @($document.SelectNodes('//item'))
    if ($items.Count -ne $script:ExpectedEpisodeCount) {
        throw "The feed has $($items.Count) items, expected $($script:ExpectedEpisodeCount). Nothing was changed."
    }

    $episodes = [System.Collections.Generic.List[object]]::new()
    foreach ($item in $items) {
        $guidNode = $item.SelectSingleNode('guid')
        $guid = if ($null -ne $guidNode) { $guidNode.InnerText.Trim() } else { '' }
        if ($guid -notmatch '^sep-episode-(\d{2})-([0-9a-f]{8})$') {
            Write-ErrorLine "Feed item guid '$guid' does not match sep-episode-NN-<8 hex>; the item is skipped."
            continue
        }

        $transcriptNode = $item.SelectSingleNode('podcast:transcript/@url', $namespaces)
        $titleNode = $item.SelectSingleNode('title')
        $episodes.Add([pscustomobject]@{
            Number = [int]$Matches[1]
            Label = $Matches[1]
            Version = $Matches[2]
            Guid = $guid
            Title = if ($null -ne $titleNode) { $titleNode.InnerText } else { '' }
            TranscriptUrl = if ($null -ne $transcriptNode) { $transcriptNode.Value } else { '' }
        })
    }

    $duplicates = @($episodes | Group-Object Number | Where-Object { $_.Count -gt 1 })
    if ($duplicates.Count -gt 0) {
        throw "The feed has more than one item for episode $($duplicates[0].Name)."
    }

    @($episodes | Sort-Object Number)
}

function Get-ContentVersionMarker {
    param([string]$Description)

    if ([string]::IsNullOrEmpty($Description)) { return $null }
    foreach ($line in ($Description -split "`r?`n")) {
        if ($line -match '^content-version:\s*(\S+)\s*$') {
            return $Matches[1]
        }
    }
    $null
}

function Test-EpisodeTitle {
    param(
        [Parameter(Mandatory)][string]$Title,
        [Parameter(Mandatory)][int]$Number
    )

    $Title -cmatch ('^Episode 0*{0} - ' -f $Number)
}

function Get-ChannelVideos {
    $channels = Invoke-YouTubeApi -Endpoint 'channels.list' -Query @{ part = 'contentDetails'; mine = 'true' }
    $channelItems = @($channels['items'])
    if ($channelItems.Count -eq 0) {
        throw 'channels.list returned no channel for the authorized account.'
    }
    $uploads = [string]$channelItems[0]['contentDetails']['relatedPlaylists']['uploads']

    $ids = [System.Collections.Generic.List[string]]::new()
    $pageToken = $null
    do {
        $query = @{ part = 'contentDetails'; playlistId = $uploads; maxResults = '50' }
        if ($null -ne $pageToken) { $query['pageToken'] = $pageToken }
        $page = Invoke-YouTubeApi -Endpoint 'playlistItems.list' -Query $query
        foreach ($entry in @($page['items'])) {
            $ids.Add([string]$entry['contentDetails']['videoId'])
        }
        $pageToken = if ($page.ContainsKey('nextPageToken')) { [string]$page['nextPageToken'] } else { $null }
    } while ($null -ne $pageToken)

    $videos = [System.Collections.Generic.List[object]]::new()
    for ($offset = 0; $offset -lt $ids.Count; $offset += 50) {
        $batch = $ids.GetRange($offset, [Math]::Min(50, $ids.Count - $offset))
        $response = Invoke-YouTubeApi -Endpoint 'videos.list' -Query @{ part = 'snippet,status'; id = ($batch -join ',') }
        foreach ($video in @($response['items'])) {
            $description = [string]$video['snippet']['description']
            $videos.Add([pscustomobject]@{
                Id = [string]$video['id']
                Title = [string]$video['snippet']['title']
                Marker = Get-ContentVersionMarker -Description $description
                PublishedAt = ConvertTo-Timestamp -Value $video['snippet']['publishedAt']
                Privacy = [string]$video['status']['privacyStatus']
            })
        }
    }

    @($videos)
}

function Get-CaptionTracks {
    param([Parameter(Mandatory)][string]$VideoId)

    $response = Invoke-YouTubeApi -Endpoint 'captions.list' -Query @{ part = 'snippet'; videoId = $VideoId }
    @($response['items'])
}

function Test-AutoGeneratedTrack {
    # YouTube creates automatic captions on its own (trackKind ASR); they are not tracks of this synchronization.
    param([AllowNull()][object]$Track)

    if ($Track -isnot [hashtable] -or $Track['snippet'] -isnot [hashtable] -or -not $Track['snippet'].ContainsKey('trackKind')) {
        return $false
    }
    [string]$Track['snippet']['trackKind'] -ieq 'asr'
}

function Find-OwnCaptionTrack {
    param([object[]]$Tracks)

    @($Tracks | Where-Object {
        $null -ne $_ -and [string]$_['snippet']['language'] -ceq $script:CaptionLanguage -and [string]$_['snippet']['name'] -ceq $script:CaptionName
    }) | Select-Object -First 1
}

function Get-VttBytes {
    param([Parameter(Mandatory)][pscustomobject]$Episode)

    if ($script:IsFixture) {
        if (@($script:Fixture.VttUnavailable) -contains $Episode.Label) {
            return $null
        }
        return [System.Text.Encoding]::UTF8.GetBytes("WEBVTT`n`n00:00:00.000 --> 00:00:01.000`nfixture`n")
    }

    if ([string]::IsNullOrWhiteSpace($Episode.TranscriptUrl)) {
        return $null
    }

    $attempt = 0
    while ($true) {
        try {
            $response = Invoke-WebRequest -Uri $Episode.TranscriptUrl -Method Get -SkipHttpErrorCheck
            $status = [int]$response.StatusCode
        } catch {
            $status = 0
        }

        if ($status -ge 200 -and $status -lt 300) {
            $bytes = [System.Text.Encoding]::UTF8.GetBytes([string]$response.Content)
            if ([System.Text.Encoding]::UTF8.GetString($bytes).TrimStart([char]0xFEFF) -notmatch '^WEBVTT') {
                return $null
            }
            return $bytes
        }

        if (($status -eq 0 -or $status -eq 429 -or $status -ge 500) -and $attempt -lt 3) {
            Start-Sleep -Seconds (2 -shl $attempt)
            $attempt++
            continue
        }
        return $null
    }
}

function Read-SyncState {
    $state = $null
    if (Test-Path -LiteralPath $StateFile -PathType Leaf) {
        $state = Read-JsonFile -Path $StateFile
    } elseif ($script:IsFixture) {
        $seed = Join-Path $script:Fixture.Directory 'state.json'
        if (Test-Path -LiteralPath $seed -PathType Leaf) {
            $state = Read-JsonFile -Path $seed
        }
    }

    if ($null -eq $state) {
        return @{ schema = $script:StateSchema; updatedAtUtc = $null; episodes = @{} }
    }

    if ($state['schema'] -cne $script:StateSchema) {
        throw "State file schema '$($state['schema'])' is not supported, expected '$($script:StateSchema)'."
    }
    if (-not $state.ContainsKey('episodes') -or $state['episodes'] -isnot [hashtable]) {
        $state['episodes'] = @{}
    }
    $state
}

function Write-SyncState {
    param([Parameter(Mandatory)][hashtable]$State)

    if ($script:WhatIfMode) {
        return
    }

    $State['schema'] = $script:StateSchema
    $State['updatedAtUtc'] = [DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ssZ')

    $episodes = [ordered]@{}
    foreach ($key in ($State['episodes'].Keys | Sort-Object)) {
        $entry = $State['episodes'][$key]
        $episodes[$key] = [ordered]@{
            contentVersion = $entry['contentVersion']
            videoId = $entry['videoId']
            captionId = $entry['captionId']
            pendingDeletes = @($entry['pendingDeletes'])
            syncedAtUtc = (ConvertTo-Timestamp -Value $entry['syncedAtUtc']).ToString('yyyy-MM-ddTHH:mm:ssZ')
        }
    }
    $document = [ordered]@{
        schema = $State['schema']
        updatedAtUtc = $State['updatedAtUtc']
        episodes = $episodes
    }

    $json = (ConvertTo-Json -InputObject $document -Depth 6).Replace("`r`n", "`n") + "`n"
    $fullPath = [System.IO.Path]::GetFullPath($StateFile)
    $directory = [System.IO.Path]::GetDirectoryName($fullPath)
    if (-not [string]::IsNullOrEmpty($directory)) {
        $null = New-Item -ItemType Directory -Path $directory -Force
    }
    $temporary = "$fullPath.tmp"
    [System.IO.File]::WriteAllText($temporary, $json, [System.Text.UTF8Encoding]::new($false))
    Move-Item -LiteralPath $temporary -Destination $fullPath -Force
}

function Set-EpisodeState {
    param(
        [Parameter(Mandatory)][hashtable]$State,
        [Parameter(Mandatory)][pscustomobject]$Episode,
        [Parameter(Mandatory)][string]$VideoId,
        [Parameter(Mandatory)][string]$CaptionId,
        [string[]]$PendingDeletes = @()
    )

    $State['episodes'][$Episode.Label] = @{
        contentVersion = $Episode.Version
        videoId = $VideoId
        captionId = $CaptionId
        pendingDeletes = @($PendingDeletes)
        syncedAtUtc = [DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ssZ')
    }
    Write-SyncState -State $State
}

function Remove-StaleVideos {
    # Deletes the given videos one by one. A 404 counts as already deleted. Returns the ids that could not be deleted.
    param(
        [Parameter(Mandatory)][pscustomobject]$Episode,
        [string[]]$VideoIds = @()
    )

    $failed = [System.Collections.Generic.List[string]]::new()
    foreach ($videoId in $VideoIds) {
        try {
            $null = Invoke-YouTubeApi -Endpoint 'videos.delete' -Query @{ id = $videoId } -Description "videoId=$videoId episode=$($Episode.Label)"
            Write-Host "Episode $($Episode.Label): deleted old video $videoId."
        } catch [YouTubeApiException] {
            if ($_.Exception.Kind -eq 'NotFound') {
                Write-Host "Episode $($Episode.Label): old video $videoId was already deleted."
            } elseif ($_.Exception.Kind -in @('Auth', 'Quota')) {
                throw
            } else {
                Write-ErrorLine "Episode $($Episode.Label): could not delete old video $videoId ($($_.Exception.Message)); it stays in pendingDeletes."
                $failed.Add($videoId)
            }
        }
    }
    @($failed)
}

function Sync-Episode {
    # Returns synced, not-ingested, error or budget.
    param(
        [Parameter(Mandatory)][pscustomobject]$Episode,
        [Parameter(Mandatory)][AllowEmptyCollection()][object[]]$Videos,
        [Parameter(Mandatory)][hashtable]$State
    )

    $label = $Episode.Label
    $episodeVideos = @($Videos | Where-Object { Test-EpisodeTitle -Title $_.Title -Number $Episode.Number })
    $currents = @($episodeVideos | Where-Object { $null -ne $_.Marker -and $_.Marker -ceq $Episode.Version })
    if ($currents.Count -eq 0) {
        Write-Host "Episode ${label}: no video with content-version $($Episode.Version) yet (not ingested); skipped."
        return 'not-ingested'
    }

    $current = @($currents | Sort-Object PublishedAt -Descending)[0]
    if ($currents.Count -gt 1) {
        Write-Warning "Episode ${label}: $($currents.Count) videos carry content-version $($Episode.Version); using the newest ($($current.Id)). Duplicates are not deleted."
    }
    if ($current.Privacy -ne 'public') {
        Write-ErrorLine "Episode ${label}: video $($current.Id) is '$($current.Privacy)', not public; skipped without upload or deletion."
        return 'error'
    }

    # Delete candidates carry no marker or another marker. Only videos published before the current one are deleted:
    # a version hash cannot tell old from new, so a candidate that is not older may belong to a newer feed state.
    $candidates = @($episodeVideos | Where-Object {
        $_.Id -ne $current.Id -and ($null -eq $_.Marker -or $_.Marker -cne $Episode.Version)
    })
    $stale = @($candidates | Where-Object { $_.PublishedAt -lt $current.PublishedAt } | ForEach-Object { $_.Id })
    foreach ($kept in @($candidates | Where-Object { $_.PublishedAt -ge $current.PublishedAt })) {
        Write-Warning "Episode ${label}: video $($kept.Id) has another content-version but was not published before the current video $($current.Id); it is not deleted."
    }

    $knownPending = @()
    if ($State['episodes'].ContainsKey($label)) {
        $knownPending = @($State['episodes'][$label]['pendingDeletes'])
    }
    foreach ($pendingId in $knownPending) {
        if (-not ($Videos | Where-Object { $_.Id -eq $pendingId })) {
            Write-Host "Episode ${label}: pending delete $pendingId no longer exists on the channel."
        } elseif ($stale -notcontains $pendingId) {
            Write-Warning "Episode ${label}: pending delete $pendingId is no longer an old video of this episode; it is not deleted."
        }
    }

    $worstCase = $script:QuotaCost['captions.list'] + $script:QuotaCost['captions.insert'] + ($script:QuotaCost['videos.delete'] * $stale.Count)
    if ($script:QuotaUsed + $worstCase -gt $QuotaBudget) {
        return 'budget'
    }

    $tracks = Get-CaptionTracks -VideoId $current.Id
    $track = Find-OwnCaptionTrack -Tracks $tracks
    if ($null -ne $track) {
        $captionId = [string]$track['id']
        Write-Host "Episode ${label}: caption track $captionId already exists on video $($current.Id)."
    } else {
        $vtt = Get-VttBytes -Episode $Episode
        if ($null -eq $vtt) {
            Write-ErrorLine "Episode ${label}: the VTT '$($Episode.TranscriptUrl)' is not available; skipped."
            return 'error'
        }
        try {
            $inserted = Invoke-YouTubeApi -Endpoint 'captions.insert' -Query @{ videoId = $current.Id } -UploadBytes $vtt `
                -Description "videoId=$($current.Id) episode=$label language=$($script:CaptionLanguage) name=`"$($script:CaptionName)`""
        } catch [YouTubeApiException] {
            if ($_.Exception.Kind -in @('Auth', 'Quota')) { throw }
            Write-ErrorLine "Episode ${label}: captions.insert failed ($($_.Exception.Message)); no old video is deleted."
            return 'error'
        }
        $captionId = [string]$inserted['id']
        Write-Host "Episode ${label}: uploaded caption track $captionId to video $($current.Id)."
    }

    # The caption exists. Record the version together with every video still to delete before the first deletion,
    # so an interruption (for example quota exhaustion) is retried by the next run.
    Set-EpisodeState -State $State -Episode $Episode -VideoId $current.Id -CaptionId $captionId -PendingDeletes $stale
    $remaining = @()
    if ($stale.Count -gt 0) {
        $remaining = @(Remove-StaleVideos -Episode $Episode -VideoIds $stale)
        Set-EpisodeState -State $State -Episode $Episode -VideoId $current.Id -CaptionId $captionId -PendingDeletes $remaining
    }

    Write-Host "Episode ${label}: synchronized to content-version $($Episode.Version)."
    'synced'
}

function Invoke-AuthCheck {
    $channels = Invoke-YouTubeApi -Endpoint 'channels.list' -Query @{ part = 'snippet'; mine = 'true' }
    $items = @($channels['items'])
    if ($items.Count -eq 0) {
        throw 'channels.list returned no channel for the authorized account.'
    }
    Write-Host "Authenticated. Channel: $($items[0]['snippet']['title'])"
}

function Invoke-Verify {
    param([Parameter(Mandatory)][object[]]$Episodes)

    $videos = Get-ChannelVideos
    $failures = 0
    foreach ($episode in $Episodes) {
        $episodeVideos = @($videos | Where-Object { Test-EpisodeTitle -Title $_.Title -Number $episode.Number })
        $publicCount = @($episodeVideos | Where-Object { $_.Privacy -eq 'public' }).Count
        $trackCount = 0
        foreach ($video in $episodeVideos) {
            $trackCount += @(Get-CaptionTracks -VideoId $video.Id | Where-Object { -not (Test-AutoGeneratedTrack -Track $_) }).Count
        }
        $ok = $episodeVideos.Count -eq 1 -and $publicCount -eq 1 -and $trackCount -eq 1
        if (-not $ok) { $failures++ }
        Write-Host ("Episode {0}: videos={1} public={2} captionTracks={3} {4}" -f $episode.Label, $episodeVideos.Count, $publicCount, $trackCount, $(if ($ok) { 'OK' } else { 'MISMATCH' }))
    }

    Write-Host "Verify: $failures of $($Episodes.Count) episodes do not have exactly one public video with one caption track."
    if ($failures -gt 0) { $script:HadError = $true }
}

function Write-RunSummary {
    Write-Host "WriteCalls=$($script:WriteCalls) TotalCalls=$($script:TotalCalls) QuotaUsed=$($script:QuotaUsed)"
}

function Invoke-Main {
    if ($script:IsFixture) {
        Import-Fixture
    }

    if ($Mode -eq 'auth-check') {
        Invoke-AuthCheck
        return
    }

    $episodes = @(Get-FeedEpisodes)
    if ($Mode -eq 'verify') {
        Invoke-Verify -Episodes $episodes
        return
    }

    $state = Read-SyncState
    $pending = @($episodes | Where-Object {
        $entry = if ($state['episodes'].ContainsKey($_.Label)) { $state['episodes'][$_.Label] } else { $null }
        $null -eq $entry -or $entry['contentVersion'] -cne $_.Version -or @($entry['pendingDeletes']).Count -gt 0
    })
    Write-Host "Episodes in feed: $($episodes.Count). Up to date: $($episodes.Count - $pending.Count). To synchronize: $($pending.Count)."
    if ($pending.Count -eq 0) {
        return
    }

    $videos = Get-ChannelVideos
    $counts = @{ synced = 0; 'not-ingested' = 0; error = 0 }
    $stopped = $false
    foreach ($episode in $pending) {
        try {
            $result = Sync-Episode -Episode $episode -Videos $videos -State $state
        } catch [YouTubeApiException] {
            if ($_.Exception.Kind -eq 'Quota') {
                Write-Warning "YouTube quota exceeded ($($_.Exception.Message)). Remaining episodes are left for the next run."
                $stopped = $true
                break
            }
            throw
        }

        if ($result -eq 'budget') {
            Write-Warning "Quota budget $QuotaBudget would be exceeded by episode $($episode.Label) (used $($script:QuotaUsed)). Remaining episodes are left for the next run."
            $stopped = $true
            break
        }
        $counts[$result]++
    }

    Write-Host "Result: synchronized=$($counts['synced']) not-ingested=$($counts['not-ingested']) errors=$($counts['error']) stopped-early=$stopped"
}

try {
    Invoke-Main
    Write-RunSummary
    if ($script:HadError) { exit 1 }
    exit 0
} catch [YouTubeApiException] {
    if ($_.Exception.Kind -eq 'Quota') {
        Write-Warning "YouTube quota exceeded ($($_.Exception.Message)). Nothing more was done in this run."
        Write-RunSummary
        exit 0
    }
    Write-Host "FATAL ($($_.Exception.Kind)): $($_.Exception.Message)"
    Write-RunSummary
    exit 1
} catch {
    Write-Host "FATAL: $($_.Exception.Message)"
    Write-RunSummary
    exit 1
}
