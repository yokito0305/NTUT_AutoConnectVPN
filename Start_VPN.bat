@echo off
:: D:\Program Files\script\Start_VPN.bat
:: 切換到正確目錄
cd /d "%~dp0"

:: 路徑設定
set "ROOT=%~dp0"
set "PS_SERVICE=%ROOT%src\AutoVPN_Service.ps1"

:: 以單一提權呼叫服務腳本；腳本本身會在需要時開啟互動式設定並且顯示視窗
:: Only pass a fixed choice to the elevated service. Never pass INI contents as arguments.
powershell -NoProfile -Command "$first=$false; $gate=[Threading.Mutex]::new($false,'Local\NTUT_AutoVPN_Maintenance',[ref]$first); try { if (-not $first) { Write-Warning 'AutoVPN is busy.'; exit 1 }; $mode='EspPreferred'; if ((Get-Content -LiteralPath (Join-Path $env:ROOT 'AutoVPN.ini') -ErrorAction SilentlyContinue) -contains 'transport=HttpsOnly') { $mode='HttpsOnly' }; Start-Process -FilePath (Join-Path $PSHOME 'powershell.exe') -ArgumentList '-NoProfile','-ExecutionPolicy','Bypass','-File',([string][char]34+$env:PS_SERVICE+[char]34),'-Transport',$mode -Verb RunAs -WindowStyle Hidden } finally { $gate.Dispose() }"

exit /b
