# CompactWSLDisks

Windows‑Werkzeug (.NET Framework 4.8), das die virtuellen Festplatten
(`ext4.vhdx`) **aller WSL2‑Distributionen** des Benutzers kompaktiert und damit
Speicherplatz an Windows zurückgibt. WSL2‑Disks wachsen dynamisch, schrumpfen aber
nie von selbst – auch wenn im Linux‑Gast längst wieder Platz frei ist.

Es gibt zwei Oberflächen über derselben Kernbibliothek:

| Programm | Zweck |
|---|---|
| `CompactWSLDisks.UI.exe` | **WPF‑Oberfläche**: Optionen per Checkbox, Tabelle aller Disks mit Fortschritt je Zeile, farbiges Protokoll, Simulation/Probelauf/Echtlauf per Knopfdruck. |
| `CompactWSLDisks.exe` | **Konsole**: dieselben Funktionen über Schalter, für Skripte und Aufgabenplanung (`--json`, Exitcodes). |

## WPF‑Oberfläche

Start per Doppelklick auf `CompactWSLDisks.UI.exe`, ganz normal als angemeldeter
Benutzer. Die UAC‑Abfrage erscheint erst beim Kompaktieren für den erhöhten
Helfer (siehe „Administratorrechte“).

- **Simulation** analysiert alle Distributionen und zeigt je Disk: Größe auf dem
  Datenträger, Belegung im Gast, geschätzt freigebbar, erwartete Größe danach.
- **Probelauf** spielt zusätzlich alle Schritte des Echtlaufs durch und zeigt die
  Befehle im Protokoll (violett markiert), ohne sie auszuführen.
- **Kompaktieren** fragt einmal nach, stoppt WSL, kompaktiert mit Fortschrittsbalken
  je Disk und startet WSL wieder. Die Ergebnisspalte zeigt den freigegebenen Platz.
- **Abbrechen** beendet den Lauf zwischen zwei Schritten (ein laufender
  Kompaktiervorgang wird noch zu Ende geführt, WSL wird danach wieder gestartet).
- Jeder Lauf schreibt ein Protokoll nach
  `%LOCALAPPDATA%\CompactWSLDisks\logs\`; „Protokoll öffnen“ zeigt es in Notepad.
- Optionen: fstrim, Neustart, Keep‑alive, alle Benutzerprofile, ausführliches
  Protokoll, Methode (API/diskpart), Timeout und ein Distributionsfilter.
- Autostart per Argument: `CompactWSLDisks.UI.exe --simulate` bzw. `--dry-run`.

## Konsole

## Was das Programm tut

Echtlauf (ohne Modus‑Schalter):

1. **Umgebung prüfen** – wsl.exe, Version, eigenes Konto (das Programm bleibt
   bewusst im Benutzerkontext, siehe „Administratorrechte“).
2. **Distributionen ermitteln** – aus der Registrierung
   `HKCU\Software\Microsoft\Windows\CurrentVersion\Lxss\{GUID}`
   (`DistributionName`, `BasePath`, `Version`, `VhdFileName`). WSL‑1‑Distros haben
   keine VHDX und werden übersprungen.
3. **Zustand sichern** – welche Distributionen laufen gerade (`wsl --list --running`).
4. **Analysieren** – Dateigröße der VHDX (logisch und auf dem Datenträger),
   VHDX‑Metadaten über die Virtual Disk API und die Belegung im Gast per
   `df -k /`. Daraus wird geschätzt, wie viel Platz frei wird.
5. **Rückfrage** (entfällt mit `-y`), danach Start des erhöhten Helfers per UAC,
   falls das Programm nicht schon erhöht läuft.
6. **fstrim** – `fstrim -v /` als root in jeder Distribution, damit gelöschte
   Blöcke als frei markiert sind (abschaltbar mit `--no-trim`).
7. **WSL stoppen** – `wsl --shutdown`, danach warten, bis jede VHDX exklusiv
   geöffnet werden kann (max. `--timeout` Sekunden).
8. **Kompaktieren** – standardmäßig direkt über die Windows Virtual Disk API
   (`virtdisk.dll`: `OpenVirtualDisk` → `AttachVirtualDisk` read‑only →
   `CompactVirtualDisk` mit Fortschrittsanzeige → `DetachVirtualDisk`), alternativ
   mit `--method diskpart` über ein diskpart‑Skript
   (`select vdisk` / `attach vdisk readonly` / `compact vdisk` / `detach vdisk`).
9. **WSL wieder starten** – alle zuvor laufenden Distributionen werden wieder
   gestartet und standardmäßig über einen unsichtbaren Hintergrundprozess
   (`wsl -d <Name> --exec sleep …`) am Leben gehalten, weil WSL eine Distribution
   sonst wenige Sekunden nach dem letzten Client wieder beendet.
10. **Zusammenfassung** – Größe vorher/nachher je Disk, Summe, Exitcode.

## Modi

| Aufruf | Verhalten |
|---|---|
| `CompactWSLDisks.exe` | Echtlauf (siehe oben) |
| `CompactWSLDisks.exe --simulate` / `-s` | **Simulation**: ermittelt Distributionen, VHDX‑Dateien, Belegung im Gast und zeigt die geschätzte Ersparnis. Verändert nichts. |
| `CompactWSLDisks.exe --dry-run` / `-n` | **Probelauf**: führt die Analyse aus und protokolliert danach jeden Schritt des Echtlaufs mit dem exakten Befehl als `[DRY-RUN] würde ausführen: …`, ohne ihn auszuführen. |

Hinweis zu beiden Lesemodi: Zum Messen der Belegung wird eine gestoppte
Distribution kurz gestartet und anschließend wieder beendet (`wsl --terminate`).
Das ist die einzige Nebenwirkung.

## Optionen

```
-d, --distro NAME     nur diese Distribution(en); mehrfach oder kommagetrennt
-x, --exclude NAME    Distribution(en) ausschließen
    --all-users       zusätzlich HKEY_USERS\<SID>\...\Lxss aller geladenen Profile durchsuchen
    --method api|diskpart   Kompaktierungsmethode (Standard: api)
    --no-trim         kein fstrim vor dem Stoppen
    --no-restart      WSL nach dem Kompaktieren nicht wieder starten
    --no-keep-alive   Distros nur anstarten, keinen Keep-alive-Prozess hinterlassen
