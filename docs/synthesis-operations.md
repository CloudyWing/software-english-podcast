# 合成操作手冊

本文說明如何在花用 Azure TTS 額度之前估算字元數、設定每月預算與每分鐘請求上限、分批執行、執行校準、解讀 `report.json`，以及處理閘門失敗與快取。所有命令的工作目錄為儲存庫根目錄。

## 字元數估算

`estimate` 子命令離線計算待合成的字元數，不連線至 Azure，也不需要金鑰。

```powershell
dotnet run --project tools/PodcastSynthesis -c Release -- estimate --input-dir transcripts --output estimate.json
```

指定 `--input-list <txt>`（每行一個 XML 路徑）可取代 `--input-dir`，兩者擇一。指定 `--cache-dir <dir>` 時，工具會載入並驗證該目錄的 `cue-cache-NN.flac` 與 `cue-cache-NN.json`，並從估算中扣除命中的 cue。快取檔存在時需要 ffmpeg 解碼驗證，ffmpeg 不可用時結束碼為 5。

標準輸出的欄位如下。

| 欄位 | 說明 |
| --- | --- |
| `Cues` | 該集的 cue 總數 |
| `Chars` | 全部 cue 的計費字元數，重複的 SSML 各計一次 |
| `Unique` | 不重複的快取鍵數 |
| `Hits` | 命中快取的鍵數 |
| `CallCues` | 扣除快取命中與同集重複後，需要呼叫 Azure 的 cue 數 |
| `CallChars` | `CallCues` 對應的計費字元數 |

`CallChars` 是本次實際會花用的額度。`Chars` 與 `CallChars` 的差異來自快取命中，以及同一集內完全相同的 SSML 只合成一次。

指定 `--max-requests-per-minute <n>` 時，輸出另含預估時間。標準輸出最後一行為 `estimatedMinutes=<m> requestsPerMinute=<n>`，輸出 JSON 的 `requestsPerMinute` 與 `total.estimatedMinutes` 為同樣的值。`estimatedMinutes` 是 `CallCues` 除以 `n` 後無條件進位的分鐘數，只計入節流所需的時間，不含遇到 429 時的等待與每集的編碼時間。未指定該選項時，這兩個欄位為 `null`。

計費字元依 Azure 官方定義估算。`<speak>` 與 `<voice>` 標籤不計，其餘字元逐一計數，標籤與屬性照計，漢字每字計 2。官方文件未明述全形標點、標籤屬性與序列化空白的計法，估算值採保守算法，與實際計費的差異記錄於「估算與實際計費比對」。

## 設定每月預算

預算存放在 GitHub repository variable `TTS_MONTHLY_CHAR_BUDGET`，值為非負整數字元數。設定路徑為儲存庫 Settings，Secrets and variables，Actions，Variables 分頁，New repository variable。也可使用命令列設定。

```powershell
gh variable set TTS_MONTHLY_CHAR_BUDGET --body 300000
```

預算的比較規則如下。

- 比較對象是單次 workflow 執行的 `CallChars` 合計，工具不追蹤當月累計用量。使用者依 Azure 剩餘額度調整變數值。
- `CallChars` 大於預算時，`estimate` 結束碼為 6，輸出包含 `callChars` 與 `budget` 兩個數值，後續不會發出任何合成請求。
- 變數未設定、為空或不是非負整數時，`release.yml` 與 `calibrate-synthesis.yml` 會在合成之前失敗。
- 同一時段內兩次 workflow 執行各自比較預算，彼此不知道對方已花用的字元數。
- `release.yml` 的估算步驟先比較預算，預算通過後再比較預估時間，預估時間大於 240 分鐘時同樣在合成之前失敗，見「分批執行」。兩道閘門任一不通過，都不會發出合成請求。

## 每分鐘請求上限

Azure Speech 的免費層（F0）對即時文字轉語音的限額為每 60 秒 20 個請求，且不可調整，來源為 Microsoft Learn 的「Quotas and limits for Azure Speech」。超過限額時服務端回應 429（Too Many Requests）。合成工具以 `--max-requests-per-minute` 限制任一 60 秒內送出的請求數，CI 的預設值為 18，留 2 個請求的餘裕。

設定值的來源如下。

| 執行位置 | 設定方式 | 說明 |
| --- | --- | --- |
| CI | repo variable `TTS_MAX_REQUESTS_PER_MINUTE` | 未設定時為 18。值必須是正整數，否則 `release.yml` 與 `calibrate-synthesis.yml` 在合成之前失敗 |
| 本機 | `Convert-Podcast.ps1 -MaxRequestsPerMinute 18`，或環境變數 `TTS_MAX_REQUESTS_PER_MINUTE` | 兩者都未設定時不限制請求速率。使用 F0 時本機也建議設為 18 |

將 Azure Speech 資源升級為 S0 後，限額大幅放寬，將變數調高即可，例如 `gh variable set TTS_MAX_REQUESTS_PER_MINUTE --body 600`。CI 沒有「不限制」的設定值，以較大的整數取代。

工具收到 429 時，所有請求暫停 61 秒（一個完整的限額視窗加 1 秒），再繼續送出。單一 cue 的 429 最多重試 5 次，仍失敗時該集以結束碼 4 結束，已完成的 cue 照常寫入快取。連線失敗或逾時這類暫時性錯誤另外最多重試 3 次，等待 2、4、8 秒。本次收到的 429 次數記錄在 `report.json` 的 `throttle` 區塊，見「解讀 report.json」。

