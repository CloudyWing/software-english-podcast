# YouTube GUID 變更驗證

此工作流程會暫時以 RSS 與封面覆蓋 GitHub Pages 的內容。下一次 Release 部署會恢復 Pages 內容。

執行以下命令後，在 72 小時內觀察 YouTube 頻道：

```powershell
gh workflow run poc-guid-change.yml
```

## 觀察項目

- P1：Episode 30 出現新的 videoId，且舊影片仍在。
- P2：新影片預設為公開。
- P3：新影片說明包含 `content-version: poc`。
- P4：記錄舊影片是否自動移除。

## 成功判定

P1、P2、P3 均成立時為成功。P4 僅供記錄。

## 失敗處置

向需求分析師回報觀察結果，停止後續 YouTube 同步階段。可評估申請 YouTube API 稽核後公開上傳，或由使用者手動刪除舊影片並重新觸發 ingestion。若 P3 未成立，另評估以標題標記版本。
