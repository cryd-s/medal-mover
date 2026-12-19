# Medal Mover Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans. Steps use checkbox syntax.

**Goal:** Eine EXE, die Medal-Aufnahmen ab X % Belegung auslagert und am alten Platz Links hinterlässt.

**Architecture:** Kern ohne Oberfläche (Native, MedalLibrary, Mover, Engine), darüber ein WPF-Fenster mit Tray-Symbol. Die Medal-Datenbank wird als Kopie in %TEMP% über winsqlite3.dll gelesen.

**Tech Stack:** C# 5, csc.exe aus .NET Framework 4.8, WPF (XAML als Ressource), keine Fremdpakete.

**Spec:** docs/superpowers/specs/2026-12-19-medal-mover-design.md

## Global Constraints
- Das Programm läuft ohne Adminrechte; nur das Einschalten des Entwicklermodus fragt per UAC.
- Medal-Datenbank nie schreiben. Am Ziel nur eigene `.medalmover-part` löschen, und das Original beim Zurückholen nach Prüfung.
- Ohne geprüfte Kopie (SHA-256) und funktionierenden Link wird kein Original ersetzt.
- Vorgabe 85 / 70 %, Automatik anfangs aus, Reserve am Ziel 5 GB. Oberfläche deutsch.

## Review Focus
1. Aufnahme läuft oder Medal spielt die Datei ab: überspringen, nichts verändern.
2. Ziel fällt mitten im Kopieren aus oder Abbruch: Original unversehrt, kein Restmüll.
3. Verbundenes Laufwerk (Z:) als Ziel: Link muss auf den UNC-Pfad zeigen.
4. Am Ziel liegt schon eine gleichnamige Datei: gleicher Inhalt wird genutzt, anderer nie überschrieben.
5. Zurückgeholter Clip darf nicht sofort wieder ausgelagert werden.

### Task 1: Native + MedalLibrary
Files: `src/Native.cs`, `src/MedalLibrary.cs`, `tests/Tests.cs`, `build.ps1`
Produces: `Native.CreateLink(link,target)`, `Native.ReadLink(path)` (null wenn kein Symlink), `Native.ReplaceFile(from,to)`, `Native.GetSpace(path,out free,out total)`, `Native.ToUnc(path)`; `Recording{FullPath,RelativePath,Kind,Size,Date,LinkTarget}`; `MedalLibrary.Classify(byte[] metadata,string path)`, `MedalLibrary.Scan(root,kinds)`
- [ ] Tests: `clipType`+`0x77 session` ist Session, `0x47 clip` ist Clip, `-trim-` ist Clip, sonst Unknown; Scan lässt Temp/Reels/Thumbnails aus
- [ ] Umsetzen, Tests grün, Commit

### Task 2: Mover
Files: `src/Mover.cs`, `tests/Tests.cs`
Produces: `Mover.Offload(Recording,string targetRoot,CancellationToken)`, `Mover.Restore(Recording,CancellationToken)`, `Mover.PickTarget(targets,size)`
- [ ] Tests: Inhalt über Link identisch; Datei in Benutzung bleibt; Abbruch räumt auf; gleichnamige Datei; Link scheitert, Original bleibt; Zurückholen; volles/fehlendes Ziel wird übersprungen
- [ ] Umsetzen, Tests grün, Commit

### Task 3: Config + Engine
Files: `src/Config.cs`, `src/Engine.cs`, `tests/Tests.cs`
Produces: `Config.Load/Save`, `Engine.Candidates(recordings,config)`, `Engine.RunOffload(...)`, Aufträge für Auswahl/Zurückholen/Abbruch
- [ ] Tests: älteste zuerst; Nur-Sessions lässt Clip und Unknown aus; stoppt an der Untergrenze; "lokal behalten" bleibt; alle Ziele voll ergibt Warnung
- [ ] Umsetzen, Tests grün, Commit

### Task 4: Oberfläche, Tray, Autostart
Files: `src/MainWindow.xaml`, `src/MainWindow.cs`, `src/Program.cs`, `src/app.manifest`, `src/app.ico`
- [ ] Fenster mit Übersicht, Aufnahmen, Protokoll; Tray; HKCU-Run mit `/tray`; nur eine Instanz
- [ ] EXE starten, Bildschirmfoto prüfen, Commit

### Task 5: Echter Versuch
- [ ] Entwicklermodus über die App einschalten, einen kleinen Clip auslagern, in Medal prüfen, zurückholen