F0 的限額由整個 Azure 資源共用。`release.yml` 的 `generate-audio` job 與 `calibrate-synthesis.yml` 的 `calibrate` job 使用同一個 concurrency group `azure-speech-synthesis`，同一時間只有一個合成 job 執行，後到者排隊等待，不會並行送出請求而重複計費或互相觸發 429。同一個群組最多保留一個執行中與一個等待中的 job，第三個 job 到達時，原本等待中的那個會被取消，被取消的執行需要重新觸發。

這個限制只涵蓋這兩個 workflow。本機合成或其他使用同一個 Azure 資源的程式不受限制，同時執行時仍會互相消耗限額。可用下列命令查看這兩個 workflow 目前執行中或等待中的執行。

```powershell
gh run list --workflow release.yml --status in_progress
gh run list --workflow release.yml --status queued
gh run list --workflow calibrate-synthesis.yml --status in_progress
gh run list --workflow calibrate-synthesis.yml --status queued
```

## 分批執行

以 18 個請求每分鐘計算，30 集全部合成的節流時間超過 240 分鐘，目前的請求數與分鐘數以下方的 `estimate` 命令取得。`release.yml` 的 job 上限為 330 分鐘，合成步驟上限為 270 分鐘，且估算步驟在預估時間大於 240 分鐘時拒絕執行，因此第一批 30 集拆成兩次執行。

`release.yml` 的 `workflow_dispatch` 有 `episodes` 輸入，用來從本次變更的集數中篩選要處理的集數。逐字稿相對前一版沒有變更的集數要重做時，改用 `include_episodes`（見「強制重做集數」）。

| 寫法 | 範例 | 意義 |
| --- | --- | --- |
| 單一集數 | `03` | 只處理第 3 集 |
| 範圍 | `01-15` | 處理第 1 至 15 集 |
| 組合 | `01,03,07-09` | 以逗號分隔，處理第 1、3、7、8、9 集 |
| 空白 | 不帶輸入 | 處理全部變更集數 |

集數固定為兩位數，範圍不可反向。

```powershell
gh workflow run release.yml -f tag=vX.Y.Z -f episodes=01-15
```

`episodes` 非空時為分批模式，行為如下。

- 只對選取的集數估算、檢查預算與合成。選取結果為空時，偵測變更的步驟失敗。
- 彙整資產時，缺少 MP3 或 VTT 的集數只輸出警告。
- 不建立 RSS feed，不上傳 GitHub Pages，`publish-pages` job 略過。Pages 與 RSS 維持前一版。
- 選取的集數有任何一集未通過時，job 仍以失敗結束，步驟摘要列出未通過的集數。因合成失敗等與門檻無關的原因未通過時，以相同的 `episodes` 輸入重跑，快取還原成功且驗證通過時，已完成的 cue 不再計費。未通過驗證閘門的集數，依「閘門失敗處置」處理。

`Select-Episodes.ps1` 是 `release.yml` 使用的選取腳本，也可在本機產生集數清單，搭配 `estimate --input-list` 離線估算每一批的字元數與時間。

```powershell
pwsh scripts/Select-Episodes.ps1 -InputDir transcripts -Episodes 01-15 -OutputFile first.txt
dotnet run --project tools/PodcastSynthesis -c Release -- estimate --input-list first.txt --max-requests-per-minute 18 --output estimate-first.json
```

`-InputDir` 可改為 `-ListFile <txt>`，從每行一個 XML 路徑的清單選取，兩者擇一。不符合 `Episode NN - ` 檔名的行會被略過並輸出警告。選取結果為空時結束碼為 2，格式錯誤時為 1。

兩次執行之間，快取這樣接續。第一次執行在彙整資產時，先把全部集數的 cue 快取上傳到該 tag 的 Release。第二次執行（同一個 tag，不帶 `episodes`）逐集還原快取，該 tag 的該集成對且驗證通過時採用該 tag 的檔案，否則依序採用更早版本 tag 的檔案，因此快取還原成功且驗證通過時，第一次合成的 cue 在第二次全部命中，不再呼叫 Azure。第二次處理全部變更集數，第一次已完成的集數只需要解碼快取、編碼 MP3 與驗證閘門，其餘集數才呼叫 Azure。全部集數都通過時，第二次建立 feed 並部署 Pages。

預估時間閘門的計算方式為 `total.estimatedMinutes = ceil(callCues / 每分鐘請求上限)`。`estimatedMinutes` 大於 240 時，估算步驟以結束碼 1 結束，訊息含 `estimatedMinutes` 與 240，並提示改用 `episodes` 輸入分批，此時不會發出任何合成請求。推送版本 tag 自動啟動的執行沒有 `episodes`，處理全部集數，所以第一批的自動執行會在這道閘門停止。

逾時設定如下。`release.yml` 的 job 上限為 330 分鐘，合成步驟達 270 分鐘時被取消。取消之後，彙整步驟在 job 的剩餘時間內嘗試上傳快取。合成步驟被取消時不會寫出本輪通過的集數清單，已完成集數的 MP3 與 VTT 不會上傳，只有快取會上傳，重跑時這些集數由快取重新編碼 MP3，不重新合成。剩餘時間等於 330 分鐘減去 270 分鐘，再減去合成之前的步驟（取出程式碼、帶入前一版 MP3、建置、測試與估算）所用的時間，因此不保證有固定長度，job 達到上限時彙整步驟會被中止，快取的上傳也無法保證完成。彙整步驟完成後，已完成集數的快取不會因逾時而遺失。被取消時正在合成的那一集尚未寫入快取，該集已花用的字元可能無法重用，損失上限為一集。校準 workflow 的 job 上限為 120 分鐘，合成步驟為 90 分鐘。

