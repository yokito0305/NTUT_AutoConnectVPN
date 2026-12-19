# NTUT AutoVPN

在 Windows 上使用 OpenConnect 和 PowerShell 連線到臺北科技大學 VPN。預設採用 GlobalProtect 協定，連線建立後由背景服務監控。

> **登入失敗三次可能導致 IP 被封鎖。** 若啟動後沒有看到視窗，請先查看 `vpn_history.log`。每次手動執行 `Start_VPN.bat` 都可能再次送出帳密，請勿連續點擊。

## 快速開始

### 使用目前的 main 分支

需要 UTF-8 編碼修正和登入失敗保護時，請使用這個版本。在 PowerShell 執行以下指令，安裝程式會下載 OpenConnect 至 `bin\` 並檢查設定。

```powershell
git clone https://github.com/yokito0305/NTUT_AutoConnectVPN.git
cd NTUT_AutoConnectVPN
.\Setup.bat
```

### 使用發行版壓縮檔

從 [GitHub Releases](https://github.com/yokito0305/NTUT_AutoConnectVPN/releases) 下載包含 OpenConnect 的壓縮檔，解壓縮至有寫入權限的資料夾。舊版壓縮檔可能尚未包含下列修正，請先確認發行說明。

### 第一次連線

1. 執行 `Set_VPN_Credential.bat`，輸入學校 VPN 帳號與密碼。密碼輸入時會隱藏。這一步只在本機儲存，**不會向學校驗證帳密**。
2. 視窗可能在輸入後立即關閉。確認專案目錄下的 `vpn_cred.xml` 已建立或更新，再執行一次 `Start_VPN.bat` 並同意系統管理員權限要求。
3. 查看 `vpn_history.log` 最新一筆啟動紀錄。出現 `VPN tunnel established.` 代表服務已確認 VPN 隧道建立。

也可以直接執行 `Start_VPN.bat`。若沒有可用的憑證，服務會開啟設定視窗，儲存完成後接著登入，無須再次啟動。

## 日常操作

| 批次檔 | 用途 |
| --- | --- |
| `Start_VPN.bat` | 在背景啟動服務。已有監控服務或 OpenConnect 程序時，略過新登入。 |
| `Check_VPN.bat` | 查看 OpenConnect 程序與執行時間。請搭配日誌確認隧道是否建立。 |
| `Stop_VPN.bat` | 停止監控服務及所有 OpenConnect 程序。若有其他 OpenConnect 連線，也會一併中斷。 |
| `Set_VPN_Credential.bat` | 更新本機帳密，服務下次啟動時讀取。 |

## 登入與重連規則

服務以無 BOM 的 UTF-8 寫入一行密碼，接著關閉標準輸入。OpenConnect 使用非互動模式，不會由腳本自動補送第二行密碼。

| 情況 | 服務行為 |
| --- | --- |
| 初次驗證失敗、收到 HTTP 512 或要求額外輸入 | 停止，不重試。 |
| 60 秒內未收到 `Configured as …, with SSL` | 停止，避免把仍在執行的程序誤判為已連線。 |
| 確認建立隧道後未滿 30 秒就結束 | 停止，避免短時間反覆登入。 |
| 隧道維持至少 30 秒後中斷，且未偵測到驗證錯誤 | 預設等待 5 秒後重連一次。重連失敗就停止。 |

重連延遲可在 [config/config.ps1](config/config.ps1) 的 `Config_ReconnectDelaySeconds` 調整。調整延遲不會讓登入失敗觸發重試。

## 故障排除

在專案目錄執行以下指令可以查看近期紀錄，不會啟動 VPN。

```powershell
Get-Content .\vpn_history.log -Tail 15
```

| 日誌或症狀 | 建議處理 |
| --- | --- |
| `Authentication failed or additional input required.` | 先停止嘗試並核對帳密。需要修改時，執行 `Set_VPN_Credential.bat`。 |
| `Tunnel setup timed out.` | 檢查網路和 OpenConnect 版本。若輸出語系或格式不同，服務可能無法辨識隧道建立訊息。 |
| `OpenConnect is already running.` | 先確認是否已有其他 VPN 連線，不要重複啟動。 |
| 啟動後沒有新日誌 | 檢查權限提示、資料夾寫入權限和 `bin\openconnect.exe`。若安裝失敗，請參閱[安裝指南](setup/README.md)。 |

### 為什麼相同帳密在部分 Windows 電腦上會失敗？

在系統字碼頁為 UTF-8（65001）的測試環境中，Windows PowerShell 5.1 建立子程序時會在密碼前寫入 BOM（`EF BB BF`）。離線測試重現了接收端讀到額外字元的情況，即使假密碼只包含 ASCII 字元也會發生。

修正後，服務會在建立程序前指定無 BOM 的 UTF-8。Windows PowerShell 5.1 會在啟動後還原原本的主控台輸入編碼。使用者不必變更 Windows 系統字碼頁或重新編譯 OpenConnect。此修正已在 Windows PowerShell 5.1 搭配 OpenConnect 9.12 的環境中成功建立 NTUT VPN 隧道。其他驗證錯誤仍須依日誌判斷。

## 本機檔案與隱私

- `vpn_cred.xml` 包含帳號和加密後的密碼。請在同一台電腦上使用相同的 Windows 帳戶。更換電腦或帳戶時請重新設定。
- `vpn_history.log` 記錄連線狀態。回報問題時只附必要的片段，先遮蔽帳號、主機名稱和其他識別資訊。
- 請勿上傳憑證、密碼或完整的驗證流量。

## 開發與測試

在專案根目錄使用 Windows PowerShell 5.1 和 Pester 3.4.0 執行離線測試。測試使用假帳密和本機替身，涵蓋密碼位元組、延遲驗證失敗、逾時與重連停止條件。

```powershell
Import-Module Pester -RequiredVersion 3.4.0
Invoke-Pester -Script ./test
```

- [測試說明](test/TEST_SUITE.md) · [設定參考](config/README.md) · [快速設定](config/QUICKREF.md)
- [OpenConnect 官網](https://www.infradead.org/openconnect) · [NTUT VPN 入口](https://vpn.ntut.edu.tw) · [回報問題](https://github.com/yokito0305/NTUT_AutoConnectVPN/issues)

本專案採用 [MIT 授權條款](LICENSE)。
