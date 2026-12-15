# YouTube 字幕同步設定

本文說明如何設定 YouTube 字幕同步。設定完成後，`youtube-sync.yml` 每天台北時間 03:17 自動執行，把每一集的 WebVTT 字幕上傳到對應的 YouTube 影片，並刪除同一集的舊版影片。

設定步驟需要由頻道擁有者本人操作，包含 Google Cloud 專案、OAuth 用戶端與 GitHub Secrets，這些都不會進入版本控制。

## 同步做了什麼

同步腳本 `scripts/Sync-YouTubeCaptions.ps1` 讀取已發布的 RSS，依下列規則運作。

- RSS 每個 item 的 guid 尾碼（例如 `sep-episode-05-a1b2c3d4` 的 `a1b2c3d4`）是該集的內容版本。腳本只處理內容版本與同步狀態不同的集數，沒有變動的集數不會呼叫 YouTube API。
- YouTube 從 RSS 建立影片時，會把說明欄的最後一行 `content-version: <內容版本>` 一併帶入（本專案實測結果，YouTube 官方文件未明述）。腳本以標題開頭為 `Episode N - ` 且說明欄含該內容版本的影片，作為該集的當前影片。
- 當前影片必須是公開狀態。腳本在該影片上傳字幕軌（語言 `zh-TW`，名稱 `Software English Podcast`），字幕來源是 RSS 的 `podcast:transcript` 連結。
- 字幕上傳成功之後，腳本刪除同一集的其他影片，也就是說明欄沒有 `content-version:` 標記，或標記與當前內容版本不同，而且發布時間早於當前影片的影片。發布時間不早於當前影片的影片可能是較新的版本，腳本不會刪除，只輸出警告。
- 腳本不會上傳影片。當前影片尚未由 YouTube 建立時，該集在下一次排程再處理。
- 同步狀態保存在儲存庫的 `youtube-sync-state` 分支，由 workflow 自動建立與更新，不需要手動維護。

> [!WARNING]
> 首次同步會刪除同一集的舊影片，包含修改內容之前的影片與沒有 `content-version:` 標記的影片。這些影片的觀看紀錄與留言會一併消失。刪除是不可復原的，首次同步前請確認要保留的影片。

## 建立 Google Cloud 專案