-y, --yes             keine Rückfrage
    --timeout SEK     Wartezeit auf Freigabe der VHDX-Dateien (Standard 120)
    --log DATEI       Protokoll zusätzlich in Datei (UTF-8)
    --json            Ergebnisbericht als JSON am Ende der Ausgabe
-v, --verbose         ausführlich, inkl. aller aufgerufenen Befehle und deren Ausgabe
-h, --help / --version
```

Exitcodes: `0` Erfolg, `1` Fehler, `2` ungültige Argumente, `3` UAC für den
Helfer abgelehnt, `4` teilweise fehlgeschlagen.

## Beispiele

```bash
CompactWSLDisks.exe --simulate
```

```bash
CompactWSLDisks.exe --dry-run --verbose
```

```bash
CompactWSLDisks.exe -y --log C:\Temp\wsl-compact.log
```

```bash
CompactWSLDisks.exe -d Ubuntu-22.04 --method diskpart
```

Beispielausgabe der Simulation:

```
ANALYSE
  Debian  (WSL 2, Standard, läuft)
      VHDX:            C:\Users\...\LocalState\ext4.vhdx
      Auf Datenträger: 164.57 GiB, maximal 1.00 TiB
      Belegt im Gast:  24.12 GiB von 1006.85 GiB (2.4 %)
      Freigebbar ca.:  139.66 GiB (84.9 %) → danach ca. 24.91 GiB
```

## Bauen

Voraussetzung: .NET SDK (getestet mit 9.0) oder Visual Studio 2022 mit
.NET‑Framework‑4.8‑Targeting‑Pack. Die Projekte sind SDK‑Style mit `net48`.

```bash
dotnet build CompactWSLDisks.sln -c Release
```

```bash
dotnet test CompactWSLDisks.sln -c Release
```

Oder das Skript `build.ps1`, das baut, testet und beide Programme samt
`CompactWSLDisks.Core.dll` nach `dist\` kopiert. Zum Weitergeben reicht der Inhalt
von `dist\`; benötigt wird nur das .NET Framework 4.8 (in Windows 10/11 enthalten).

## Releases

Jeder Push auf `master` baut und testet das Projekt per GitHub Actions
(`.github/workflows/release.yml`), zählt die Version hoch, setzt das Tag `vX.Y.Z`
und veröffentlicht ein Release mit `CompactWSLDisks-vX.Y.Z.zip` (Inhalt von `dist\`)
samt SHA‑256‑Prüfsumme. Pull Requests werden nur gebaut und getestet.

Welche Stelle hochgezählt wird, steuert die Commit‑Nachricht:

| Commit‑Nachricht enthält | Ergebnis |
|---|---|
| `#major` oder `BREAKING CHANGE` | 1.4.2 → 2.0.0 |
| `#minor` oder beginnt mit `feat:` | 1.4.2 → 1.5.0 |
| sonst | 1.4.2 → 1.4.3 |
| `[skip release]` | gebaut, aber kein Release |
| `[skip ci]` | kein Lauf |

