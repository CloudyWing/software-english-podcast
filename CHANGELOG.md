# Changelog

## v3.1.0

### New Features

- 字幕改為雙語。英文例句與英文對白的下方附上中文翻譯，適用於 Release 的 WebVTT、RSS 的 `<podcast:transcript>` 與 YouTube 字幕。例句的翻譯取自劇本中緊接的中文區塊，對白的翻譯寫在劇本的 `<?caption-zh …?>` 處理指令，不會被唸出，也不影響合成快取。
- 對白的翻譯數量與英文句數不同時，在呼叫 Azure 之前停止該集。
- 例句改為英文與中文翻譯逐句穿插，每句英文之後立即接對應的中文。
- `podcast-episode` Skill 新增雙語字幕、逐句穿插、過場對話與避免過期敘述的規則，`podcast-vocab` Skill 改為引用同一套格式規則。

### Bug Fixes

- 修正部分集數中 Phoebe 自問自答、突然插話或道別後又繼續討論，聽起來像自言自語的段落。
- 修正第 26 集唸出編輯備註、第 25 集字幕顯示 `\n`，以及多處錯字。
- 更新過時的模型、工具與技術敘述，並更正堆疊、Record 與 SSH 等說明。
- 統一併發與管線的譯法，並移除結尾對下集的預告。

### BREAKING CHANGES

- 30 集的 RSS guid 會再次改變，Podcast App 會將各集視為新的一集，YouTube 會重新建立 30 支影片。YouTube 字幕同步完成後，舊版影片會被刪除，舊影片的觀看紀錄與留言隨之消失。受 YouTube API 每日配額限制，30 集的字幕同步與舊影片刪除需要兩次以上的排程才會完成。

## v3.0.0

### New Features

- 合成時同時產出 WebVTT 字幕。新增 `PodcastSynthesis` 工具（.NET），以 Azure Speech SDK 逐句合成，字幕時間取自實際合成的音訊位置，顯示文字取 SSML `<sub>` 的原文，整集音訊單次編碼成 24kHz MP3，取代原本的逐段 MP3 串接。
- RSS 每個 item 加入 `<podcast:transcript>`，字幕隨 MP3 上傳到 GitHub Release，並發布到 GitHub Pages。
- RSS 的 guid 改為 `sep-episode-NN-<內容版本>`，內容版本由逐字稿內容的雜湊決定，item 說明末尾加入 `content-version:` 一行。逐字稿修訂後，該集 guid 改變，YouTube 會依 RSS 建立新影片。
- 新增 YouTube 字幕同步 workflow `youtube-sync.yml`。每天排程把字幕上傳到各集的當前影片，並刪除同一集的舊版影片，以狀態檔記錄已同步的內容版本，沒有變動的集數不呼叫 YouTube API。設定方式見 `docs/youtube-setup.md`。
- 以句為單位快取合成結果並增量合成，快取以 FLAC 與索引 JSON 隨 Release 資產保存。修訂劇本時只有改動的句子會呼叫 Azure。
- 新增合成前的字元數估算（`estimate`），逐集與合計列出待合成字元數，並可扣除快取命中的部分。新增每月預算閘門，單次執行的待合成字元數超過 repo variable `TTS_MONTHLY_CHAR_BUDGET` 時，在呼叫 Azure 之前停止。
- 新增校準 workflow `calibrate-synthesis.yml`，對單一集合成並上傳量測報告，供調整驗證門檻。
- 驗證閘門未通過時保留 MP3、字幕與報告，不再刪除已產出的檔案。單一集數失敗不中斷其餘集數，最後彙整列出未通過的集數。
- 新增每分鐘請求上限，配合 Azure Speech 免費層（F0）每 60 秒 20 個請求的限制。CI 預設為 18，可由 repo variable `TTS_MAX_REQUESTS_PER_MINUTE` 調整，遇到 429 時依節流等待後重試。
- `release.yml` 新增 `episodes` 輸入，第一批全部集數可拆成兩次執行，並加入預估時間閘門與逾時設定。合成之前先帶入前一版 Release 的 MP3 到新版 Release，縮短分批期間音檔連結取不到檔案的時間。
- `release.yml` 新增 `include_episodes` 輸入，指定的集數即使逐字稿沒有變更也會重新處理，用於調整門檻後重新評估未通過的集數。
- 新 Release 建立時不設為 latest，資產彙整完成、Pages 準備部署時才切換，合成期間 RSS 的音檔連結仍指向前一版。重跑非最高版本的 tag 只更新該 tag 的 Release 資產，不切換 latest，也不部署 Pages。
- Release 資產 `asset-versions.json` 記錄每集 MP3 與字幕的成對版本，上傳中斷造成兩者版本不一致時，下一次彙整會停止並列出要以 `include_episodes` 重做的集數。
- 句級快取還原時，本 tag 與前一版都沒有完整的快取配對時，往更早的版本回溯，最多 5 個版本，發布與校準共用同一套還原邏輯。
- 驗證閘門門檻依第 1 集的校準結果定案：靜音超過 1500 ms 警告、超過 2500 ms 失敗；時長交叉檢查只在音訊比 SDK 回報短超過 20 ms 時失敗；MP3 對位容許差為 40 ms。
- RSS 每集的 `pubDate` 改由集數決定，第 1 集最新、集數越大越舊，修訂內容時位置不變，YouTube 播放清單與 Podcast App 依發布時間排序時為第 1 集到最後一集。
- GitHub Pages 新增首頁與隱私權政策頁，供 YouTube 字幕同步的 Google OAuth 應用程式發布為正式版。
- 更換 Podcast 共用封面，並新增 `scripts/Test-CoverImage.ps1` 檢查封面規格。
- 新增 `docs/synthesis-operations.md`，說明估算、預算、校準、分批執行、閘門失敗與快取的操作。