1. 以擁有 YouTube 頻道的 Google 帳號登入 [Google Cloud Console](https://console.cloud.google.com/)。
2. 開啟畫面上方的專案選單，選擇「新增專案」。
3. 專案名稱填入容易辨認的名稱，例如 `software-english-podcast`，其他欄位維持預設值，按「建立」。
4. 建立完成後，確認畫面上方的專案選單顯示的是剛建立的專案。

⚠️ 待確認：Google Cloud Console 的選單與按鈕名稱會隨介面改版調整，以實際畫面為準。

## 啟用 YouTube Data API v3

1. 確認目前專案是上一節建立的專案。
2. 開啟「API 和服務」，進入「程式庫」。
3. 搜尋 `YouTube Data API v3`，開啟後按「啟用」。

每個專案預設的每日配額為 10,000 單位。同步腳本每次執行預設最多使用 8,000 單位，超出時會停止並留待下一次排程。首次同步 30 集約需要 2 次排程執行，之後只有內容有變動的集數會花用配額。請求因連線失敗、429 或 5xx 而重送時，每次重送都再計入該呼叫的配額。

## 設定 OAuth 同意畫面並發布為 Production

同步 workflow 以 OAuth 取得存取權，需要先設定 OAuth 同意畫面。

1. 在「API 和服務」開啟「OAuth 同意畫面」，新版介面稱為 Google Auth Platform，按「開始使用」。
2. 填入應用程式名稱與使用者支援電子郵件。
3. 使用者類型選擇「外部」。個人 Google 帳號只能選擇「外部」。
4. 聯絡資訊填入自己的電子郵件，同意使用者資料政策後建立。
5. 開啟「資料存取」，按「新增或移除範圍」，加入下列範圍後儲存。

   ```text
   https://www.googleapis.com/auth/youtube.force-ssl
   ```

6. 開啟「品牌」，填入下列三項後儲存。應用程式標誌留空，上傳標誌後必須送交 Google 驗證。

   | 欄位 | 值 |
   | --- | --- |
   | 應用程式首頁 | `https://cloudywing.github.io/software-english-podcast/` |
   | 應用程式隱私權政策連結 | `https://cloudywing.github.io/software-english-podcast/privacy.html` |
   | 授權網域 | `cloudywing.github.io` |

   兩個頁面由 `release.yml` 隨 RSS 部署到 GitHub Pages，在第一批合成完成並部署 Pages 之後才存在，第一批的執行順序見[合成操作手冊](synthesis-operations.md)的「第一批前置順序」。首頁與隱私權政策網址是發布為 Production 的必要條件，缺少時「發布應用程式」無法點選。頁面尚未部署時，先完成前面的步驟並停在這裡，待 Pages 部署後再從本步驟接續。
7. 開啟「目標對象」，把發布狀態由「測試中」改為「正式版」（Production），按「發布應用程式」。

發布狀態必須是 Production。發布狀態為 Testing 時，Google 發給外部使用者的 refresh token 只有 7 天效期，7 天後同步會因 `invalid_grant` 失敗。

`youtube.force-ssl` 屬於敏感範圍。尚未通過 Google 驗證的應用程式在授權時會顯示「Google 尚未驗證這個應用程式」的警告畫面。這個應用程式只有自己使用，不需要送審，授權時依下列步驟繼續。

1. 在警告畫面選擇「進階」。
2. 選擇「前往 <應用程式名稱>（不安全）」。
3. 在授權畫面勾選要求的存取範圍，按「繼續」。

⚠️ 待確認：同意畫面與警告畫面的按鈕文字、發布按鈕所在的頁籤，以實際畫面為準。

## 建立 OAuth 用戶端

1. 在 Google Auth Platform 開啟「用戶端」，按「建立用戶端」。舊版介面位於「API 和服務」的「憑證」，選擇「建立憑證」再選「OAuth 用戶端 ID」。
2. 應用程式類型選擇「網頁應用程式」，名稱自訂，例如 `youtube-sync`。「電腦版應用程式」類型沒有重新導向 URI 欄位，Playground 授權時會出現 `redirect_uri_mismatch`。
3. 在「已授權的重新導向 URI」新增下列網址。網址必須完全相符，包含大小寫與結尾不加斜線。

   ```text
   https://developers.google.com/oauthplayground
   ```

4. 按「建立」，複製畫面顯示的用戶端 ID 與用戶端密碼。

用戶端密碼只在建立當下顯示，之後在用戶端頁面只看得到末四碼，遺失時只能新增密碼。請先記在安全的地方，下一步與寫入 GitHub Secrets 時使用。

## 取得 refresh token

refresh token 使用 Google 的 OAuth 2.0 Playground，搭配上一節建立的用戶端取得。

1. 開啟 [OAuth 2.0 Playground](https://developers.google.com/oauthplayground/)。
2. 按右上角的齒輪圖示，勾選「Use your own OAuth credentials」，填入用戶端 ID 與用戶端密碼，確認 Access type 為 Offline。
3. 在左側「Step 1」最下方的 `Input your own scopes` 欄位輸入下列範圍，按「Authorize APIs」。

   ```text
   https://www.googleapis.com/auth/youtube.force-ssl
   ```

4. 以擁有 YouTube 頻道的 Google 帳號登入。頻道屬於品牌帳號時，在帳號選擇畫面選擇該品牌帳號。
5. 出現「Google 尚未驗證這個應用程式」警告時，依「設定 OAuth 同意畫面並發布為 Production」一節的步驟選擇「進階」與「前往」，再授權。
6. 回到 Playground 的「Step 2」，按「Exchange authorization code for tokens」，複製畫面顯示的 `Refresh token`。

refresh token 等同帳號的長期存取權，請當成密碼保管，不要貼進文件、issue 或對話。

⚠️ 待確認：Playground 的選項名稱與步驟編號以實際畫面為準。

## 寫入 GitHub Secrets

同步 workflow 讀取下列三個 Secrets。

| Secret | 內容 |
| --- | --- |
| `YOUTUBE_CLIENT_ID` | OAuth 用戶端 ID |
| `YOUTUBE_CLIENT_SECRET` | OAuth 用戶端密碼 |
| `YOUTUBE_REFRESH_TOKEN` | 上一節取得的 refresh token |

在儲存庫網頁開啟 Settings，進入 Secrets and variables 的 Actions，用「New repository secret」逐一新增。也可以使用 GitHub CLI，命令會提示輸入值，輸入內容不會顯示在畫面上。

```powershell
gh secret set YOUTUBE_CLIENT_ID
gh secret set YOUTUBE_CLIENT_SECRET
gh secret set YOUTUBE_REFRESH_TOKEN
```

## 驗證（`mode=auth-check`）

`auth-check` 只呼叫一次 `channels.list`（1 配額單位），確認三個 Secrets 能換到存取權，不會變更任何資料。

```powershell
gh workflow run youtube-sync.yml -f mode=auth-check
gh run watch
```

`workflow_dispatch` 的 workflow 檔必須存在於預設分支才能手動觸發。工作成功時，`Synchronize` 步驟的輸出含下列內容，頻道名稱應該是自己的頻道。

```text
Authenticated. Channel: <頻道名稱>
```

## 首次同步與檢查

1. 確認 Pages 上的 RSS 已發布新版 guid，YouTube 也已依 RSS 建立新影片（依新 guid 重新建立影片為本專案實測結果，YouTube 官方文件未明述）。YouTube 讀取 RSS 需要一段時間，影片尚未建立時，同步會略過該集，輸出 `not ingested`。
2. 執行同步。

   ```powershell
   gh workflow run youtube-sync.yml -f mode=sync
   ```

3. 同步完成後執行唯讀檢查，確認每一集都只剩一支公開影片與一條字幕軌。

   ```powershell
   gh workflow run youtube-sync.yml -f mode=verify
   ```

   `verify` 逐集輸出影片數、公開影片數與字幕軌數，任何一集不是「1 支公開影片、1 條字幕軌」時，工作會以失敗結束，該行標示 `MISMATCH`。YouTube 自動產生的字幕不列入字幕軌數。

4. 之後不需要手動操作。排程每天執行，沒有集數變動時不會呼叫 YouTube API，也不會產生寫入。

排程由 `youtube-sync.yml` 的 `schedule` 觸發，GitHub 只會執行預設分支上的排程。

## 常見錯誤

| 訊息或現象 | 原因 | 處置 |
| --- | --- | --- |
| `invalid_grant` | refresh token 已失效。常見原因是發布狀態仍為 Testing（效期 7 天）、使用者撤銷了存取權、refresh token 超過 6 個月未使用，或用戶端密碼與 refresh token 不是同一個用戶端取得的 | 確認 OAuth 同意畫面的發布狀態為 Production，重新執行「取得 refresh token」，更新 `YOUTUBE_REFRESH_TOKEN`；用戶端密碼有變動時一併更新 `YOUTUBE_CLIENT_SECRET` |
| `quotaExceeded` | 當天的 YouTube API 配額已用完，配額於太平洋時間午夜重設 | 不需要處理。同步會停止並輸出警告，結束碼為 0，已完成的集數狀態保留，下一次排程繼續。首次同步 30 集需要跨 2 次排程 |
| `Quota budget ... would be exceeded` | 本次執行預計使用的配額超過 `-QuotaBudget`（預設 8,000） | 不需要處理，剩餘集數留待下一次排程 |
| `Secret ... is not set` | 三個 Secrets 有缺漏 | 依「寫入 GitHub Secrets」補齊 |
| `was not published before the current video` | 同集另有一支標記不同的影片，發布時間不早於當前影片，同步無法判斷它是舊版還是較新的版本，所以保留不刪 | 到 YouTube Studio 確認該影片，確定是舊版時手動刪除 |
| `No HTTP response was received` | 請求沒有送達 Google，常見原因是網路或 DNS 暫時中斷，括號內是原始錯誤 | 重新執行 workflow；反覆發生時依括號內的錯誤排查網路 |
| `Could not look up the branch` | 讀取 `youtube-sync-state` 分支時失敗，這與分支不存在不同，同步不會在狀態遺失的情況下執行 | 重新執行 workflow；反覆發生時檢查儲存庫存取權限 |
| `video ... is 'private', not public` | 當前影片不是公開狀態，同步為避免刪除唯一可播放的影片，會略過該集 | 到 YouTube Studio 把該影片改為公開，等下一次排程或手動執行同步 |
| `the VTT ... is not available` | 該集的字幕檔無法從 Pages 下載 | 確認 RSS 的 `podcast:transcript` 連結可以開啟，重新發布後再同步 |
| `The feed has N items, expected 30` | RSS 的集數不是 30，同步不做任何變更 | 確認 Pages 上的 `rss.xml` 完整，修正後重新發布 |
| `not ingested` | YouTube 尚未依新版 guid 建立影片（依新 guid 建立影片為本專案實測結果，官方文件未明述） | 等待 YouTube 讀取 RSS，下一次排程自動處理 |