合成步驟被取消或逾時之後，步驟 `Report interrupted run` 讀取各集的 `report.json`，在步驟摘要與錯誤標註列出已完成與未完成的集數，並指示重跑方式。`report.json` 的狀態為 `pass`、`gate-failed` 或 `encode-failed` 的集數視為已完成；合成失敗、沒有報告或報告無法讀取的集數列為未完成，其中可能包含被取消時仍在重試的集數。重跑時以相同輸入執行同一個 tag，分批模式使用相同的 `episodes` 輸入，已合成的 cue 由快取命中，不再計費。job 本身達到 330 分鐘上限而被取消時，這個步驟只有取消後的剩餘時間可用。⚠️ 待確認：job 逾時之後 `always()` 步驟的執行與可用時間，GitHub 官方文件未明述。

### 強制重做集數

`release.yml` 的 `workflow_dispatch` 另有 `include_episodes` 輸入，格式同 `episodes`。指定的集數會加入本次處理清單，即使其逐字稿相對前一版 tag 沒有變更，與變更清單合併後去除重複。用途是修改門檻或工具之後，讓閘門未通過的集數以新版工具重新評估，流程見「閘門失敗處置」。

```powershell
gh workflow run release.yml -f tag=vX.Y.Z -f include_episodes=05
```

規則如下。

- `episodes` 與 `include_episodes` 不可同時指定，同時指定時偵測變更的步驟失敗。
- 指定的集數沒有對應的逐字稿，或格式錯誤時，偵測變更的步驟失敗。
- 這個模式不是分批模式。彙整資產時照常檢查全部集數的 MP3 與 VTT 齊備，全部通過時建立 feed 並部署 Pages。尚未取得 MP3 或 VTT 的其他集數（例如第一批尚未完成）也需要一併列入，否則彙整資產時因缺件而失敗。
- 合併後的清單照常進入估算、預算閘門與預估時間閘門。快取完整命中時，重做已合成過的集數不呼叫 Azure。快取缺件、下載不完整或驗證失敗時，缺少的 cue 會重新合成並花用額度，通過預算閘門才會開始合成。估算步驟摘要的 `callChars` 可事先確認，為 0 表示全部命中快取。

### 彙整資產中斷後的修復

`Assemble complete release assets` 步驟以本次 tag Release 現有的資產為基準。步驟開始時先取得該 tag 的資產清單，清單中有 MP3 或 VTT 時，這些資產必須全部下載成功，下載失敗或缺少任何一個時步驟失敗，錯誤訊息列出缺少的檔案，步驟不上傳 MP3、VTT 與 ZIP，快取已在步驟開頭上傳，重跑同一個 tag 即可。清單中沒有某個副檔名的資產時，略過該副檔名的下載，缺少的集數從前一版補齊。在 Linux runner 上，清單與下載都區分副檔名的大小寫（此行為 GitHub CLI 官方手冊未明述），副檔名為大寫的資產（例如手動附加的 `Bonus.MP3`）不屬於下載對象，不影響這個步驟的成敗。

本輪通過的集數逐集上傳，每集先上傳 VTT，再上傳 MP3。任一上傳失敗時 job 立即失敗，不上傳 ZIP，也不建立 feed 與 Pages。步驟摘要與錯誤標註列出失敗的檔案，以及需要重做的集數（失敗的那一集與尚未上傳的集數）。

上傳失敗時，Release 上該集可能是新版 VTT 搭配前一版 MP3，也可能暫時沒有該集的 MP3，因為覆寫舊檔是先刪除再上傳，上傳失敗時舊檔已被刪除。沒有 MP3 時，`releases/latest/download/<檔名>` 取不到該集音檔，直到重做成功為止。之後的彙整把 Release 現有的檔案視為已發布的現況，不會自動修復這個狀態，所以必須重做該集。以同一個 tag 重做，集數取自步驟摘要的 `Episodes to redo`。一般執行使用 `include_episodes`。

彙整步驟被取消或逾時而在上傳途中結束時，步驟 `Report interrupted run` 依逐集的完成紀錄產生相同內容的摘要，列出尚未完成上傳的集數（被中斷的那一集也在其中）與重跑輸入。所有成對上傳都完成、只有 ZIP 未上傳時，摘要指示以相同輸入重跑。

```powershell
gh workflow run release.yml -f tag=vX.Y.Z -f include_episodes=05,06
```

分批模式（執行時指定了 `episodes`）的失敗改用 `episodes` 輸入，步驟摘要與錯誤標註也指示這個輸入。`include_episodes` 會把全部變更的集數納入處理，包含尚未合成的集數，並且不是分批模式。

```powershell
gh workflow run release.yml -f tag=vX.Y.Z -f episodes=05,06
```

快取在彙整步驟的開頭先上傳，重做時這些集數的 cue 命中快取，不呼叫 Azure。快取缺件、下載不完整或驗證失敗時，缺少的 cue 會重新合成並花用額度，先確認估算步驟摘要的 `callChars`。

### MP3 與 VTT 的成對記錄

