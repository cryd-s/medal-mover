# Medal Mover

**Verschiebt deine [Medal.tv](https://medal.tv)-Aufnahmen automatisch auf eine andere Festplatte oder ein NAS, sobald dein Laufwerk zu voll wird. In Medal bleiben sie trotzdem sichtbar.**

### [⬇️ Medal Mover für Windows herunterladen](https://github.com/cryd-s/medal-mover/releases/latest/download/MedalMover-Setup.exe)

![Einstellungen: Grenzen, Auswahl der Aufnahmen und Ziele](docs/bilder/einstellungen.png)

## Was es kann

- **Automatisch Platz schaffen:** Ab einer Belegung von zum Beispiel 85 % wandern die ältesten Aufnahmen weg, bis wieder 70 % erreicht sind. Beide Werte stellst du selbst ein.
- **Nur ganze Sessions oder alles:** Auf Wunsch bleiben deine kurzen Clips auf dem PC und nur die großen Mitschnitte werden verschoben.
- **Externe Festplatte, zweites Laufwerk oder NAS:** Du kannst mehrere Ziele eintragen. Ist das erste voll, geht es mit dem nächsten weiter.
- **Weiter in Medal sichtbar:** Am alten Platz bleibt ein Link auf die verschobene Datei.
- **Zurückholen:** Jede Aufnahme lässt sich im Programm wieder auf den PC holen.
- **Läuft nebenbei:** Das Programm sitzt neben der Uhr und startet auf Wunsch mit Windows.

## ⚠️ Zuerst: automatisches Löschen in Medal ausschalten

Medal kann alte Aufnahmen selbst löschen, sobald die Bibliothek eine bestimmte Größe überschreitet. **Verschobene Aufnahmen zählt Medal dabei weiter mit und wirft sie aus der Bibliothek.** Die Datei am Ziel bleibt erhalten, in Medal ist die Aufnahme aber weg.

Schalte das automatische Löschen deshalb in den Medal-Einstellungen unter **PC Storage** aus. Solange es an ist, warnt dich Medal Mover.

## Einrichten

1. **Installieren:** [MedalMover-Setup.exe](https://github.com/cryd-s/medal-mover/releases/latest/download/MedalMover-Setup.exe) herunterladen und starten. Adminrechte sind dafür nicht nötig.
   Windows zeigt möglicherweise „Der Computer wurde durch Windows geschützt“, weil das Programm nicht kostenpflichtig signiert ist. Mit **Weitere Informationen → Trotzdem ausführen** geht es weiter.
2. **Links erlauben:** Klicke im Programm oben auf **Einschalten**. Windows fragt einmal nach Adminrechten und schaltet den Entwicklermodus ein. Erst damit dürfen normale Programme Links anlegen.
3. **Ziel eintragen:** Wähle einen Ordner auf der externen Festplatte oder gib einen Netzwerkpfad wie `\\server\freigabe\Medal` ein.
4. **Ausprobieren:** Verschiebe unter **Aufnahmen** zuerst einen einzelnen kleinen Clip und spiele ihn in Medal ab.
5. **Automatik einschalten:** Wenn das klappt, aktiviere **Automatisch verschieben** und bei Bedarf **Mit Windows starten**.

![Aufnahmen: Liste mit Art, Größe, Datum und Speicherort](docs/bilder/aufnahmen.png)

## So schützt es deine Aufnahmen

- Das Original wird erst ersetzt, wenn die Kopie vollständig geprüft ist (SHA-256) und der Link funktioniert.
- Laufende und gerade geöffnete Aufnahmen werden übersprungen.
- Bricht die Verbindung ab oder wird die Festplatte abgezogen, bleibt das Original unverändert.
- Vorhandene Dateien am Ziel werden nie überschrieben, und 5 GB bleiben dort immer frei.
- Medals Datenbank wird nur gelesen, nie verändert.

Ein Backup ist das trotzdem nicht: Nach dem Verschieben gibt es jede Aufnahme nur noch einmal, nämlich am Ziel.

## Gut zu wissen

**Das Ziel muss zum Abspielen erreichbar sein.** Ist die Festplatte abgezogen oder das NAS aus, lassen sich verschobene Aufnahmen nicht abspielen. Sobald das Ziel wieder da ist, geht es weiter.

**Externe Festplatten brauchen exFAT oder NTFS.** FAT32 kann keine Dateien ab 4 GB speichern und wird deshalb abgelehnt.

**Der Laufwerksbuchstabe muss gleich bleiben.** Die Links zeigen zum Beispiel auf `E:\Medal`. Bekommt die Festplatte einen anderen Buchstaben, gib ihr in der Windows-**Datenträgerverwaltung** den alten zurück, dann funktionieren alle Links wieder. Wer mehrere USB-Laufwerke benutzt, vergibt am besten gleich einen hinteren Buchstaben wie `M:`.

**Löschen in Medal löscht nur den Link.** Die Datei am Ziel bleibt liegen. Um Platz zu schaffen, musst du sie dort selbst löschen.

## Aktualisieren und entfernen

- **Aktualisieren:** Beende Medal Mover per Rechtsklick auf das Symbol neben der Uhr und starte den neuen Installer. Deine Einstellungen bleiben erhalten.
- **Entfernen:** Über **Windows-Einstellungen → Apps**. Verschobene Aufnahmen bleiben am Ziel und über die Links in Medal sichtbar. Was du zurück auf dem PC haben willst, hol vorher im Programm zurück. Einstellungen und Protokoll liegen in `%APPDATA%\MedalMover` und können danach gelöscht werden.

## Voraussetzungen

- Windows 11 oder Windows 10 ab Version 1903 (64 Bit)
- Medal für Windows

## Datenschutz

Medal Mover überträgt nichts ins Internet und sammelt keine Daten. Es greift nur auf deine Medal-Aufnahmen und die Ziele zu, die du einträgst.

## Fehler gefunden?

Beschreibe ihn unter [Issues](https://github.com/cryd-s/medal-mover/issues). Hilfreich ist der Text aus dem Reiter **Protokoll**. Er enthält Dateinamen und Netzwerkpfade, entferne Privates vorher.

## Selbst bauen

Der C#-Compiler ist in Windows schon enthalten, ein SDK brauchst du nicht:

```powershell
.\build.ps1              # dist\MedalMover.exe
.\build.ps1 -Test        # Tests bauen und ausführen
.\build.ps1 -Installer   # zusätzlich dist\MedalMover-Setup.exe, braucht Inno Setup 6.6 oder neuer
```

Verlangt PowerShell eine Freigabe für Skripte, starte es mit `powershell -ExecutionPolicy Bypass -File build.ps1`.

## Lizenz

[MIT](LICENSE). Nutzung auf eigene Gefahr.

Medal Mover ist ein unabhängiges Projekt und steht in keiner Verbindung zu Medal.tv. „Medal“ ist eine Marke ihrer jeweiligen Inhaber.
