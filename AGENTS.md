# WriteLark 文雀 — notes for whoever works on it next

English writing assistant for Chinese speakers. One tray program does all checking and model work; the browser extension, Word and other programs are only ways in, so results are the same everywhere. Interface in Chinese, code and comments in English. State and history: `docs/DEVLOG.en.md` / `docs/DEVLOG.zh-CN.md` (update both with every change).

## Structure
| Folder | Content |
|---|---|
| `src/WriteLark.Contracts` | models, protocol, `Issue`, `Tone`, `Modes`, brand names |
| `src/WriteLark.Core` | `Checker` (scheduling, merging), `HarperClient`, own rules for learners' errors, `SceneDetector`, `Edits` (diff, explanations, shifting), `WordBook` (dictionary), skips |
| `src/WriteLark.Ai` | `LocalModel` (llama-server process), `ModelLibrary` (finds and picks model files; `docs/MODELS.md`), `Prompts`, `Assistant` (rewrite, completion, review, next), cloud providers |
| `src/WriteLark.App` | WPF in C# code: `Ui/`, `Bridge/` (named pipe for the browser), `Desktop/` (Word by COM, others by UI Automation, overlay, watcher), `Dev/TrialDriver` |
| `src/WriteLark.NativeHost` | `WriteLarkHost.exe`, relay between the extension and the pipe |
| `extension/` | Manifest V3, closed shadow root, no build step |

Flow: text → fast check (Harper + rules, all at once) → deep check (local model, sentence by sentence from the caret, in turns; `CheckResult.More` = call again) → diff becomes issues.

## Rules that must stay true
- Text goes to a cloud only through `UserAction.FromClick`. Typing-time code has no such token.
- Never change the user's text without a click. Everything applied is one undo step.
- The log contains no text the user wrote. Password and payment fields are not read.
- A manual tone always beats the detected one.
- A trial copy (`--trial <data>`) uses its own data, pipe name and no hotkeys, tray, autostart or key presses.

## Commands (Git Bash; .NET 10 SDK at `D:\Tools\dotnet` or `DOTNET=<path>`)
```
powershell -File tools/fetch_engines.ps1        # Harper and llama.cpp into data/downloads
sh tools/build.sh                               # close trial copies first
sh tools/test.sh                                # unit tests, both projects in parallel
python tools/start.py <data> [exe]              # trial copy on the invisible desktop; ui.py <data> <command> operates it
python tools/desk_test.py <data> word text rich wpf
sh tools/e2e.sh <data> [name]                   # browser; goes through the machine-wide Chrome gate (CHROME_GATE)
powershell -File tools/publish.ps1 -Zip         # publish/WriteLark and the zip
```
`<data>` is a folder such as `data/trial2` whose `settings.json` has `modelPath`, or which holds `models/`. `tools/desk_test.py` needs `tools/DeskRig` built into `artifacts/rig`. `tools/Eval` measures detection and false alarms on `tests/corpus`.

## Lessons
- Run only one copy with a model during tests. A second one is pushed out of the graphics memory and takes seconds per sentence.
- llama-server options change between versions; a failed start is explained in `data/log.txt` ("model did not start").
- The 4B model follows plain wording and examples better than rules. Ask for Chinese in Chinese.
- Word: positions count hidden field codes, the text does not (`WordTarget.Clean`). COM objects must be released or Word stays in memory after closing.
- WPF `TextBox` line numbers drift from character positions after line breaks; place things with `GetRectFromCharacterIndex` only.
- WPF's `TextPatternRange.Move` makes an empty range one character long; move the endpoints instead.
- Windows on the invisible desktop do not paint and get no input: key presses and the look of the underlines have to be checked by a person.
- Web editors with their own model undo changes and move the caret a moment later; `text.js` checks that a change stayed. Test with `tests/extension/real.mjs`, not only the plain test pages.
