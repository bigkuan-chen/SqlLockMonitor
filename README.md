# SqlLockMonitor — SQL Server Table Lock 監控與解除工具

以 C#（.NET 9 WinForms）與 `Microsoft.Data.SqlClient` 開發的 Windows 桌面工具，可打包為**免安裝單一執行檔（`.exe`）**，協助 DBA 與開發人員快速查詢 SQL Server 全站資料表鎖定、追蹤阻塞源頭（Blocker），並在安全防護下執行 `KILL` 解除鎖定。

---

## 主要功能

- **跨全站即時監控**：連線至 `master` 即可一次撈取所有資料庫的 `OBJECT`、`PAGE`、`KEY` 鎖定與執行中 SQL。
- **自動反查資料表名稱**：透過 `WITH (NOLOCK)` + `LOCK_TIMEOUT 2000` 安全反查各資料庫的 `schema.TableName`（同時支援 `OBJECT` 的 `object_id` 與 `PAGE`/`KEY` 的 `hobt_id`），不會因 `Sch-M` 鎖卡死監控工具；若無權限則自動退回顯示原始 ID。
- **視覺化阻塞追蹤**：自動將等待中（`WAIT`）標示為**粉紅色**、阻塞源頭（`Blocker`）標示為**淺橘色**，並支援一鍵篩選阻塞鏈與資料庫關鍵字過濾。
- **安全 KILL 機制**：內建防呆檢查，禁止中斷系統背景程序（`SPID <= 50`）與工具自身連線（`@@SPID`），執行前跳出確認視窗並於執行後自動重新整理清單。
- **外部設定檔支援**：啟動時自動載入同目錄 `config.json` 預設連線與篩選參數。

---

## 環境與權限需求

### 執行環境
- **使用者（直接執行 `.exe`）**：Windows 10 / 11（64 位元），**免安裝 .NET Runtime**。
- **開發者（自行編譯）**：[.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0) 或更新版本（Windows 環境）。

### SQL Server 權限需求
- **查詢鎖定清單**：登入帳號至少需具備 `VIEW SERVER STATE` 權限。
  - 若要將 `Table / Object ID` 顯示為實際資料表名稱，帳號需能讀取目標資料庫的物件中繼資料（否則安全退回顯示數字 ID）。
- **解除鎖定（KILL）**：需具備 `ALTER ANY CONNECTION` 或 `sysadmin` 權限。
- **網路與防火牆**：本機須可連通目標 SQL Server 的 TCP `1433`（或自訂連接埠）。

---

## 操作手冊

### 1. 啟動與連線設定
1. 開啟 `SqlLockMonitor.exe`（若同資料夾尚無 `config.json`，程式會自動建立一份預設設定檔）。
2. 在上方「**連線設定**」區塊確認或修改以下欄位：
   - **伺服器 IP / Instance**：支援多種寫法：
     - 預設埠：`192.168.1.4`（自動套用 `config.json` 的 `port`，預設 `1433`）
     - 指定埠：`192.168.1.4,14330` 或 `192.168.1.4:14330`
     - 命名執行個體：`192.168.1.4\SQLEXPRESS`
   - **帳號**：SQL Server 登入帳號（SQL Server Authentication）
   - **密碼**：對應密碼（以 `*` 遮罩顯示）
3. 點擊 **「查詢 Table Lock」**（或在任一輸入框直接按 **Enter**）開始查詢。

### 2. 判讀鎖定清單

#### 列顏色說明
- **粉紅色**：狀態為 `WAIT`，代表此連線正被其他連線卡住等待釋放。
- **淺橘色**：此連線的 `SPID` 正阻塞其他連線（即阻塞源頭 `Blocker`）。
- **白／淺灰底**：一般運作中的正常鎖定（`GRANT`）。

