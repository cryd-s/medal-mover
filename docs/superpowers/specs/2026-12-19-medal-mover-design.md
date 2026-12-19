# Medal Mover – Design (freigegeben 2026-12-19)

**Zweck:** Das Medal-Laufwerk soll nicht volllaufen, keine Aufnahme darf verloren gehen,
und die Aufnahmen sollen in Medal sichtbar bleiben.

## Ziele
- Auslagern ab X % Belegung, bis wieder Y % erreicht sind (Vorgabe 85 / 70).
- Auswahl: nur ganze Sessions oder alle Aufnahmen.
- Mehrere Ziele in Reihenfolge, externe Festplatte, lokaler Ordner oder UNC. Sind alle voll: stoppen und warnen.
- Älteste zuerst, laufende Aufnahmen nie.
- Original erst löschen, wenn die Kopie geprüft ist und der Link steht.
- "Jetzt verschieben", "Zurückholen", Fortschritt, Protokoll.
- Aussehen nach dem Vorbild der Medal-App (Farben, Seitenleiste, Schalter), ohne Medals Logo.
- Symbol neben der Uhr, Autostart, Installer ohne Adminrechte.

## Nicht-Ziele
- Nichts am Ziel löschen. Die Medal-Datenbank wird nur gelesen, nie geschrieben.
- Wird ein Clip in Medal gelöscht, bleibt die Datei am Ziel liegen.

## Randbedingungen
- Kein .NET SDK vorhanden, .NET Framework 4.8 samt csc.exe (C# 5) schon.
- Links brauchen Entwicklermodus (einmalige UAC-Abfrage). Das Programm läuft selbst ohne
  Adminrechte, sonst wären verbundene Netzlaufwerke nicht sichtbar.
- Medal erkennt ganze Sessions in `contents.metadata` (`clipType` = `session` / `clip`).

## Ansätze
1. **Symbolischer Link am alten Platz (gewählt):** Medal bleibt unverändert, auch Netzwerk geht.
   Nachteil: Ziel muss zum Abspielen erreichbar sein.
2. Pfade in der Medal-Datenbank ändern: undokumentiertes Format, Medal müsste beendet sein.
3. Ganzen Medal-Ordner verlegen: Aufnahmen liefen dann direkt übers Netz, kein Schwellwert.

## Offen, zuerst zu prüfen
- Spielt Medal einen Clip über den Link sauber ab? Test mit einem kleinen Clip.