Release 上的資產 `asset-versions.json` 記錄每集 MP3 與 VTT 的 SHA-256 雜湊。本輪通過的集數在逐集上傳之前，先把即將上傳的成對檔案寫入這份記錄。之後的每一次彙整，在上傳 MP3、VTT 與 ZIP 之前，先比對將要發布的 MP3 與 VTT 和記錄是否一致。上傳在 VTT 與 MP3 之間中斷時，Release 上是新版 VTT 搭配前一版 MP3，雜湊與記錄不符，下一次彙整會失敗。同一次執行中尚未輪到的集數也已寫入記錄，它們的檔案仍是舊版，同樣會被列出，步驟摘要與錯誤標註列出需要重做的集數與重跑輸入（分批模式為 `episodes`，其餘為 `include_episodes`）。該集重做通過後，記錄隨成對檔案更新。

- 本輪要替換的集數不檢查，因為它們在比對之後立即以新的成對檔案取代。
- 記錄只涵蓋由彙整步驟成對上傳過的集數，沒有記錄的集數不檢查。新 tag 的 Release 沒有記錄時，沿用前一版 Release 的記錄，所以前一版留下的不一致不會經由新 tag 被帶走。
- 分批模式只檢查本次選取的集數。未帶 `episodes` 的執行檢查全部集數。
- 這份記錄與其他資產一樣是先刪除再上傳。更新記錄的當下被中斷時，Release 上沒有本 tag 的記錄，之後的彙整改以前一版 Release 的記錄比對。本 tag 先前已重做過的集數，Release 上是新的檔案，前一版記錄卻還是舊的雜湊，這些集數可能被列為不一致，步驟摘要的重跑指示照做即可，快取完整命中時不會重複呼叫 Azure。前一版也沒有記錄時不檢查成對，直到該集重新上傳。記錄存在於 Release 卻下載失敗時，步驟在上傳任何 MP3、VTT 與 ZIP 之前失敗，重跑即可。
- 記錄檔不是有效的 JSON（例如內容毀損）時，步驟在上傳任何 MP3、VTT 與 ZIP 之前失敗，錯誤標註與步驟摘要指出是哪一個 Release 的記錄，以及處置方式。本 tag 的記錄毀損時，以 `gh release delete-asset <tag> asset-versions.json --yes` 刪除後重跑同一個 tag，只有這份記錄涵蓋的集數在重新上傳之前不檢查成對。前一版 Release 的記錄無法解析時，先重跑一次，仍然失敗再以同樣方式刪除前一版的記錄。
- 成對記錄只偵測不一致，不修復。修復方式是重做列出的集數。

### 合成前帶入前一版 MP3

RSS 的音檔連結指向 `releases/latest/download/<檔名>`。新版 Release 以非最新版本建立，從建立到切換之前，這個連結仍指向前一版 Release 與它的 MP3，不會缺檔。新版 Release 只在彙整資產完成、Pages 的 artifact 與兩份報告 artifact 上傳成功之後，由步驟 `Mark release as latest` 設為最新版本，新的 RSS 在這之後才由 `publish-pages` job 部署。切換失敗時 job 失敗，Pages 不部署，重跑同一個 tag 即可。

切換到部署完成之間有一段空窗，線上仍是前一版 RSS，而 `releases/latest/download` 已指向新版 Release。檔名沒有改變的集數在兩個版本都找得到。逐字稿標題改過的集數在新版 Release 是新檔名，前一版 RSS 指向的舊檔名在這段期間回傳 404，Pages 部署完成後恢復。切換之後 `publish-pages` 失敗時，404 持續到重跑同一個 tag 並部署成功為止。

執行的 tag 不是最高的版本 tag 時（例如重跑舊版本），只更新該 tag 的 Release 資產，不切換最新版本，也不部署 Pages，線上的 RSS 與字幕維持不變，步驟摘要與標註說明原因。要讓舊版本的 RSS 與字幕重新上線，需要以最高版本 tag 重跑。

`release.yml` 也在合成之前先執行步驟 `Carry over previous release MP3s`，把前一版 Release 的 MP3 上傳到新版 Release，使新版 Release 在切換為最新版本之前已含各集的 MP3。規則如下。

- 位置在偵測變更之後、驗證輸入與預算閘門之前，所以預算閘門或預估時間閘門失敗時，帶入也已完成。
- 沒有前一版 tag（首次發布）時略過。本輪沒有變更集數時照常帶入，使新版 Release 在彙整資產之前已有前一版的 MP3。
- 只處理 MP3，不帶入 VTT、ZIP 與快取。前一版 MP3 與 ZIP 內的 MP3 都會被找出，檔名對映到目前 `transcripts` 的檔名，`transcripts` 沒有對應集數的檔案略過。
- 新版 Release 已有同一集的 MP3 時略過，上傳不覆寫既有檔案，因此重跑與第二次執行不會把已更新的音檔換回前一版。是否已有同一集，依正規化後的完整檔名判定。GitHub 會把上傳檔名中的空白改為 `.`（例如 `Episode 02 - B.mp3` 在 Release 上是 `Episode.02.-.B.mp3`），比對時雙方都套用 `Build-Feed.ps1` 產生 RSS 連結的同一個規則：連續的非英數字元（`.`、`_`、`-` 除外）改為單一 `.`，副檔名比對時視為小寫。同一集在 Release 上以不同標題的檔名存在時，視為缺檔，以目前逐字稿的檔名上傳，使 RSS 指向的檔案存在。舊標題的檔案不刪除，彙整時同一集有多個檔案，與逐字稿同名的檔案優先，沒有同名檔案時使用舊標題的檔案，並輸出警告。彙整資產使用同一個判定，由 `scripts/Get-ReleaseAssetPlan.ps1` 提供。
- 前一版缺少某集 MP3 時，該集不補檔，步驟摘要列出缺少的集數。
- 步驟失敗不會中止 job。單一檔案上傳失敗只輸出警告，其餘檔案繼續。合成與最終的資產彙整不受影響。彙整資產時，MP3、VTT 與 ZIP 的內容以新版 Release 上已存在的資產為基準，新版 Release 沒有的集數才取自前一版 tag，只有本輪通過的集數以新合成的 MP3 與 VTT 覆寫同名舊檔，其餘已存在的 MP3 與 VTT 不會被刪除、重新上傳或換回前一版。Pages 與 RSS 讀取的檔案因此和 Release 上的 MP3、VTT 為同一版本。
- 步驟摘要列出已上傳、已存在而略過、前一版沒有 MP3 的集數與上傳失敗的數量。