#### 欄位說明
| 欄位 | 說明 |
| :--- | :--- |
| **SPID** | SQL Server 連線編號（`1`～`50` 為系統背景程序，`51` 以上為應用程式／使用者連線）。 |
| **Blocker ID** | 卡住此連線的來源 SPID；`0` 代表未被阻塞，非 `0` 代表正在等該 SPID 釋放鎖定。 |
| **資料庫** | 鎖定所在的資料庫名稱。 |
| **Table / Object ID** | 自動反查後的 `schema.資料表名稱`（如 `dbo.Orders`）；若無權限或物件已刪除則顯示原始 Object / Hobt ID。 |
| **資源類型** | 鎖定範圍大小：`OBJECT`（整張表）、`PAGE`（8 KB 資料頁）、`KEY`（單筆索引鍵／資料列）。 |
| **鎖定模式** | 常見模式：`S`（共享讀取）、`IS`（意圖共享讀取）、`X`（獨佔寫入）、`IX`（意圖獨佔寫入）、`U`（更新鎖）、`Sch-M`（結構修改鎖）。 |
| **狀態** | `GRANT`（已取得鎖定，正常執行）、`WAIT`（等待中，已被卡住）、`CONVERT`（等待鎖定升級）。 |
| **連線帳號 / 來源電腦** | 發起該連線的 SQL 登入帳號與用戶端主機名稱。 |
| **執行中的 SQL** | 該連線目前執行的 SQL 語法摘要（前 500 字元）。 |

### 3. 篩選與檢視完整 SQL
- **只顯示阻塞中 (WAIT / Blocker)**：勾選後僅保留等待中的連線與其對應的 Blocker，快速聚焦問題。
- **資料庫名稱篩選**：輸入關鍵字即時過濾（前端過濾，不分大小寫，不需重新查 DB）。
- **檢視完整 SQL**：**雙擊（Double-Click）** 任一資料列可開啟詳細視窗，檢視完整 SQL 內容並點擊 **「複製 SQL」**。

### 4. 解除鎖定（KILL）
1. 先找出狀態為 **`WAIT`**（粉紅色）的列，查看其 **`Blocker ID`**，並一路往上追到 `Blocker ID = 0` 的最源頭連線（淺橘色）。
2. 點選要中斷的資料列，點擊 **「刪除選取的 Lock (KILL)」**。
3. 在跳出的確認視窗核對 **SPID、來源電腦、資料庫名稱、連線帳號、鎖定模式** 後按「**是**」。
4. 執行成功後會強制中斷該 Session 並回滾其未提交交易，同時自動重新查詢更新清單。

> **安全保護**：工具會自動攔截並拒絕 `SPID <= 50`（系統程序）與工具自身連線（`@@SPID`）的 KILL 操作。

### 5. 常見錯誤排除
| 錯誤訊息 | 常見原因與處理方式 |
| :--- | :--- |
| **連線逾時或拒絕連線** | 確認伺服器 IP / Port（預設 `1433`）、SQL Server TCP/IP 協定是否啟用，以及目標主機 Windows 防火牆「遠端 IP 範圍 (Scope)」或公司跨網段防火牆是否已放行本機 IP。 |
| **登入失敗（錯誤碼 18456）** | 帳號或密碼錯誤，或 SQL Server 未開啟「SQL Server 及 Windows 驗證模式（混合模式）」。 |
| **權限不足（錯誤碼 297 / 300 / 6102）** | 查詢需 `VIEW SERVER STATE`；執行 KILL 需 `ALTER ANY CONNECTION` 或 `sysadmin`。 |

---

## `config.json` 設定檔規格

程式啟動時會自動讀取與 `SqlLockMonitor.exe` **同目錄**下的 `config.json`：
- 若檔案**不存在**：自動於同目錄建立一份預設 `config.json`。
- 若檔案**格式錯誤**：跳出警告提示並安全退回內建預設值，不會造成閃退。
- 讀取時支援 `//` 單行註解、尾隨逗號，且屬性名稱不分大小寫。

### 完整範例
```json
{
  "server_ip": "192.168.1.4",
  "port": 1433,
  "username": "administrator",
  "password": "",
  "database": "master",
  "trust_server_certificate": true,
  "timeout_seconds": 10,
  "only_blocking": false,
  "filter_db": ""
}
```

