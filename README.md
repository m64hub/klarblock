# KlarBlock

Kostenloser Selbsthilfe-Blocker gegen Pornografie für Windows 10 und 11.

![Popup](docs/popup.png)

## Was es macht

- **Sperrt über 100.000 Pornoseiten** systemweit, in jedem Browser und auch im Inkognito-Modus. Dazu Tor, Psiphon, Lantern, Ultrasurf, bekannte Web-Proxys und DNS-over-HTTPS-Server.
- **Nerv-Popup:** Wer eine gesperrte Seite aufruft, bekommt ein Vollbild-Fenster mit den eigenen Gründen und dem Brief an sich selbst. Es geht erst nach 30 Sekunden weg, und nur wenn man einen der Gründe abtippt. Der Grund steht dabei auf dem Bildschirm, kleine Tippfehler, Groß-/Kleinschreibung und Satzzeichen sind egal. Einfügen ist gesperrt.
- **Tor und Umgehungs-Tools:** `tor.exe` und ähnliche Programme werden sofort beendet. Ist das eingebaute VPN von Opera oder Opera GX eingeschaltet, wird Opera beendet und das VPN abgeschaltet. Danach lässt sich Opera normal wieder öffnen, nur ohne VPN. Brave-Tor-Fenster und „Sicheres DNS“ in Chrome, Edge, Brave und Firefox werden per Richtlinie abgeschaltet.
- **Pause mit Wochenkontingent:** Standard 2 Stunden pro Woche, in Blöcken von 15, 30 oder 60 Minuten. Vor jeder Pause: Formular, Grund abtippen, 10 Minuten warten. Die Pause endet automatisch.
- **Keine Fehlalarme durch Werbung:** Eine der Listen enthält auch normale Werbe- und Tracking-Server (z. B. `c.msn.com`, das Edge beim Start aufruft). KlarBlock gleicht sie mit der allgemeinen Werbeliste von StevenBlack ab und lässt solche Einträge weg, außer der Name klingt nach Porno. Telemetrie von Microsoft, Google, Apple & Co. wird nie gesperrt.
- **Seite fälschlich gesperrt?** Freigabe mit Formular, wirksam nach der Wartezeit.
- **Echte Deinstallation** über Windows „Einstellungen > Apps“, aber erst nach Anfrage, Formular und Wartezeit (Standard 24 Stunden, mindestens 10 Minuten).
- **Strenger geht sofort, lockerer nur mit Wartezeit:** Kontingent senken oder Wartezeit erhöhen wirkt sofort. Das Gegenteil braucht ein Formular und die Wartezeit.

## Installation

1. `KlarBlock-Setup-x.y.z.exe` herunterladen und starten. Windows fragt nach Administratorrechten.
2. Am Ende „KlarBlock jetzt einrichten“: mindestens drei Gründe aufschreiben, optional einen Brief an dein zukünftiges Ich, Wartezeit und Pausen-Kontingent wählen.
3. Fertig. Das Schild-Symbol unten rechts in der Taskleiste öffnet den Status.

## Deinstallieren

Schild-Symbol > Status > „Deinstallation anfordern …“, Fragen beantworten, Wartezeit abwarten, dann „Jetzt deinstallieren …“. Danach entfernt der Windows-Deinstaller alles: Dienst, Hosts-Einträge, Browser-Richtlinien, Dateien.

Wer KlarBlock vorher über „Einstellungen > Apps“ deinstallieren will, bekommt einen Hinweis und landet im Statusfenster.

**Für Entwickler und defekte Installationen:** `notfall-entfernen.bat` per Doppelklick starten (fragt selbst nach Administratorrechten) entfernt alles sofort. Vorher aus der ZIP entpacken. Das Skript ist nicht im Installer enthalten. So kommst du dran:

- **Actions:** Reiter „Actions“ > neuester grüner Lauf > ganz unten unter „Artifacts“ > `Notfall-Entfernen` (ZIP, entpacken).
- **PowerShell (als Administrator):** `irm https://raw.githubusercontent.com/m64hub/klarblock/main/notfall-entfernen.bat -OutFile "$env:USERPROFILE\Desktop\notfall-entfernen.bat"` legt die Datei auf den Desktop (vor dem Merge `main` durch `v2` ersetzen).

## Aufbau

| Teil | Umsetzung |
|---|---|
| Dienst `KlarBlock` | Läuft als SYSTEM. Schreibt die Sperre in `C:\Windows\System32\drivers\etc\hosts` (zwischen Markern, 9 Domains pro Zeile), repariert Änderungen, beendet Tor & Co., setzt Browser-Richtlinien, schaltet Pausen ein und aus, aktualisiert die Listen wöchentlich. |
| Erkennung | Gesperrte Domains zeigen auf `127.0.0.1`. Der Dienst lauscht auf Port 80 und 443 und liest den Servernamen (SNI bzw. Host-Header). |
| Tray-App | Läuft ohne Adminrechte bei jeder Anmeldung. Einrichtung, Nerv-Popup, Statusfenster mit Pause, Freigaben, Einstellungen, Deinstallation. Spricht mit dem Dienst über Named Pipes. |
| Daten | `C:\ProgramData\KlarBlock\` (`state.json`, `blocklist-v2.txt`, `versuche.log`). Nur SYSTEM und Administratoren dürfen schreiben. |
| Installer | Inno Setup, mit mitgelieferten Blocklisten, damit die Sperre auch offline sofort wirkt. |

Code: `src/KlarBlock.Core` enthält die ganze Logik ohne Windows-Abhängigkeit und ist getestet (`tests/`). `src/KlarBlock` enthält Dienst und App (eine `.exe`, Modus per Startparameter).

## Bauen

Jeder Push baut automatisch auf GitHub Actions: Tests unter Linux, dann `KlarBlock-Setup-x.y.z.exe` unter Windows (unter „Actions“ > Lauf > „Artifacts“). Ein Tag `v2.0.0` erstellt zusätzlich ein Release.

Lokal unter Windows mit .NET 8 SDK und Inno Setup 6:

```
dotnet test tests/KlarBlock.Tests
dotnet publish src/KlarBlock/KlarBlock.csproj -c Release -r win-x64 --self-contained true -o publish
iscc installer\KlarBlock.iss
```

## Grenzen (ehrlich gesagt)

- Wer Administratorrechte hat und es wirklich will, kann KlarBlock aushebeln. Ziel ist, den Impuls lange genug zu unterbrechen, nicht eine Festung.
- Belegt ein anderes Programm Port 80 (z. B. IIS), wirkt die Sperre trotzdem, aber bei unverschlüsselten `http://`-Aufrufen erscheint kein Popup. Fast alle Seiten laufen heute über `https://`, dort klappt es.
- Wird die Tray-App beendet, bleibt die Sperre aktiv, aber das Popup erscheint erst nach der nächsten Anmeldung wieder.
- Bilder auf „normalen“ Seiten (Reddit, X, Bildersuche) werden nicht gefiltert. Tipp: SafeSearch erzwingen und zusätzlich einen Familien-DNS wie CleanBrowsing eintragen.
- Kommerzielle VPN-Apps werden nicht generell gesperrt.
- Ohne digitale Signatur zeigt Windows SmartScreen beim ersten Start „Unbekannter Herausgeber“.
- Handy und Tablet sind nicht abgedeckt.

## Lizenzen

KlarBlock: MIT (siehe `LICENSE`). Blocklisten: siehe `THIRD-PARTY-NOTICES.md`.