分批期間，新版 Release 含部分新的 MP3，但它不是最新版本，Pages 上的 RSS 與音檔連結都仍是前一版，使用者與 YouTube 取得的是前一版音檔，不會看到新舊混合的狀態。最後一次執行完成時，新版 Release 才設為最新版本，新的 RSS 隨後部署。

## RSS 集數排序

RSS 每集的 `pubDate` 依集數決定，第 1 集最新、集數越大越舊。修訂內容使 guid 改變時，`pubDate` 不變。YouTube Studio 的 Podcast 設定有「預設影片順序」，依發布日期由新到舊排列時，第 1 集會顯示在最上面。

## 執行校準

校準 workflow 對單一集執行完整合成，產出 `report.json`，供日後重新檢視 A3、A4、A6 門檻使用。它使用既有的 `TTS_KEY`、`TTS_REGION` secrets，使用者不需要在本機持有金鑰。

```powershell
gh workflow run calibrate-synthesis.yml -f episode=01
```

可用的輸入如下。

| 輸入 | 預設值 | 說明 |
| --- | --- | --- |
| `episode` | `01` | 要校準的集數，兩位數 |
| `upload_cache` | `true` | 合成後是否將該集快取上傳至 Release 資產 |
| `cache_release_tag` | 空白 | 快取上傳目標的版本 tag，空白代表最新的 `vX.Y.Z` 版本 tag。還原時先使用該 tag 的快取，該集沒有成對且驗證通過的快取時，依序使用版本低於該 tag 的版本 tag（由新到舊，最多 5 個），版本高於該 tag 的 tag 不使用 |

執行前需注意下列事項。

- 校準會花用該集的 Azure 額度，工作流程先通過預算閘門才會合成。
- 校準同樣受每分鐘請求上限節流，讀取 repo variable `TTS_MAX_REQUESTS_PER_MINUTE`（未設定時為 18）。單集的合成時間約為該集 `CallCues` 除以上限的分鐘數，估算步驟的摘要會顯示 `estimatedMinutes`，但不設預估時間閘門。job 上限為 120 分鐘，合成步驟上限為 90 分鐘。
- 校準與 `release.yml` 的合成 job 共用同一個 concurrency group，不會同時執行，後到者排隊等待，見「每分鐘請求上限」。
- 該集已有快取時，命中的 cue 不會再次計費，但快取命中的 cue 不產生 A4 量測值。第一次校準請選尚無快取的集數。
- 結束碼 3（驗證閘門未通過）是可能的結果，此時 job 顯示失敗，但 artifact 與快取仍會保留。
- `workflow_dispatch` 的 workflow 檔必須存在於預設分支才能手動觸發。
- 校準完成後以 `gh run download <run-id> -n calibration-01` 取得 artifact，內容包含 `report.json`、`.mp3`、`.vtt` 與該集快取檔。

不花額度的探針是將 `TTS_MONTHLY_CHAR_BUDGET` 暫設為 `1`，再執行 `gh workflow run calibrate-synthesis.yml -f episode=01 -f upload_cache=false`。估算步驟只在待呼叫字元數 `callChars` 大於預算時以結束碼 6 失敗。該集有未命中快取的 cue 且 `callChars` 大於 1 時，job 在估算步驟失敗，摘要含 `callChars` 與 `budget`，Azure 資源的合成字元指標不會增加。`callChars` 為 0（該集全部命中快取）時估算會通過並繼續合成，但合成全部取自快取，不呼叫 Azure；`callChars` 為 1 時同樣通過，並會合成 1 個字元。測試後記得將變數改回實際預算。

## 解讀 report.json

`report.json` 的 `schema` 為 `synthesis-report.v1`。`status` 為 `pass`、`gate-failed`、`synthesis-failed` 或 `encode-failed`，`failedGates` 列出未通過的閘門編號。

`gates` 物件含 A1 至 A6，每個閘門有 `status`（`pass`、`warn`、`fail`、`na`）、`measured`、`threshold` 與 `worstCueIndex`。校準時需要的欄位如下。

| 門檻 | 閘門位置 | 逐 cue 量測欄位 | 目前門檻 |
| --- | --- | --- | --- |
| A3 靜音歸屬 | `gates.A3` | `cues[*].leadingSilenceSamples`、`cues[*].trailingSilenceSamples`，除以 24 為毫秒 | 超過 1500 ms 為 `warn`，超過 2500 ms 為 `fail` |
| A4 時長交叉檢查 | `gates.A4` | `cues[*].durationDiffMs`，為 SDK 回報時長減 PCM 換算時長 | 只在 PCM 比 SDK 回報時長短超過 20 ms 時為 `fail`；PCM 較長不計 |
| A5 MP3 接縫 | `gates.A5` | `totals.decodedSampleDiff`，為 MP3 解碼樣本數與總樣本數之差 | 576 樣本 |
| A6 內容對位 | `gates.A6` | `cues[*].onsetDiffSamples`，為解碼後與原始 PCM 的起音位置差 | 960 樣本 |

