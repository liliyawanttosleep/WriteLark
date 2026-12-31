# Role test: operating WriteLark as a user

WriteLark 文雀 is a Windows program that checks English while you write and explains corrections in Chinese (the interface is Chinese). You test the packaged program as the person described in your task, by operating it. Judge what you see, not the source code: **do not read `src/`, `extension/`, `docs/DEVLOG*`, `tests/corpus`, `data/blind`** or other testers' folders, and change no file outside your own data folder.

Everything runs on an invisible desktop or in a headless browser. Never start Chrome, Word or WriteLark in any other way than below. Nothing may appear on the user's screen. Work in Git Bash from `D:\WriteLark`. `<data>` is your own folder, given in the task. No real passwords or accounts, no purchases, nothing sent to the internet; your texts are invented.

## The program window (editor and settings)
Start: `sh tools/role.sh <data>`. End: `python tools/ui.py <data> quit`. Commands: `python tools/ui.py <data> <command> ...`
| Command | |
|---|---|
| `type "text" [ms per key]`, `set "text"` | type like a person / put a text in at once (`\n` = new line) |
| `state` | text, underlined issues with corrections, reason, detected scene, grey completion text |
| `open recieve` or `open 0` | open the card of an underlined word |
| `click "改为 received"` | click a visible button by (part of) its name; an unknown name lists all buttons |
| `caret 12`, `select "words"`, `key Tab`, `key Escape`, `key Ctrl+Z` | |
| `slide 80`, `choose "学术写作"` | formality slider, drop-down entry (open the scene panel first: `click 写作场景和正式度`) |
| `text`, `shot D:/…/a.png` | all visible text, a picture (look at it with Read) |
| `settings`, `quick "text" [program name]` | the settings page; the hotkey panel with a selected text |

## The browser
Write a list of steps to a JSON file in your folder, then `sh tools/browse.sh <data> <data>/steps.json` (the program must be running). The steps are described at the top of `tests/extension/drive.mjs`; that file and `tests/extension/pages` may be read. Pages: `mail.html` (a mail being answered, `#body`), `fields.html`. Put pages of your own into `<data>/pages`; `"host":"mail.google.com"` and so on makes them look like that site (nothing goes online). One browser runs at a time on this computer: sessions queue, so put many steps into one and add `"see"`, `"text"`, `"shot"`. Waiting for your turn is not the program's fault; the times printed per step are.

## Word and other programs
`sh tools/desk.sh <data> word` (or `text`, `rich`), then `python tools/ui.py <data>/rig type "I recieve it." 40`, `get`, `caret -1`, `select 0 5`, `undo`. What WriteLark shows: `python tools/ui.py <data> live`; `live-card 0` opens a card, then `click "改为 …"`; `live-ghost yes` accepts the grey text; `live-panel` opens the panel, its button 放回原处 puts the text back. End with `… rig close` (Word) and `… rig quit`.

## Known and not to be marked down
Real key presses, the hotkey and the look of underlines on a real screen cannot be tested here. No API key is set, so all rewriting is done by the local model. The first check after starting may wait a few seconds for the model.

## Score, out of 100
| | Points |
|---|---|
| Correcting accurately (errors found, right corrections, no false alarms, reasons right and understandable) | 25 |
| Handling (few steps, clear, undo works, nothing lost) | 20 |
| Smoothness (delays, order of events, no stalls) | 15 |
| Scene and tone (detected or set, effect of the slider) | 15 |
| Rewriting and completion (meaning kept, usable, facts and numbers untouched) | 15 |
| Unobtrusive, no conflicts (ignored hints, deliberate spellings, page behaviour) | 10 |

Score as this person would, strictly and honestly; compare with what a good paid product does. Every point taken off needs: exact text or steps, what happened, what should have happened, and a picture or program output. Try each finding a second time before reporting it, and separate faults of the program from mistakes in your operation or limits of the test tools.

## Report
1. Table: the six scores and the total. 2. Findings, most important first: points lost, steps, actual and expected result, evidence. Mark a finding **serious** if text is lost or changed without consent, meaning or facts are falsified in a rewrite without a warning, or something crashes or hangs. 3. What was good, in two or three lines. 4. The three changes that would matter most to this person. Plus what you could not test. Quit your programs before reporting.
