# Development log

Chinese version: `DEVLOG.zh-CN.md`. Newest first. Structure and commands: `../AGENTS.md`.

## 2026-12-31 — 0.1.0 candidate

**Works and was tested**
- Blind test (150 wrong and 150 correct sentences by an independent author, first run): 129 found, 126 with the right correction, 7 false alarms. The gaps (Chinese word pairs, unknown names and jargon) were then closed with general rules: 146, 144 and 1, no longer blind.
- Checking: spelling and grammar with Harper and own rules, then the local Qwen3-4B. On the own corpus (133 errors, 64 correct sentences) 131 found, 127 with the right correction, no false alarm; on the second set (160 / 140) 157, 155, none. The second set was used for tuning, so these are not blind numbers. Median 110–160 ms per sentence on an RTX 5070 Ti Laptop.
- Browser: text areas, single lines, rich editors, shadow roots, Chinese input, completion, rewriting, selection bar, undo, program closed and back. 12 of 12 tests with the published package. No task over 50 ms while typing in a long text.
- Word 2021: underline positions, corrections that keep the format, tracked changes, tables, links, scrolling, zoom, completion, panel, one undo, Word closes cleanly. Typing speed the same with and without WriteLark. 10 of 10.
- Other programs: native Edit and RichEdit fully; WPF reading and positions.
- Unit tests 85 + 16. The published zip starts without an installed .NET.
- Idle: about 0.3 % of one core, 230 MB, plus 1.6–2.6 GB for the model while it is loaded (released after 10 idle minutes).

**Not verified**
- What the underlines look like on a real screen in Word and other programs, with several monitors or different scaling.
- Corrections by simulated typing in programs without native text boxes, and the hotkey. Both need a visible desktop.
- The complete model download inside the program (address, size, range requests and checksum were checked separately).
- Real cloud APIs: tested against a local stand-in server only, no real key.
- Classic Outlook, chat programs, and coexistence with Grammarly.

**Decisions and problems solved**
- The program became deaf to deep errors after the model had been slow for a while: it stopped asking and so never noticed that the model was fast again. It now reloads the model after 1, 2, 4 … 64 minutes.
- Loading the model without memory mapping halves its memory (3.6 → 1.6 GB).
- Word's text leaves out hidden field codes but its positions count them; positions are now converted.
- LanguageTool was tried and left out: large, needs Java, little gain over Harper plus the model.
- `Microsoft.Windows.SDK.NET` was dropped (-58 MB) by targeting plain `net10.0-windows`.

**Building on it**: a new way in implements `ITarget` (`Desktop/Targets.cs`); a new rule goes into `Core` with a corpus sentence; a new rewriting style is one entry in `Prompts` plus a button.