A1 與 A2 由整數樣本數推導，結構上恆成立，不需要校準。A5 已用 `ffprobe` 實測確認，同樣不校準。

快取命中的 cue 沒有 SDK 回報時長，其 `reportedDurationMs` 與 `durationDiffMs` 為 `null`，A4 只統計本次實際合成的 cue。短句的 PCM 會被補到最小長度，補白不計入回報時長（此為校準實測觀察，官方文件未明述），所以 PCM 比回報時長長屬正常現象，`gates.A4.measured` 取 `durationDiffMs` 與 0 的較大值。`characters` 區塊含 `estimatedAll`、`estimatedAzure`、`azureRequests` 與 `cacheHits`，`cache` 區塊記錄快取載入狀態與寫入的條目數。

`throttle` 區塊含 `maxRequestsPerMinute` 與 `rateLimitedResponses`。`maxRequestsPerMinute` 是本次生效的每分鐘請求上限，未設定時為 `null`。`rateLimitedResponses` 是本次收到的 429 次數。校準後該值為 0，表示 18 的設定足夠保守。該值大於 0 時，將 `TTS_MAX_REQUESTS_PER_MINUTE` 調低再執行下一批，例如 16。

## 估算與實際計費比對

校準前後各記錄一次 Azure 入口網站該 Speech 資源的合成字元指標（指標名稱為 `Synthesized Characters`），兩次的差值與 `characters.estimatedAzure` 比較，並記入下表。⚠️ 待確認：更新延遲以 Azure 入口網站實際顯示為準。

| 日期 | 集數 | `estimatedAzure` | 入口網站差值 | 差異 |
| --- | --- | --- | --- | --- |
|  |  |  |  |  |

估算值低於實際值時，表示 `BillableCharacterCounter` 的計費定義低估，需要調整後再進行下一批合成。估算值高於實際值屬於保守估算，預算閘門的判斷仍然安全。

## 閘門失敗處置

任一閘門為 `fail` 時工具結束碼為 3。`.mp3`、`.vtt` 與 `report.json` 照常寫出，已花用的字元不會浪費。各結束碼的意義如下。

| 結束碼 | 意義 | 輸出 |
| --- | --- | --- |
| 0 | 全部閘門通過 | `.mp3`、`.vtt`、`report.json` 與快取 |
| 1 | 未預期錯誤 | 不保證 |
| 2 | 輸入或 SSML 不支援 | 無輸出 |
| 3 | 驗證閘門未通過 | `.mp3`、`.vtt`、`report.json` 與快取 |
| 4 | 合成失敗 | `report.json` 與已完成 cue 的快取 |
| 5 | ffmpeg 失敗 | `report.json`，預檢通過後的失敗仍會更新快取 |
| 6 | `estimate` 預算超過 | 無（`--output` 仍寫出估算 JSON） |

在 `release.yml` 中，結束碼 3 的集數不會覆蓋 Release 的既有 MP3 與 VTT，輸出另存為 workflow artifact `gate-failed-outputs`（保留 14 天）。只要有任一集未通過，Pages 與 RSS 不會更新，job 以失敗結束，步驟摘要列出每集的結束碼、未通過閘門編號與量測值。

處置步驟如下。

1. 開啟 artifact `synthesis-reports` 中該集的 `report.json`，確認 `failedGates` 與各閘門的 `measured`。
2. 下載 `gate-failed-outputs`，抽聽第一個、中間與最後一個 cue。播放到 `startMs` 加該 cue 的前導靜音再加 300 ms，聽到的句子應與 VTT 該 cue 的顯示文字相同。`startMs` 前 100 ms 時顯示的應為前一個 cue。
3. 若量測值屬於可接受的合成特性，依 `report.json` 的實測值決定新門檻，修改 `SynthesisThresholds.cs`。量測值與新門檻的決策紀錄寫在 commit 訊息。
4. 提交修改，推送新的版本 tag，例如 `vX.Y.Z` 之後的 `vX.Y.(Z+1)`。`release.yml` 以 tag 指向的 commit 取出程式碼，門檻修改發生在原 tag 之後，以 `-f tag=vX.Y.Z` 重跑同一個 tag 仍使用舊門檻，所以需要新 tag。

   推送新 tag 自動啟動的執行不帶 `episodes` 與 `include_episodes`，行為依前一版 Release 的 VTT 而定。

   - 前一版有至少一個 VTT 時，只處理逐字稿相對前一版有變更的集數。沒有變更時不呼叫 Azure。帶入步驟照常執行，新 tag 的 Release 因此有前一版的 MP3。彙整資產時則因未通過的集數缺少 VTT 而失敗，不上傳 VTT 與 ZIP，也不建立 feed 與 Pages，這是預期的結果，Release 要到步驟 5 完成才有這些集數的 VTT。新 tag 的 Release 此時不是最新版本，RSS 的音檔連結仍指向前一版 Release，不會缺檔。
   - 前一版沒有任何 VTT 時（例如前一版 tag 的全部集數都未通過閘門），工作流程把全部逐字稿列入處理，沒有快取的 cue 會呼叫 Azure 並花用額度。額度由預算閘門與預估時間閘門把關，兩者任一未通過時，該次執行在合成之前失敗。

   要避免這個自動執行花用額度，推送前先將 `TTS_MONTHLY_CHAR_BUDGET` 暫設為 `1`。待呼叫字元數 `callChars` 大於 1 時，預算閘門在合成前以結束碼 6 失敗。`callChars` 為 0（全部 cue 命中快取）時閘門會通過，但合成全部取自快取，不呼叫 Azure。執行步驟 5 之前改回實際預算。
