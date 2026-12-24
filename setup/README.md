# 從原始碼設定 AutoVPN

**使用 Windows 64 位元綠色版時，直接開啟 `AutoVPN.exe` 即可。** [下載 v1.4.0 完整包](https://github.com/yokito0305/NTUT_AutoConnectVPN/releases/download/v1.4.0/NTUT_AutoVPN_v1.4.0.zip) 後請完整解壓縮，無須執行 `Setup.bat` 或另行下載 OpenConnect。

## 使用 Git 或 GitHub 的 Source code 壓縮檔

1. 將原始碼放在可寫入的獨立資料夾。請使用 Windows PowerShell 5.1。
2. 雙擊專案根目錄的 `Setup.bat`，或執行 `setup\Start-Setup.bat`。兩個入口都會啟動 `setup\Invoke-Setup.ps1`。
3. 若缺少 `bin\openconnect.exe`，腳本會從最新的 GitHub Release 下載 `openconnect-core-win64.zip`。解壓縮前會清空專案的 `bin\`，請將個人檔案放在其他地方。若執行檔已存在，腳本會略過下載。
4. 腳本會檢查 `config\config.ps1`。完成後可以[使用 BAT 設定帳密與連線](../README.md#第一次連線)。若要使用系統匣，請再[編譯 AutoVPN.exe](../README.md#開發與測試)。

## 從 PowerShell 執行

以下指令均從專案根目錄執行。請依需要選用。

```powershell
# 下載缺少的 OpenConnect 並檢查設定
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\setup\Invoke-Setup.ps1

# 略過下載，只檢查設定
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\setup\Invoke-Setup.ps1 -SkipOpenConnect

# 使用自己維護的 GitHub 儲存庫
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\setup\Invoke-Setup.ps1 -GitHubRepo "your-username/your-repo"

# 列出專案結構、設定與 OpenConnect 的檢查結果
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\setup\Test-Setup.ps1
```

預設儲存庫為 `yokito0305/NTUT_AutoConnectVPN`。自訂儲存庫的最新 Release 需提供符合命名規則的 Windows 64 位元 OpenConnect 壓縮檔，且解壓縮後的 `openconnect.exe` 必須位於 `bin\` 根目錄。
