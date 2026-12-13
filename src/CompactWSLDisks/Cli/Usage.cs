using CompactWSLDisks.Util;

namespace CompactWSLDisks.Cli;

internal static class Usage
{
    public static string Version => ToolInfo.Version;

    public static string Text => $@"CompactWSLDisks {Version}
Kompaktiert die virtuellen Festplatten (VHDX) aller WSL2-Distributionen und gibt
so belegten, aber nicht mehr genutzten Speicherplatz an Windows zurück.

VERWENDUNG
  CompactWSLDisks.exe [Modus] [Optionen]

MODI
  (ohne Angabe)        Echtlauf: Docker aufräumen und fstrim in den
                       Distributionen, WSL stoppen, alle VHDX-Dateien
                       kompaktieren, WSL wieder starten.
  -s, --simulate       Simulation: Distributionen und VHDX-Dateien ermitteln,
                       Belegung im Gast messen und schätzen, wie viel Platz
                       freigegeben werden kann. Es wird nichts verändert.
  -n, --dry-run        Probelauf: alle Schritte des Echtlaufs durchspielen und
                       die Befehle protokollieren, ohne sie auszuführen.

AUSWAHL
  -d, --distro NAME    Nur diese Distribution(en) bearbeiten (mehrfach oder
                       kommagetrennt möglich).
  -x, --exclude NAME   Distribution(en) ausschließen.
      --all-users      Zusätzlich die WSL-Registrierungen aller geladenen
                       Benutzerprofile (HKEY_USERS) durchsuchen.

VERHALTEN
      --method api|diskpart
                       Kompaktierungsmethode. 'api' nutzt die Windows Virtual
                       Disk API (virtdisk.dll) direkt, 'diskpart' ruft
                       diskpart.exe mit einem Skript auf. Standard: api.
      --no-docker-prune
                       Kein 'docker image prune' / 'docker builder prune -a'
                       in den Distributionen (standardmäßig aktiv, sofern
                       Docker installiert und der Daemon erreichbar ist).
      --docker-prune-all
                       'docker image prune -a': alle ungenutzten Images
                       entfernen, nicht nur die ohne Tag.
      --no-trim        Vor dem Stoppen kein 'fstrim /' in den Distributionen
                       ausführen (fstrim markiert gelöschte Blöcke als frei und
                       verbessert das Ergebnis deutlich).
      --no-restart     WSL nach dem Kompaktieren nicht wieder starten.
      --no-keep-alive  Zuvor laufende Distributionen nur anstarten, aber nicht
                       über einen Hintergrundprozess am Leben halten.
  -y, --yes            Keine Rückfrage vor dem Stoppen von WSL.
      --timeout SEK    Maximale Wartezeit bis die VHDX-Dateien nach dem
                       Stoppen freigegeben sind (Standard: 120).

AUSGABE
      --log DATEI      Protokoll zusätzlich in diese Datei schreiben.
      --json           Ergebnisbericht am Ende als JSON ausgeben.
  -v, --verbose        Ausführliche Ausgabe (inkl. Befehlsausgaben).
  -h, --help           Diese Hilfe.
      --version        Versionsnummer.

RECHTE
  Das Programm selbst läuft im Kontext des angemeldeten Benutzers, denn WSL
  (Registrierung, Distributionen, wsl --shutdown) ist benutzerbezogen. Nur das
  Kompaktieren braucht Administratorrechte: Dafür startet der Echtlauf zu Beginn
  per UAC einen erhöhten Helfer (CompactWSLDisks.exe --compact-helper ...),
  der auch unter einem getrennten Administratorkonto laufen darf. Bereits
  erhöhte Prozesse (Admin-Konsole desselben Benutzers) kompaktieren direkt.
  Simulation und Probelauf brauchen keine Administratorrechte.

EXITCODES
  0  Erfolg          1  Fehler            2  Ungültige Argumente
  3  UAC für den Helfer abgelehnt         4  Teilweise fehlgeschlagen

BEISPIELE
  CompactWSLDisks.exe --simulate
  CompactWSLDisks.exe --dry-run --verbose
  CompactWSLDisks.exe -y --log C:\Temp\wsl-compact.log
  CompactWSLDisks.exe -d Ubuntu-22.04 --method diskpart
";
}
