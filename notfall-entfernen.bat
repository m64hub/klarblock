@echo off
REM ============================================================
REM  KlarBlock - Notfall-Entfernung
REM  Entfernt KlarBlock (Version 1 und 2) vollstaendig, OHNE Wartezeit.
REM  Nur fuer Entwickler und defekte Installationen. Wird NICHT mit dem Installer ausgeliefert.
REM  Doppelklick genuegt, die Admin-Abfrage kommt automatisch.
REM ============================================================
REM Aus einer ZIP heraus gestartet? Dann liegt die Datei nur in einem Temp-Ordner.
echo "%~dp0" | find /i ".zip" >nul
if not errorlevel 1 (
  echo.
  echo Das Skript liegt noch in der ZIP-Datei.
  echo Bitte zuerst entpacken: Rechtsklick auf die ZIP ^> "Alle extrahieren ..."
  echo Dann im entpackten Ordner doppelt auf notfall-entfernen.bat klicken.
  echo.
  pause
  exit /b 1
)

REM Ohne Administratorrechte: sich selbst mit Admin-Abfrage neu starten.
net session >nul 2>&1
if errorlevel 1 (
  echo Administratorrechte werden angefordert. Bitte im naechsten Fenster auf "Ja" klicken ...
  powershell -NoProfile -ExecutionPolicy Bypass -Command "Start-Process -FilePath '%~f0' -Verb RunAs" >nul 2>&1
  if errorlevel 1 (
    echo.
    echo Die Admin-Abfrage wurde abgelehnt oder ist fehlgeschlagen.
    echo Alternativ: Rechtsklick auf die Datei ^> "Weitere Optionen anzeigen" ^> "Als Administrator ausfuehren".
    pause
  )
  exit /b
)

echo [1/6] Dienst und geplante Aufgaben entfernen ...
sc stop KlarBlock >nul 2>&1
sc delete KlarBlock >nul 2>&1
reg delete "HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Run" /v KlarBlock /f >nul 2>&1
schtasks /delete /f /tn "KlarBlock" >nul 2>&1
schtasks /delete /f /tn "KlarBlock-Waechter" >nul 2>&1

echo [2/6] Hintergrundprozess beenden ...
taskkill /f /im KlarBlock.exe >nul 2>&1
powershell -NoProfile -Command "Get-CimInstance Win32_Process | Where-Object { $_.CommandLine -like '*klarblock.py*' } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force }" >nul 2>&1
timeout /t 2 /nobreak >nul

echo [3/6] KlarBlock-Eintraege aus der Hosts-Datei entfernen ...
powershell -NoProfile -ExecutionPolicy Bypass -Command ^
  "$h = Join-Path $env:SystemRoot 'System32\drivers\etc\hosts';" ^
  "attrib -r $h;" ^
  "$t = [IO.File]::ReadAllText($h);" ^
  "$n = [regex]::Replace($t, '(?s)# >>> KlarBlock BEGIN.*?# <<< KlarBlock END <<<\r?\n?', '');" ^
  "for ($i=0; $i -lt 10; $i++) { try { [IO.File]::WriteAllText($h, $n, (New-Object Text.UTF8Encoding $false)); Write-Host '    Hosts-Datei bereinigt.'; break } catch { Start-Sleep -Seconds 1 } }"

echo [4/6] Browser-Richtlinien zuruecksetzen ...
reg delete "HKLM\SOFTWARE\Policies\Google\Chrome" /v DnsOverHttpsMode /f >nul 2>&1
reg delete "HKLM\SOFTWARE\Policies\Microsoft\Edge" /v DnsOverHttpsMode /f >nul 2>&1
reg delete "HKLM\SOFTWARE\Policies\BraveSoftware\Brave" /v DnsOverHttpsMode /f >nul 2>&1
reg delete "HKLM\SOFTWARE\Policies\BraveSoftware\Brave" /v TorDisabled /f >nul 2>&1
reg delete "HKLM\SOFTWARE\Policies\Mozilla\Firefox\DNSOverHTTPS" /v Enabled /f >nul 2>&1
reg delete "HKLM\SOFTWARE\Policies\Mozilla\Firefox\DNSOverHTTPS" /v Locked /f >nul 2>&1

echo [5/6] Programmdateien, Einstellungen und Apps-Eintrag loeschen ...
rmdir /s /q "%ProgramFiles%\KlarBlock" >nul 2>&1
rmdir /s /q "%ProgramData%\KlarBlock" >nul 2>&1
reg delete "HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{7B3E2C1A-6F4D-4B8E-9C2A-5D1E8F0A9B47}_is1" /f >nul 2>&1
rmdir /s /q "%ProgramData%\Microsoft\Windows\Start Menu\Programs\KlarBlock" >nul 2>&1

echo [6/6] DNS-Cache leeren ...
ipconfig /flushdns >nul

echo.
sc query KlarBlock >nul 2>&1 && echo WARNUNG: Der Dienst ist noch da. Bitte PC neu starten und dieses Skript noch einmal ausfuehren.
echo KlarBlock wurde entfernt. Browser einmal komplett schliessen und neu oeffnen.
pause