### 欄位定義
| 欄位名稱 | 型別 | 預設值 | 說明與正規化規則 |
| :--- | :---: | :---: | :--- |
| `server_ip` | `string` | `"192.168.1.4"` | 預設伺服器 IP 或 Instance（支援 `IP`、`IP,Port`、`IP:Port`、`IP\Instance`），讀取時自動去除前後空白。 |
| `port` | `int` | `1433` | 預設連接埠（僅在 `server_ip` 未指定 Instance 或明確埠號時附加）。若設定值 `<= 0` 或 `> 65535`，自動回復為 `1433`。 |
| `username` | `string` | `"administrator"` | 預設 SQL Server 登入帳號。 |
| `password` | `string` | `""` | 預設密碼。**建議維持空白**，於開啟程式後手動輸入，避免明文外洩。 |
| `database` | `string` | `"master"` | 初始連線資料庫（預設連至 `master` 以查詢全站鎖定）。若留空自動回復為 `"master"`。 |
| `trust_server_certificate` | `bool` | `true` | 是否信任伺服器自簽 SSL 憑證（內網環境多為 `true`）。 |
| `timeout_seconds` | `int` | `10` | 連線與指令逾時秒數。若設定值 `<= 0`，自動回復為 `10`。 |
| `only_blocking` | `bool` | `false` | 啟動時是否預設勾選「只顯示阻塞中 (WAIT / Blocker)」。 |
| `filter_db` | `string` | `""` | 啟動時預設填入的資料庫名稱篩選關鍵字。 |

> **安全性提醒**：`config.json` 已加入 `.gitignore`，請勿將含有真實內部環境密碼的 `config.json` 提交至 GitHub。

---

## 專案結構

```text
sqlLockSystem/
├── SqlLockMonitor/                # 主程式 (.NET 9 WinForms)
│   ├── Assets/app.ico             # 應用程式圖示
│   ├── Models/                    # AppConfig, ConnectionSettings, LockRecord
│   ├── Services/                  # SqlLockService, ObjectNameResolver, ConfigService,
│   │                              # LockFilter, KillValidator, SqlErrorClassifier
│   ├── UI/                        # MainForm, LockDetailDialog, AppIconProvider
│   ├── Program.cs
│   └── SqlLockMonitor.csproj
├── SqlLockMonitor.Tests/          # 單元與 UI 規格驗證測試
├── dblock_spec.yaml               # 系統設計規格書
├── .gitignore
└── README.md
```

---

## 開發、測試與編譯成執行檔

### 1. 還原套件與執行單元測試
在專案根目錄開啟 PowerShell 或終端機執行：

```powershell
dotnet run --project SqlLockMonitor.Tests\SqlLockMonitor.Tests.csproj
```

預期會看到所有測試項目顯示 `[PASS]`（含連線字串建置、資料表名稱解析、篩選器、KILL 驗證、錯誤分類、設定檔載入與 UI 元件規格檢查）。

### 2. 直接以開發模式啟動
```powershell
dotnet run --project SqlLockMonitor\SqlLockMonitor.csproj
```

### 3. 編譯並打包為單一獨立執行檔（`.exe`）
`SqlLockMonitor.csproj` 已預先設定以下發佈選項：
- `RuntimeIdentifier`: `win-x64`
- `SelfContained`: `true`（內含 .NET Runtime，目標電腦免安裝）
- `PublishSingleFile`: `true`（打包為單一 `.exe`）
- `IncludeNativeLibrariesForSelfExtract`: `true`
- `EnableCompressionInSingleFile`: `true`

執行以下指令即可產出單一執行檔：

```powershell
dotnet publish SqlLockMonitor\SqlLockMonitor.csproj -c Release -r win-x64 -o publish
```

編譯完成後會產生：
- `publish\SqlLockMonitor.exe`（單一獨立執行檔，約 53 MB）

### 4. 部署與分發
1. 將 `publish\SqlLockMonitor.exe` 複製到目標電腦任意資料夾。
2. （選用）於同資料夾放入自訂的 `config.json`（或直接執行讓程式自動產生預設檔後再修改）。
3. 雙擊 `SqlLockMonitor.exe` 即可使用。
