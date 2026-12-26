# AutoVPN 配置指南

本文檔說明 AutoVPN 系統的配置檔案結構與使用方式。

## 概述

`config/config.ps1` 管理 VPN 服務設定。系統匣的提醒、預估時限、圖示偏好與[下次連線模式](../README.md#選擇連線模式)保存在 `AutoVPN.ini`。

> **v1.5.0 綠色版**會核對 `config/config.ps1` 的內容。若要修改這個檔案，請先在方便斷線時停止 VPN，並依[開發與測試](../README.md#開發與測試)從原始碼重新編譯。透過選單切換連線模式、修改提醒或設定帳密都不需重新編譯。

## 配置檔案位置

```
AutoVPN/
├── config/
│   ├── config.ps1          # 主配置檔案（必要）
│   └── README.md           # 本文檔
├── src/
│   ├── AutoVPN_Service.ps1
│   ├── Check_VPN_Status.ps1
│   ├── Set_VPN_Credential.ps1
│   ├── Stop_VPN_Logic.ps1
│   └── lib/
│       └── vpn_common.ps1
└── ...
```

## 配置項目說明

### 1. OpenConnect 可執行檔路徑

**變數名稱**: `$Config_OpenConnectExe`

**預設值**: `.\bin\openconnect.exe`

系統匣使用套件內的 `bin\openconnect.exe`。BAT 腳本在找不到這份執行檔時，會再檢查 `C:\Program Files\OpenConnect-GUI\openconnect.exe`。

**範例**:
```powershell
$global:Config_OpenConnectExe = "C:\Custom\Path\openconnect.exe"
```

### 2. VPN 伺服器位址

**變數名稱**: `$Config_VpnServer`

**預設值**: `vpn.ntut.edu.tw`

**說明**: 要連接的 VPN 伺服器位址（域名或 IP）。

**範例**:
```powershell
$global:Config_VpnServer = "vpn.company.com"
```

### 3. VPN 協議

**變數名稱**: `$Config_VpnProtocol`

**預設值**: `gp`

**說明**: OpenConnect 使用的 VPN 協議。常見選項：
- `gp` - GlobalProtect（預設，適用於 Palo Alto Networks）
- `anyconnect` - Cisco AnyConnect
- `openconnect` - OpenConnect 原生協議

**範例**:
```powershell
$global:Config_VpnProtocol = "anyconnect"
```

### 4. 檔案名稱配置

#### PID 檔案名稱
**變數名稱**: `$Config_PidFileName`
**預設值**: `vpn_service.pid`
**說明**: 存儲服務進程 ID 的檔案名稱。

#### 日誌檔案名稱
**變數名稱**: `$Config_LogFileName`
**預設值**: `vpn_history.log`
每筆事件都會追加到檔尾。新的監控服務啟動時會檢查檔案大小，超過 1 MiB 才移至同目錄的 `vpn_history.previous.log`。自訂為 `campus.log` 時，上一份為 `campus.previous.log`。該名稱供輪替專用，下一次輪替會取代舊檔。請將自行備份的檔案另行命名。

#### 認證檔案名稱
**變數名稱**: `$Config_CredentialFileName`
**預設值**: `vpn_cred.xml`
**說明**: 存儲加密 VPN 認證的檔案名稱。

### 5. 重新連接設定

**變數名稱**: `$Config_ReconnectDelaySeconds`

**預設值**: `5`

**說明**：僅適用於已確認建立且維持至少 30 秒的連線。斷線後，服務會等待指定秒數再重連一次。若驗證失敗或 60 秒內未確認連線成功，服務會停止。

**範例**:
```powershell
$global:Config_ReconnectDelaySeconds = 15  # 15 秒後重連
```

### 6. 進程終止延遲

**變數名稱**: `$Config_ProcessTerminationDelaySeconds`

預設等待 `3` 秒。

**說明**: 強制終止 OpenConnect 進程後，等待多少秒以確保進程完全終止。增加此值可確保更可靠的進程清理。

## 使用配置

### 在腳本中載入配置

所有 AutoVPN 腳本都會自動載入配置檔案：

```powershell
# 1. 確定專案根目錄
$ScriptRoot = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Definition }
$RootDir = (Resolve-Path (Join-Path $ScriptRoot '..')).ProviderPath

# 2. 載入配置
$ConfigPath = Join-Path $RootDir 'config\config.ps1'
if (Test-Path $ConfigPath) {
    . $ConfigPath
} else {
    Write-Host "Error: configuration file not found"
    exit 1
}

# 3. 取得配置值
$OpenConnectExe = Get-VpnConfig -ConfigKey 'OpenConnectExe' -RootDir $RootDir
$Server = Get-VpnConfig -ConfigKey 'VpnServer' -RootDir $RootDir
```

### Get-VpnConfig 函數

**用途**: 取得配置值的標準函數

**語法**:
```powershell
Get-VpnConfig -ConfigKey <string> [-RootDir <string>]
```

**參數**:
- `ConfigKey` (必要): 配置鍵名，支持的值：
  - `PidFile` - PID 檔案完整路徑
  - `LogFile` - 日誌檔案完整路徑
  - `CredentialFile` - 認證檔案完整路徑
  - `OpenConnectExe` - OpenConnect 可執行檔路徑
  - `VpnServer` - VPN 伺服器位址
  - `VpnProtocol` - VPN 協議
  - `ReconnectDelay` - 重連延遲（秒）
  - `ProcessTerminationDelay` - 進程終止延遲（秒）

- `RootDir` (可選): 專案根目錄。若未指定，將自動確定。

**範例**:
```powershell
$pidFile = Get-VpnConfig -ConfigKey 'PidFile'
$reconnectDelay = Get-VpnConfig -ConfigKey 'ReconnectDelay'
```

### Test-VpnConfig 函數

**用途**: 驗證配置的完整性和正確性

**語法**:
```powershell
Test-VpnConfig
```

**檢查項目**:
- OpenConnect 可執行檔是否存在
- VPN 伺服器位址是否已配置
- 重連延遲是否為正數

**返回值**:
- `$true` - 配置有效
- `$false` - 配置存在問題（錯誤信息會輸出到控制檯）

**範例**:
```powershell
if (-not (Test-VpnConfig)) {
    Write-Host "Configuration error detected"
    exit 1
}
```

## 配置修改指南

### 更改 VPN 伺服器

編輯 `config/config.ps1`：

```powershell
# 修改此行
$global:Config_VpnServer = "your-new-vpn-server.com"
```

### 更改 OpenConnect 路徑

如果 OpenConnect 安裝在自訂位置：

```powershell
$global:Config_OpenConnectExe = "D:\Tools\openconnect.exe"
```

### 調整重連延遲

減少重連等待時間（例如改為 5 秒）：

```powershell
$global:Config_ReconnectDelaySeconds = 5
```

### 變更認證儲存位置

修改認證檔案名稱（檔案仍會儲存在專案根目錄）：

```powershell
$global:Config_CredentialFileName = "my_vpn_credentials.xml"
```

## 環境變數依賴

配置系統依賴 `$env:LOGFILE` 環境變數來設定日誌輸出位置。所有腳本在載入配置後都會設置此變數：

```powershell
$env:LOGFILE = $LogFile
```

## 驗證配置

運行以下命令驗證配置是否正確：

```powershell
# 進入 AutoVPN 目錄
cd "d:\Program Files\AutoVPN"

# 載入並驗證配置
powershell -NoProfile -Command @"
. .\config\config.ps1
Test-VpnConfig
Write-Host "OpenConnect: $(Get-VpnConfig -ConfigKey 'OpenConnectExe')"
Write-Host "VPN Server: $(Get-VpnConfig -ConfigKey 'VpnServer')"
"@
```

## 常見問題

### Q: 如何在多台電腦上使用不同的 VPN 伺服器？

A: 在每台電腦上編輯 `config/config.ps1` 中的 `$Config_VpnServer` 即可。

### Q: 能否在執行時動態修改配置？

A: 可以。配置值存儲在全域變數中，可在運行時修改。但修改不會持久化到檔案，建議直接編輯 `config/config.ps1`。

### Q: 配置檔案的編碼要求是什麼？

A: 與其他腳本相同，應使用 **UTF-8 with BOM** 編碼以確保 PowerShell 5.1 正確解析。

### Q: 如果 OpenConnect 路徑不存在會怎樣？

A: `Test-VpnConfig` 會返回 `$false`，服務啟動時會自動退出並顯示錯誤信息。

## 所有腳本配置集成

下表顯示各腳本如何使用配置：

| 腳本 | 使用的配置項 | 目的 |
|------|-----------|------|
| `AutoVPN_Service.ps1` | OpenConnectExe, VpnServer, VpnProtocol, CredentialFile, PidFile, LogFile, ReconnectDelay | 啟動和監控 VPN 連接 |
| `Check_VPN_Status.ps1` | LogFile | 顯示 VPN 連接狀態 |
| `Set_VPN_Credential.ps1` | CredentialFile | 只在本機儲存 VPN 認證 |
| `Stop_VPN_Logic.ps1` | PidFile, LogFile | 停止 VPN 服務 |

## 版本歷史

- **v1.0** (2025-12-11) - 初始配置系統實現
  - 集中式配置管理
  - 支持所有關鍵 VPN 參數
  - 配置驗證函數
  - 跨腳本統一配置載入