### BREAKING CHANGES

- 首次發布後，30 集的 RSS guid 同時改變，Podcast App 會將各集視為新的一集，YouTube 會重新建立 30 支影片。YouTube 字幕同步完成後，舊版影片會被刪除，舊影片的觀看紀錄與留言隨之消失。
- 合成改由 `PodcastSynthesis` 工具執行，`Convert-Podcast.ps1` 不再以 Azure REST 直接合成，原有的字元批次參數隨之移除。

## v2.2.1 (2026-08-01)

### Bug Fixes

- 修正 Podcast RSS 音檔連結與 GitHub Release 資產名稱不一致，避免播放時回傳 404。

## v2.2.0 (2026-08-01)

### New Features

- 新增 Podcast RSS feed 發布流程，將節目資訊與封面圖部署至 GitHub Pages。
- 補充 30 集現代技術詞彙，校正技術內容並加入縮寫與易誤讀單字的 SSML 發音標記。

## v2.0.0

### New Features

- 新增 `podcast-episode` Skill，提供 Episode XML 標準模板、Pattern 選用規則與格式防範規則，供 AI 生成集數內容使用。
- 新增 `podcast-vocab` Skill，定義詞彙缺口評估與分組擴充流程，供定期補充各集單字使用。
- 新增 GitHub Actions `release.yml`：push tag 觸發時建立 GitHub Release，支援手動指定 tag 重跑，並自動比對前後 tag 差異、呼叫 TTS 腳本轉換變更的 XML，將 MP3 上傳至 Release Assets（含三次 retry 機制）。
- `release.yml` 在呼叫 TTS 前會先驗證 tag 格式、GitHub Release、`TTS_KEY` 與 `TTS_REGION`，避免設定錯誤時消耗 TTS 額度。
- 擴充全部 30 集詞彙，補充現代技術主流單字、補齊單例句詞彙的第二例句，並依功能領域重新分組。
- `.agent/skills/` 取代原有 `.agent/workflows/` 作為 AI 技能定義目錄。
- 移除舊版 `generate_mock_discussion` workflow。

### BREAKING CHANGES

- `assets/` 目錄已從版控移除，既有 MP3 需從 GitHub Release 下載。
