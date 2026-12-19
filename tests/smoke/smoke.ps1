# Rauchtest auf einem echten Windows (GitHub Actions): installieren, einrichten,
# Sperre und Popup-Erkennung pruefen, Deinstallationssperre pruefen, Notfall-Entfernung.
$ErrorActionPreference = 'Stop'
function Check($ok, $msg) { if ($ok) { Write-Host "OK   $msg" } else { Write-Host "FAIL $msg"; $script:failed = $true } }
function Send($obj) {
  $pipe = New-Object System.IO.Pipes.NamedPipeClientStream('.', 'KlarBlock.Control', 'InOut')
  $pipe.Connect(15000)
  $w = New-Object System.IO.StreamWriter($pipe); $w.AutoFlush = $true
  $r = New-Object System.IO.StreamReader($pipe)
  $w.WriteLine(($obj | ConvertTo-Json -Compress -Depth 5))
  $resp = $r.ReadLine() | ConvertFrom-Json
  $pipe.Dispose()
  return $resp
}
$hosts = "$env:SystemRoot\System32\drivers\etc\hosts"
$setup = Get-ChildItem output\KlarBlock-Setup-*.exe | Select-Object -First 1

# 1. Installieren
# Nicht -Wait: das wartet auch auf die gestartete Tray-App
$p = Start-Process $setup.FullName -ArgumentList '/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART' -PassThru
$p.WaitForExit()
Start-Sleep 5
$svc = Get-Service KlarBlock -ErrorAction SilentlyContinue
Check ($svc -and $svc.Status -eq 'Running') 'Dienst laeuft nach der Installation'
Check (-not (Select-String -Path $hosts -Pattern 'KlarBlock BEGIN' -Quiet)) 'Vor der Einrichtung keine Sperre'
Check ((Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{7B3E2C1A-6F4D-4B8E-9C2A-5D1E8F0A9B47}_is1' -ErrorAction SilentlyContinue) -ne $null) 'Eintrag unter Apps vorhanden'

# 2. Einrichten
$resp = Send @{ command = 'Setup'; reasons = @('Ich will frei sein.', 'Ich will Energie haben.', 'Ich will ehrlich sein.'); cooldownMinutes = 10; weeklyPauseMinutes = 60 }
Check $resp.ok "Einrichtung ueber Pipe ($($resp.error))"
Start-Sleep 3
Check (Select-String -Path $hosts -Pattern 'KlarBlock BEGIN' -Quiet) 'Sperre in der Hosts-Datei'
Check (Select-String -Path $hosts -Pattern 'api\.sec-tunnel\.com' -Quiet) 'Opera-VPN-Server in der Hosts-Datei'
Check ($resp.status.domainCount -gt 50000) "Mitgelieferte Listen geladen ($($resp.status.domainCount) Domains)"
Check ((Get-ItemProperty 'HKLM:\SOFTWARE\Policies\Google\Chrome' -ErrorAction SilentlyContinue).DnsOverHttpsMode -eq 'off') 'Chrome-Richtlinie gesetzt'

# 3. Aufruf einer gesperrten Seite landet beim Dienst
try { $page = Invoke-WebRequest 'http://pornhub.com/' -UseBasicParsing -TimeoutSec 10 } catch { $page = $_.Exception.Response }
$svcPid = (Get-CimInstance Win32_Service -Filter "Name='KlarBlock'").ProcessId
$owner80 = (Get-NetTCPConnection -LocalPort 80 -State Listen -ErrorAction SilentlyContinue | Select-Object -First 1).OwningProcess
Start-Sleep 1
$status = Send @{ command = 'Status' }
if ($owner80 -ne $svcPid) {
  # Auf GitHub-Rechnern belegt IIS (http.sys) Port 80. Dann wirkt die Sperre, nur ohne Popup bei http://.
  Write-Host "SKIP HTTP-Erkennung: Port 80 gehoert Prozess $owner80 (nicht KlarBlock)"
} else {
  Check ($status.status.attemptsToday -ge 1) "HTTP-Aufruf erkannt (Versuche heute: $($status.status.attemptsToday))"
}
try { Invoke-WebRequest 'https://www.pornhub.com/' -UseBasicParsing -TimeoutSec 10 | Out-Null } catch { }
Start-Sleep 1
$status2 = Send @{ command = 'Status' }
Check ($status2.status.attemptsToday -gt $status.status.attemptsToday) "HTTPS-Aufruf erkannt (SNI, Versuche heute: $($status2.status.attemptsToday))"

# 4. Hosts-Datei manipulieren -> wird repariert
$orig = Get-Content $hosts -Raw
Set-Content -Path $hosts -Value "127.0.0.1 localhost`r`n" -Encoding ascii
Start-Sleep 6
Check (Select-String -Path $hosts -Pattern 'KlarBlock BEGIN' -Quiet) 'Manipulierte Hosts-Datei repariert'

# 5. tor.exe wird beendet
Copy-Item "$env:SystemRoot\System32\ping.exe" "$env:TEMP\tor.exe"
$p = Start-Process "$env:TEMP\tor.exe" -ArgumentList '-n','100','127.0.0.1' -PassThru -WindowStyle Hidden
Start-Sleep 6
Check ($p.HasExited) 'tor.exe beendet'

# 5b. Opera-GX-VPN: eingeschaltet -> Opera beendet, VPN in der Profildatei aus
$gx = "$env:APPDATA\Opera Software\Opera GX Stable"
New-Item -ItemType Directory -Force $gx | Out-Null
# Erst Opera starten, dann das VPN einschalten (wie im echten Leben).
Copy-Item "$env:SystemRoot\System32\ping.exe" "$env:TEMP\opera.exe"
$op = Start-Process "$env:TEMP\opera.exe" -ArgumentList '-n','100','127.0.0.1' -PassThru -WindowStyle Hidden
Start-Sleep 1
'{"browser":{"x":1},"freedom":{"proxy_switcher":{"enabled":true,"automatic_connection":true,"country_code":"EU"}}}' | Set-Content "$gx\Preferences" -Encoding ascii
Start-Sleep 6
Check ($op.HasExited) 'Opera mit eingeschaltetem VPN beendet'
$prefs = Get-Content "$gx\Preferences" -Raw | ConvertFrom-Json
Check ($prefs.freedom.proxy_switcher.enabled -eq $false) 'Opera-VPN in der Profildatei ausgeschaltet'
$op2 = Start-Process "$env:TEMP\opera.exe" -ArgumentList '-n','8','127.0.0.1' -PassThru -WindowStyle Hidden
Start-Sleep 4
Check (-not $op2.HasExited) 'Opera ohne VPN laeuft normal'
$op2 | Stop-Process -Force -ErrorAction SilentlyContinue

# 6. Pause braucht Formular
$resp = Send @{ command = 'RequestPause'; minutes = 15 }
Check (-not $resp.ok) 'Pause ohne Formular abgelehnt'
$resp = Send @{ command = 'RequestPause'; minutes = 15; answers = @{ warum = 'Ein ausfuehrlicher Grund fuer den Test' } }
Check ($resp.ok) 'Pause mit Formular angefordert'
Check (Select-String -Path $hosts -Pattern 'KlarBlock BEGIN' -Quiet) 'Sperre bleibt waehrend der 10 Minuten Wartezeit'
Send @{ command = 'CancelPause' } | Out-Null

# 7. Deinstallieren ohne Anfrage wird verweigert
$unins = "${env:ProgramFiles}\KlarBlock\unins000.exe"
$p = Start-Process $unins -ArgumentList '/VERYSILENT','/SUPPRESSMSGBOXES' -PassThru
$p.WaitForExit()
Start-Sleep 3
Check ((Get-Service KlarBlock -ErrorAction SilentlyContinue) -ne $null) 'Deinstallation ohne Wartezeit verweigert'
Get-Process KlarBlock -ErrorAction SilentlyContinue | Where-Object { $_.SessionId -ne 0 } | Stop-Process -Force

# 8. Regulaere Deinstallation: anfordern, Wartezeit (im Test vorgespult), bestaetigen, Windows-Deinstaller
$answers = @{ warum = 'Ein ausfuehrlicher Grund fuer den Test' }
$resp = Send @{ command = 'RequestUninstall'; answers = $answers }
Check ($resp.ok) 'Deinstallation angefordert'
$resp = Send @{ command = 'ConfirmUninstall'; answers = $answers }
Check (-not $resp.ok) 'Bestaetigen vor Ablauf der Wartezeit abgelehnt'
# Wartezeit vorspulen: Anfragezeitpunkt in state.json zurueckdatieren, Dienst neu starten
Stop-Service KlarBlock
$stateFile = "$env:ProgramData\KlarBlock\state.json"
$state = Get-Content $stateFile -Raw | ConvertFrom-Json
$state.uninstallRequestedAt = (Get-Date).AddHours(-2).ToString('o')
$state | ConvertTo-Json -Depth 10 | Set-Content $stateFile -Encoding utf8
Start-Service KlarBlock
Start-Sleep 4
$resp = Send @{ command = 'ConfirmUninstall'; answers = $answers }
Check ($resp.ok) "Bestaetigen nach der Wartezeit ($($resp.error))"
Start-Sleep 2
Check (-not (Select-String -Path $hosts -Pattern 'KlarBlock BEGIN' -Quiet)) 'Sperre nach Bestaetigung sofort entfernt'
$p = Start-Process $unins -ArgumentList '/VERYSILENT','/SUPPRESSMSGBOXES' -PassThru
$p.WaitForExit()
Start-Sleep 5
Check ((Get-Service KlarBlock -ErrorAction SilentlyContinue) -eq $null) 'Deinstallation: Dienst weg'
Check (-not (Select-String -Path $hosts -Pattern 'KlarBlock BEGIN' -Quiet)) 'Deinstallation: Hosts sauber'
Check ((Get-ItemProperty 'HKLM:\SOFTWARE\Policies\Google\Chrome' -ErrorAction SilentlyContinue).DnsOverHttpsMode -eq $null) 'Deinstallation: Richtlinie weg'
Check (-not (Test-Path "${env:ProgramFiles}\KlarBlock")) 'Deinstallation: Programmordner weg'
Check (-not (Test-Path "$env:ProgramData\KlarBlock")) 'Deinstallation: Einstellungsordner weg'
Check ((Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Run' -ErrorAction SilentlyContinue).KlarBlock -eq $null) 'Deinstallation: Autostart weg'
Check ((Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{7B3E2C1A-6F4D-4B8E-9C2A-5D1E8F0A9B47}_is1' -ErrorAction SilentlyContinue) -eq $null) 'Deinstallation: Eintrag unter Apps weg'
Check ((Get-Process KlarBlock -ErrorAction SilentlyContinue) -eq $null) 'Deinstallation: kein KlarBlock-Prozess mehr'

if ($failed) { exit 1 }
