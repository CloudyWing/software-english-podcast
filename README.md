# Software English Podcast

[![License: CC BY-SA 4.0](https://img.shields.io/badge/License-CC_BY--SA_4.0-lightgrey.svg)](LICENSE.md)

這是一個為了滿足我個人學習需求而製作的 Side Project。

因為買了單字書卻沒時間看，查發音又很麻煩，所以決定用工程師的方式解決這個問題，自己寫腳本、串 API，生出一個可以陪我通勤的 Podcast。

目標很簡單：**聽懂關鍵字、矯正台式發音、學會怎麼在工作中使用這些詞。**

## 🎧 想要解決的問題

1. **沒時間看書**：把學習變成「被動輸入」，洗澡、通勤、運動都能聽。
2. **發音不標準**：工程師常把 `Azure` 念成 `Agile`，或是 `Nginx` 亂念。不如讓 Azure 的 Neural TTS (Phoebe) 來示範標準唸法。
3. **單字背了不會用**：單純背 `Dependency Injection` 沒意義，重點是在 Code Review 時要怎麼說 "We should use DI here to reduce coupling."

## 🛠️ 怎麼做的？

不想手動剪輯，所以全自動化處理：

1. **劇本 (Transcripts)**：使用 **SSML** (Speech Synthesis Markup Language) 撰寫，精細控制發音、語氣 (`express-as`) 與節奏 (`prosody`)。包含中英對照、例句與模擬對話。
2. **角色 (Voices)**：
   - **曉臻**：中文主持人。由 `zh-TW-HsiaoChenNeural` 飾演。負責引導話題、提供背景脈絡，並替聽眾提出疑問。
   - **Phoebe**：英文技術專家。由 `en-US-PhoebeMultilingualNeural` 飾演。負責發音示範、技術解說，以及職場溝通的情境演練。
   - **風格標記**：劇本以 `mstts:express-as` 標記 `cheerful` 風格，但兩個語音都不支援此風格，服務端不會套用。語音支援表見 [Microsoft Learn 語音支援表](https://learn.microsoft.com/en-us/azure/ai-services/speech-service/language-support?tabs=tts)。
3. **自動化 (Scripts)**：
   - **合成與字幕**：`PodcastSynthesis`（.NET 工具）以 Azure Speech SDK 逐句合成，整集音訊單次編碼成 MP3，同時產出時間對齊的 WebVTT 字幕，英文句子下方附中文翻譯。合成結果以句為單位快取，修訂劇本時只重新合成改動的句子。
   - **額度控管**：CI 的 `release.yml` 與 `calibrate-synthesis.yml` 受 `TTS_MONTHLY_CHAR_BUDGET` 預算閘門限制，超出預算時不會呼叫 Azure。本機執行不受此閘門限制，合成前可先用 `estimate` 離線估算字元數。
   - **發布**：GitHub Actions 把 MP3、字幕與快取上傳到 Release，並將含字幕連結的 RSS 部署到 GitHub Pages。
   - **YouTube**：`Sync-YouTubeCaptions` 腳本把字幕上傳到 YouTube 影片，並刪除同一集的舊版影片，設定方式見 [YouTube 字幕同步設定](docs/youtube-setup.md)。

## 📂 專案結構

```mermaid
graph TD
    Root[SoftwareEnglishPodcast] --> Transcripts[transcripts/]
    Root --> Scripts[scripts/]
    Root --> Tools[tools/]
    Root --> Tests[tests/]
    Root --> Docs[docs/]
    Root --> Workflows[.github/workflows/]
    Root --> AgentSkills[.claude/skills/]
```

- **transcripts/**: 每一集的內容 (XML)。
- **scripts/**: 轉換、發布 RSS 與 YouTube 字幕同步用的腳本（轉換腳本可在本機手動執行）。
- **tools/**: `PodcastSynthesis` 合成工具，輸出 MP3、WebVTT 字幕與合成報告。
- **tests/**: 合成工具的單元測試，以及腳本測試用的 fixture。
- **docs/**: 操作文件。
  - [`synthesis-operations.md`](docs/synthesis-operations.md)：合成、估算、預算、校準與快取。
  - [`youtube-setup.md`](docs/youtube-setup.md)：YouTube 字幕同步的設定教學。
- **.github/workflows/**: CI/CD 自動化流程。
  - `release.yml`：push tag 時建立 GitHub Release，自動合成變更的集數並上傳 MP3、字幕與快取，全部通過後發布 RSS，也支援手動指定 tag 重跑。
  - `calibrate-synthesis.yml`：手動執行，對單一集合成並產出量測報告，供調整驗證門檻。
  - `youtube-sync.yml`：每天排程，同步 YouTube 字幕並清理舊版影片。
- **.claude/skills/**: AI 技能定義目錄。
  - `podcast-episode/`：Episode XML 生成規範。
  - `podcast-vocab/`：詞彙擴充流程規範。

## 📖 內容規劃

目前整理了 30 集，涵蓋我平常工作或未來可能會碰到的領域：

- **基礎**：CS Basics (OS, Network, Algo)。
- **開發**：Git, Database, Backend (.NET), Frontend。
- **進階**：Cloud (AWS/Azure), Architecture, DevOps。
- **軟實力**：溝通、開會、職涯發展。

## 🎙️ 訂閱 Podcast

Podcast RSS feed：<https://cloudywing.github.io/software-english-podcast/rss.xml>

- Apple Podcasts：在資料庫中搜尋本節目；若尚未上架，可於支援 URL 訂閱的 Podcast App 貼上 RSS feed。
- Spotify：在 Spotify 搜尋本節目，平台審核完成後即可追蹤。
- YouTube／YouTube Music：頻道擁有者於 YouTube Studio 選「建立 → 新 Podcast → 提交 RSS feed」提交上述 feed，YouTube 會為每集自動產生「靜態封面＋音訊」影片並公開發布至 Channel，同一節目亦會出現在 YouTube Music。
- 其他 Podcast App：選擇「透過 URL 加入」或「Add by RSS Feed」，再貼上上述 RSS feed。

> YouTube Studio 提交屬公開上架（同時出現在 YouTube 與 YouTube Music）；YouTube Music App 內的「Add podcast by RSS feed」只把節目加入個人媒體庫，不等於公開發布。

## 🚀 How to Run

### 本機手動執行

需要 .NET SDK 與 `ffmpeg`（需在 `PATH` 中）。

```powershell
# 設定 Azure Speech Key
$env:TTS_KEY = "your_key"
$env:TTS_REGION = "eastasia"

# Azure Speech 免費層（F0）每 60 秒只接受 20 個請求，建議限制為 18
$env:TTS_MAX_REQUESTS_PER_MINUTE = "18"

# 先離線估算字元數，不會呼叫 Azure，也不需要金鑰
dotnet run --project tools/PodcastSynthesis -c Release -- estimate --input-dir transcripts --max-requests-per-minute 18

# 一次轉換所有集數，MP3、字幕與報告輸出到 assets/，句子快取放在 cue-cache/
./scripts/Batch-Convert.ps1

# 或單獨轉換某一集
./scripts/Convert-Podcast.ps1 -InputFile "transcripts/Episode 01 - ..." -OutputFile "assets/Episode 01.mp3" -CacheDir cue-cache
```

`Convert-Podcast.ps1` 預設用 `dotnet run` 執行 `tools/PodcastSynthesis`；已發布 `PodcastSynthesis.dll` 時，以 `-ToolPath` 指定路徑即可。`-MaxRequestsPerMinute` 參數與 `TTS_MAX_REQUESTS_PER_MINUTE` 環境變數擇一設定每分鐘請求上限，兩者都未設定時不限制。

### GitHub Actions

發布流程使用下列設定。

| 設定 | 類型 | 說明 |
| --- | --- | --- |
| `TTS_KEY`、`TTS_REGION` | Secret | Azure Speech 的金鑰與區域 |
| `TTS_MONTHLY_CHAR_BUDGET` | Variable | 單次執行允許送往 Azure 的字元數上限（非負整數），必須設定，未設定時 `release.yml` 在合成之前失敗 |
| `TTS_MAX_REQUESTS_PER_MINUTE` | Variable | 每分鐘請求上限，選填，未設定時為 18 |
| `FEED_OWNER_EMAIL` | Variable | RSS 擁有者的電子郵件，產生 feed 時必填 |
| `YOUTUBE_CLIENT_ID`、`YOUTUBE_CLIENT_SECRET`、`YOUTUBE_REFRESH_TOKEN` | Secret | YouTube 字幕同步使用，取得方式見 [YouTube 字幕同步設定](docs/youtube-setup.md) |

估算、預算、校準、分批執行與閘門失敗的處理，見 [合成操作手冊](docs/synthesis-operations.md)。

## 🔗 Reference

- [Speech Synthesis Markup Language (SSML) overview](https://learn.microsoft.com/zh-tw/azure/ai-services/speech-service/speech-synthesis-markup)

## ⚠️ Disclaimer

本專案語音由 Azure AI 生成。內容是我自己整理加上 AI 輔助的，主要自用，僅供參考。

## 📄 License

CC BY-SA 4.0