5. 以新 tag 帶入 `include_episodes` 手動執行，指定未通過閘門的集數，說明見「強制重做集數」。工作流程還原前一版 Release 的快取，快取完整命中時已合成的 cue 不再呼叫 Azure，閘門以新門檻重新評估。快取缺件、下載不完整或驗證失敗時，缺少的 cue 會重新合成並花用額度，估算步驟摘要的 `callChars` 可事先確認。其餘集數沿用前一版 Release 的 MP3 與 VTT，缺 MP3 或 VTT 的集數需一併列入。

   ```powershell
   gh workflow run release.yml -f tag=vX.Y.(Z+1) -f include_episodes=05
   ```

因合成失敗（結束碼 4）等與門檻無關的原因未通過時，不需要新 tag，以相同輸入重跑同一個 tag 即可。

## 快取與凍結範圍

每集的快取是兩個 Release 資產，名稱為 `cue-cache-NN.flac` 與 `cue-cache-NN.json`。FLAC 內是該集全部不重複 cue 依首次出現順序串接的 PCM（24 kHz、16-bit、單聲道），JSON 索引記錄每個快取鍵的起始樣本與樣本數。FLAC 解碼後的樣本與原始 PCM 逐位元組相同，每次載入都會驗證 `pcmSha256`。

快取鍵是工具實際送出的重建後 SSML 的 SHA-256。只改動一個 cue 的文字，只有該 cue 的鍵改變，Azure 呼叫數為 1。只修改 VTT 切分規則時，鍵不變，Azure 呼叫數為 0。劇本中的 `<?caption-zh ...?>` 字幕翻譯不送到 Azure，修改翻譯時鍵同樣不變。但翻譯屬於 XML 內容，修改後該集的內容版本會改變，發布後 YouTube 會重新建立該集影片。

快取檔毀損、索引欄位不符、解碼後樣本數或雜湊不符，或集數不符時，整集快取視為無效，全部重新合成並在成功後以新快取覆寫。

每個 Release 帶有 30 集完整快取。FLAC 與 JSON 索引必須成對才有效，還原因此逐集進行，由共用腳本 `scripts/restore-cue-cache.sh` 執行，`release.yml` 與 `calibrate-synthesis.yml` 使用同一支。還原的來源依序為目標 tag（`release.yml` 為本次 tag，校準為 `cache_release_tag`），以及版本低於目標 tag 的版本 tag，依版本由新到舊最多 5 個，版本高於目標 tag 的 tag 不作為來源。每個來源下載到各自的目錄，以 `verify-cache` 子命令驗證每集。該集第一個成對且驗證通過的來源勝出，之後的來源只下載尚未還原的集數。所有來源都沒有完整成對時，該集不還原，其 cue 重新合成。彙整時逐集上傳，先上傳 FLAC 再上傳 JSON 索引，只上傳 FLAC 與 JSON 索引同時存在的集數。還原時採用本次 tag 的成對檔案、且合成後 FLAC 與 JSON 索引內容都沒有變動的集數不重新上傳，工作流程輸出一行說明。從前一版 tag 採用或本次新產生的成對檔案，才上傳到本次 tag。上傳是先刪除同名資產再寫入，無法原子更新兩個檔案。上傳在某一集的兩個檔案之間中斷時，本次 tag 的該集快取（含本次 tag 先前執行已付費的 cue）可能失效，下次還原改用更早版本 tag 的成對檔案，那些版本沒有的 cue 會重新合成並重新計費，損失上限為一集。更早版本已付費的 cue 不會因配對不一致而失效。

中斷後即使改推新 tag 而不重跑同一個 tag，失效的配對也不會讓整集重新計費，因為還原會往版本更低的版本 tag 回溯，採用第一個驗證通過的成對檔案。只有目標 tag 與其下 5 個版本 tag 都沒有該集的完整成對時，該集才重新合成。仍建議中斷後先以同一個 tag 重跑。

`verify-cache` 子命令離線驗證目錄內每一集的快取，每集輸出一行 `NN loaded` 或 `NN invalid:<原因>`，驗證邏輯與合成時載入快取相同。目錄不存在時結束碼為 2，有快取檔但 ffmpeg 不可用時結束碼為 5，目錄內沒有快取檔時不輸出任何內容。

```powershell
dotnet run --project tools/PodcastSynthesis -c Release -- verify-cache --cache-dir cue-cache
```

下列項目屬於凍結範圍，自第一次將快取上傳至 Release 起不得改動。

- 工具將 Episode XML 切成 cue 的規則（`tools/PodcastSynthesis/Cues/` 的切句邏輯）。
- `SsmlCueBuilder` 的輸出，以及 `voice`、`mstts:express-as`、`prosody`、`lang` 屬性的沿用方式。
- 輸出格式 `Raw24Khz16BitMonoPcm`。

