# 配置快速參考

快速查看和修改 AutoVPN 服務設定。

> v1.4.0 的系統匣會核對 `config/config.ps1`。修改此檔後必須依[開發與測試](../README.md#開發與測試)重新編譯。修改前請先在方便斷線時停止 VPN。[切換連線模式](../README.md#選擇連線模式)、設定帳密與調整到期提醒可直接使用系統匣選單。

## 當前配置值

執行以下命令查看所有當前配置：

```powershell
cd ".\AutoVPN"
. .\config\config.ps1

# 顯示所有配置
@(
    'OpenConnectExe',
    'VpnServer',
    'VpnProtocol',
    'ReconnectDelay',
    'ProcessTerminationDelay',
    'PidFile',
    'LogFile',
    'CredentialFile'
) | ForEach-Object {
    $value = Get-VpnConfig -ConfigKey $_
    Write-Host "$_`: $value"
}
```

## 常用配置修改

### 1. 更改 VPN 伺服器

在 `config/config.ps1` 搜尋 `Config_VpnServer`。

```powershell
# 修改前
$global:Config_VpnServer = "vpn.ntut.edu.tw"

# 修改後
$global:Config_VpnServer = "your-vpn-server.com"
```

### 2. 更改 OpenConnect 路徑

系統匣需要套件內的 `bin\openconnect.exe`。若只使用 BAT，預設會優先使用同一份檔案。下方示範調整 BAT 找不到內附執行檔時使用的備用路徑。

```powershell
# 修改前
$SystemOpenConnectExe = "C:\Program Files\OpenConnect-GUI\openconnect.exe"

# 修改後
$SystemOpenConnectExe = "D:\Tools\openconnect\openconnect.exe"
```

### 3. 調整重連延遲

重連延遲只適用於已穩定連線至少 30 秒且沒有驗證或路由錯誤的隧道。驗證失敗後會停止。

```powershell
# 修改前（5 秒）
$global:Config_ReconnectDelaySeconds = 5

# 修改後（30 秒）
$global:Config_ReconnectDelaySeconds = 30
```

### 4. 更改 VPN 協議

在 `config/config.ps1` 搜尋 `Config_VpnProtocol`。

```powershell
# 修改前（GlobalProtect）
$global:Config_VpnProtocol = "gp"

# 修改後（Cisco AnyConnect）
$global:Config_VpnProtocol = "anyconnect"
```

## 驗證配置修改

修改後執行以下命令驗證：

```powershell
cd "d:\Program Files\AutoVPN"
powershell -NoProfile -Command @"
. .\config\config.ps1
if (Test-VpnConfig) {
    Write-Host "✓ 配置有效" -ForegroundColor Green
} else {
    Write-Host "✗ 配置存在問題" -ForegroundColor Red
}
"@
```

## 配置參考表

| 配置項 | 變數名稱 | 預設值 | 說明 |
|-------|---------|-------|------|
| OpenConnect 路徑 | `Config_OpenConnectExe` | `.\bin\openconnect.exe` | 套件內的 OpenConnect 可執行檔 |
| VPN 伺服器 | `Config_VpnServer` | `vpn.ntut.edu.tw` | 目標 VPN 伺服器 |
| VPN 協議 | `Config_VpnProtocol` | `gp` | GlobalProtect(`gp`) 或 AnyConnect(`anyconnect`) |
| PID 檔案 | `Config_PidFileName` | `vpn_service.pid` | 服務進程 ID 檔案 |
| 日誌檔案 | `Config_LogFileName` | `vpn_history.log` | 連接日誌檔案 |
| 認證檔案 | `Config_CredentialFileName` | `vpn_cred.xml` | VPN 認證檔案 |
| 重連延遲 | `Config_ReconnectDelaySeconds` | `5` | 重連前等待秒數 |
| 進程終止延遲 | `Config_ProcessTerminationDelaySeconds` | `3` | 進程終止後等待秒數 |

## 配置檔案結構

```powershell
# 配置/config.ps1 檔案結構

# === OpenConnect Executable Path ===
$global:Config_OpenConnectExe = "..."

# === VPN Server Configuration ===
$global:Config_VpnServer = "..."

# === VPN Protocol ===
$global:Config_VpnProtocol = "gp"

# === File Paths ===
$global:Config_PidFileName = "vpn_service.pid"
$global:Config_LogFileName = "vpn_history.log"
$global:Config_CredentialFileName = "vpn_cred.xml"

# === Reconnection Settings ===
$global:Config_ReconnectDelaySeconds = 5

# === Process Cleanup ===
$global:Config_ProcessTerminationDelaySeconds = 3

# === Function to get full paths ===
function Get-VpnConfig { ... }

# === Validation Function ===
function Test-VpnConfig { ... }
```

## 故障排除

### 配置檔案未找到

**錯誤**: `Error: configuration file not found at ...`

**解決方案**: 確保 `config/config.ps1` 檔案存在於 AutoVPN 根目錄下。

### OpenConnect 路徑不存在

**錯誤**: `OpenConnect executable not found at: ...`

在 AutoVPN 根目錄執行下列指令，確認套件內的 OpenConnect 是否存在。

```powershell
Test-Path -LiteralPath .\bin\openconnect.exe
```

### 設定後仍無法連接

**步驟**:
1. 執行 `Test-VpnConfig` 驗證配置
2. 檢查 `vpn_history.log` 日誌檔案以查看詳細錯誤
3. 若需修正帳密，執行 `Set_VPN_Credential.bat` 只會更新本機憑證，不會送出登入請求。
4. VPN 帳密輸錯 3 次會鎖定帳號。鎖定期間再試會重新計時，反覆重試可能讓鎖定延長至數小時。請停止各裝置的自動重試，從最後一次嘗試起至少等滿 1 小時。詳見[北科大計網中心說明](https://cnc.ntut.edu.tw/p/404-1004-61679.php?Lang=zh-tw)。

## 支援的 VPN 協議

OpenConnect 支持多種 VPN 協議。常用的有：

| 協議代碼 | 協議名稱 | 說明 |
|---------|---------|------|
| `gp` | GlobalProtect | Palo Alto Networks VPN（最常見） |
| `anyconnect` | Cisco AnyConnect | Cisco 企業 VPN |
| `openconnect` | OpenConnect | OpenConnect 原生協議 |
| `f5` | F5 BIG-IP | F5 的 VPN 解決方案 |
| `pulse` | Juniper Pulse | Juniper VPN |

根據您的 VPN 伺服器類型選擇相應的協議。

## 備份配置

為了安全起見，建議備份配置檔案：

```powershell
# 建立備份
Copy-Item "d:\Program Files\AutoVPN\config\config.ps1" "d:\Program Files\AutoVPN\config\config.ps1.backup"

# 還原備份
Copy-Item "d:\Program Files\AutoVPN\config\config.ps1.backup" "d:\Program Files\AutoVPN\config\config.ps1"
```
