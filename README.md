# SsmsExtPoc — SSMS 19 擴充 PoC

參考 Redgate SQL Prompt 10 的架構（AsyncPackage + pkgdef CodeBase + 編輯器 Command Filter + 物件總管 HierarchyObject）。

## 功能

| 功能 | 位置 | 實作方式 |
|---|---|---|
| 顯示目前連線 | 工具 > SSMS Ext PoC | `ServiceCache.ScriptFactory.CurrentlyActiveWndConnectionInfo` |
| 格式化 SQL | 工具 > SSMS Ext PoC，或 `Ctrl+Alt+F` | SSMS 內建 ScriptDom（`TSql160Parser` + `Sql160ScriptGenerator`），有選取範圍時只格式化選取 |
| Snippet 展開 | 查詢編輯器輸入縮寫後按 `Tab` | `IVsTextView.AddCommandFilter` 攔截 `VSStd2K.TAB` |
| 物件總管右鍵選單 | Database / Table / View / StoredProcedure 節點 | `IContextService.ActionContext.CurrentContextChanged` → `HierarchyObject.AddChild` |

Snippet：`ssf`、`st100`、`scf`、`bt`（定義在 `Editor/SnippetCommandFilter.cs`）。

## 結構

```
SsmsExtPoc.sln
build.ps1                         建置（VS2022 MSBuild）
deploy/Install.ps1                部署（需系統管理員）
deploy/Uninstall.ps1              移除
src/SsmsExtPoc/
  SsmsExtPocPackage.cs            AsyncPackage 入口（ShellInitialized 時背景自動載入）
  SsmsExtPoc.vsct                 選單與快捷鍵 → 編譯成 Menus.ctmenu
  Commands/                       選單命令
  Editor/                         Command Filter、Snippet
  ObjectExplorer/                 右鍵選單
  Formatting/SqlFormatter.cs      ScriptDom 格式化
  Services/SsmsConnection.cs      取得連線
  Log.cs                          輸出視窗「SSMS Ext PoC」窗格
```

## 建置與部署

```powershell
.\build.ps1
# 以系統管理員身分執行，且 SSMS 需先關閉
.\deploy\Install.ps1
```

部署結果（與 Redgate 相同模式）：

- `C:\Program Files (x86)\SsmsExtPoc\SsmsExtPoc.dll`：真正的程式
- `SSMS 19\Common7\IDE\Extensions\SsmsExtPoc\SsmsExtPoc.pkgdef`：`CodeBase` 指向上面的 DLL

## 除錯

- 在 VS2022 選擇啟動設定檔「SSMS 19」按 F5（會以 `/log` 啟動 Ssms.exe），或附加到 `Ssms.exe`。
  注意：F5 前要先執行 `Install.ps1`，因為 SSMS 讀的是已部署的 pkgdef，CodeBase 指向安裝目錄。開發時可把 `-InstallDir` 指到 `bin\Debug` 省去重複複製。
- 套件沒有載入時，查看 `%AppData%\Microsoft\SQL Server Management Studio\19.0_IsoShell\ActivityLog.xml`。
- 執行期 log：檢視 > 輸出 > 「SSMS Ext PoC」。

## 注意事項

- `SqlWorkbench.Interfaces`、`SqlTools.VSIntegration` 等是 **SSMS 內部 API**，沒有官方支援，SSMS 升版後要重新驗證。Redgate 也為每個 SSMS 版本各做一顆轉接 DLL。
- SSMS 19 = VS2017 Shell（15.9）、32 位元。編譯參考使用 NuGet `Microsoft.VisualStudio.SDK 15.9.3`（ExcludeAssets=runtime），執行時使用 SSMS 內建組件。
- 移植到 SSMS 20/21：SSMS 21 改用 VS2022 Shell（17.x），而且是 64 位元，需要調整 SDK 版本、`PlatformTarget` 及 vsixmanifest 的 `InstallationTarget`。
- ScriptDom 重新產生 SQL 時會遺失註解，因此遇到含註解的 SQL 會先詢問。