校準 workflow 的快取上傳也會啟動凍結。改動這些項目會使受影響的快取失效，成本是受影響 cue 的字元數，需要另行評估。VTT 切分規則、門檻、報告格式與 MP3 編碼參數不在凍結範圍，MP3 由快取的 PCM 重新編碼，不消耗額度。

## 第一批前置順序

第一批會合成全部 30 集，可能需要一個月的付費額度。Azure Speech 維持免費層（F0）時，每 60 秒只接受 20 個請求，第一批因此拆成兩次執行。下列步驟的順序不可調換，步驟 1 至 6 在推送版本 tag 之前完成，步驟 7 至 9 是合成本身。

1. 將 `release.yml`、`calibrate-synthesis.yml` 與相關程式合併至預設分支。`workflow_dispatch` 的 workflow 檔須存在於預設分支才能手動觸發。
2. 離線估算，不花額度。
   - 執行 `estimate --input-dir transcripts --max-requests-per-minute 18 --output estimate-all.json`，取得 30 集全量的 `callChars` 與 `estimatedMinutes`。
   - 以 `Select-Episodes.ps1 -InputDir transcripts -Episodes 01-15 -OutputFile first.txt` 與 `-Episodes 16-30 -OutputFile second.txt` 產生兩個清單，各自以 `estimate --input-list` 取得每一次執行的 `callChars` 與 `estimatedMinutes`。
   - 設定 `TTS_MONTHLY_CHAR_BUDGET`，值不小於兩次中較大的 `callChars`，並對照 Azure 剩餘額度。`TTS_MAX_REQUESTS_PER_MINUTE` 不設定即為 18。
3. 確認門檻已依第 1 集的校準結果定案（見 `SynthesisThresholds.cs`）。A3 超過 1500 ms 為警告、超過 2500 ms 為失敗；A4 只在 PCM 比回報時長短超過 20 ms 時失敗；A6 為 960 樣本。日後可再執行 `calibrate-synthesis.yml` 重新檢視門檻，並從 `throttle.rateLimitedResponses` 確認 18 的設定足夠保守。校準的快取會上傳到前一版 tag 的 Release。
4. 以 `scripts/Test-CoverImage.ps1` 確認 `feed/cover.png` 符合規格。
5. 確認 `Build-Feed.ps1` 產出的 guid 已帶入內容版本。第一批發布會以此 guid 部署 RSS，YouTube 會為各集建立新影片，舊影片由字幕同步刪除。YouTube 依新 guid 建立新影片為本專案實測結果，官方文件未明述。
6. 合成 workflow 共用同一個 concurrency group，不會並行執行，見「每分鐘請求上限」。同時知悉步驟 8 與步驟 9 之間，新版 Release 不是最新版本，RSS 與音檔連結仍是前一版，步驟 9 完成後才切換為新版。
7. 推送版本 tag。tag 推送自動啟動的 `release.yml` 預期在預算閘門或預估時間閘門失敗（全量的 `estimatedMinutes` 大於 240），不會發出任何合成請求，Azure 資源的合成字元指標不會增加。在這之前，`Carry over previous release MP3s` 會把前一版的全部 MP3 帶入新版 Release。新版 Release 不是最新版本，`releases/latest/download` 在這段期間仍取得前一版的音檔。可用下列命令確認帶入結果，預期結果為 30。

   ```powershell
   gh release view vX.Y.Z --json assets --jq '[.assets[].name | select(endswith(".mp3"))] | length'
   ```

8. 第一次執行，處理第 1 至 15 集。完成後確認 job 成功，Release 含 `cue-cache-01` 至 `cue-cache-15` 的 `.flac` 與 `.json`，且 `publish-pages` 為 skipped。有集數未通過閘門時，依「閘門失敗處置」處理。因合成失敗等其他原因未通過時，以相同輸入重跑。

   ```powershell
   gh workflow run release.yml -f tag=vX.Y.Z -f episodes=01-15
   ```

9. 第二次執行，不帶 `episodes`。第 1 至 15 集命中快取，第 16 至 30 集合成。30 集全部通過時建立 feed 並部署 Pages。第二次因合成失敗而失敗時，以相同輸入重跑，快取還原成功且驗證通過時，已完成的集數不再計費。有集數未通過閘門時，依「閘門失敗處置」處理。

   ```powershell
   gh workflow run release.yml -f tag=vX.Y.Z
   ```

重跑時，`Carry over previous release MP3s` 不會把已被新音檔取代的集數換回前一版。彙整資產也只覆寫本輪通過的集數，Release 上已存在的其他 MP3 與 VTT 不會被刪除或換回前一版。

`TTS_MONTHLY_CHAR_BUDGET` 未設定、預估時間大於 240 分鐘，或 `TTS_MAX_REQUESTS_PER_MINUTE` 不是正整數時，`release.yml` 會在任何合成之前失敗。步驟的順序由本文件規範，不由機制強制。

不花額度的探針是將 `TTS_MONTHLY_CHAR_BUDGET` 暫設為 `1`，再以 `-f episodes=01-15` 觸發 `release.yml`。預算閘門只在 `callChars` 大於預算時以結束碼 6 失敗，第一批尚無快取，`callChars` 大於 1，因此 job 會在預算閘門失敗，步驟摘要含 `callChars`、`budget` 與 `estimatedMinutes`。若該批全部命中快取（`callChars` 為 0），閘門會通過，合成取自快取而不呼叫 Azure。測試後將變數改回實際預算。