Die Basisversion steht in `Directory.Build.props`. Ein höherer Wert dort als das
letzte Tag wird direkt übernommen (bewusster Sprung). Lokal lässt sich eine Version
mit `./build.ps1 -Version 1.2.3` einbauen.

## Administratorrechte

WSL ist benutzerbezogen: Die Registrierung der Distributionen liegt in `HKCU`,
und `wsl.exe` (Messen, fstrim, `--shutdown`, Starten) wirkt nur auf die
WSL‑Instanz des aufrufenden Kontos. Ein per UAC erhöhter Prozess läuft aber bei
getrennten Admin‑Konten (z. B. `ca_user`) unter *diesem* Konto und sieht dort
keine Distributionen. Deshalb gilt:

- Das Programm (Konsole wie UI) läuft **im Kontext des angemeldeten Benutzers**
  und steuert WSL von dort. Es erhöht sich nicht selbst.
- Nur das Kompaktieren braucht Administratorrechte. Der Echtlauf startet dafür
  gleich nach der Bestätigung per UAC einen **erhöhten Helfer**
  (`CompactWSLDisks.exe --compact-helper <Auftragsverzeichnis>`, beim UI die
  UI‑EXE selbst, ohne Fenster). Der Helfer darf unter einem anderen
  Administratorkonto laufen; er wartet, bis das Hauptprogramm WSL gestoppt hat,
  kompaktiert die übergebenen Dateien und meldet Fortschritt und Ergebnis über
  Dateien in `%ProgramData%\CompactWSLDisks\jobs\` zurück.
- Wird die UAC‑Abfrage abgelehnt, bricht der Echtlauf ab, bevor WSL gestoppt wird
  (Exitcode 3).
- Läuft das Programm bereits erhöht (Admin‑Konsole **desselben** Benutzers),
  kompaktiert es direkt ohne Helfer. Eine Admin‑Konsole eines anderen Kontos ist
  ungeeignet, weil dort die eigenen Distributionen nicht sichtbar sind.

Simulation und Probelauf brauchen keine Administratorrechte.

## Hinweise und Grenzen

- **Docker Desktop** mit WSL‑Backend startet seine Distributionen
  (`docker-desktop`, `docker-desktop-data`) nach `wsl --shutdown` unter Umständen
  von selbst neu. Das Programm warnt, wenn Docker Desktop läuft; scheitert das
  Kompaktieren an gesperrten Dateien, Docker Desktop vorher beenden.
- Die **Schätzung** rechnet „belegt im Gast × 1,03 + 64 MiB“. Ohne erfolgreiches
  `fstrim` (z. B. Distribution ohne `fstrim` oder ohne discard‑Unterstützung) kann
  das tatsächliche Ergebnis deutlich kleiner ausfallen.
- Das Anhängen (read‑only, ohne Laufwerksbuchstabe) ist für ext4‑Disks nicht
  zwingend; schlägt es fehl, wird trotzdem kompaktiert (Warnung im Protokoll).
- Bei `--all-users` werden fremde Profile nur gelesen; `wsl.exe` kann nur die
  Distributionen des angemeldeten Benutzers messen, trimmen und starten.
- WSL‑Distributionen mit aktiviertem Sparse‑VHD (`wsl --manage <Name> --set-sparse true`)
  geben Platz bereits automatisch frei; das Kompaktieren ist dann meist unnötig,
  aber harmlos.

## Projektstruktur

```
CompactWSLDisks.sln
src/CompactWSLDisks.Core/       Kernbibliothek (net48), von Konsole, UI und Tests genutzt
  Cli/                          Optionen und Parser
  Core/                         Logger mit Sinks, Prozessaufrufe (UTF-16/UTF-8-Erkennung), UAC, Dateigrößen
  Wsl/                          Registry-Erkennung, wsl.exe-Wrapper, df-Parser
  VirtualDisk/                  P/Invoke virtdisk.dll, API- und diskpart-Kompaktierer
  Engine/                       Ablaufsteuerung (Events, Abbruch, Fortschritt), Schätzung, JSON-Bericht
src/CompactWSLDisks/            Konsolenanwendung (Program, Hilfetext)
src/CompactWSLDisks.UI/         WPF-Oberfläche (MVVM: MainViewModel, DiskRow, LogEntry)
tests/CompactWSLDisks.Tests/    xUnit-Tests inkl. Integrationstest gegen eine Test-VHDX
build.ps1                       Build + Tests + dist\
```
