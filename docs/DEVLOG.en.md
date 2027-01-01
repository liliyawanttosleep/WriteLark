# Development log

Chinese version: `DEVLOG.zh-CN.md`. Newest first. Structure and commands: `../AGENTS.md`.

## 2027-01-01 — 0.2.1: the extension works in real editors, button for online documents, simpler setup

- New test `tests/extension/real.mjs` (needs the internet, not part of e2e): Lexical, ProseMirror, Slate, Quill, Draft.js, CKEditor 5, TinyMCE, Trix and BlockNote pass typing, underlines, accepting, typing on and correcting all. In TinyMCE and Trix Ctrl+Z does not bring the old word back.
- Fixed: the caret stayed behind a corrected word; Slate took corrections back; text in CKEditor was not seen (it sends no input event, so a MutationObserver watches).
- Sites in `DRAWN` (Google Docs, Tencent Docs, Kingsoft Docs, Shimo, Word for the web) get a button; the program copies the selection with Ctrl+C (`grab`, only with a browser in front). Not tried on these sites, nor in Gmail or Outlook on the web, for want of an account.
- The extension loads itself again when its folder holds another version. "安装浏览器扩展" in the settings and the tray menu.

## 2027-01-01 — 0.2.0: finds local models, chooses between local and API, files and format

- `ModelLibrary` reads GGUF headers and looks for chat models in the model folder (setting, else `AIModels` on a drive, else `data/models`), LM Studio and Ollama; picks by tested score and free graphics memory; after a failed start or slow answers only smaller ones get a turn for half an hour. Not tried on a computer that has Ollama or LM Studio.
- `AiSource`: automatic / local only / API only. Automatic = the API first if there is one, the local model when it does not answer, a new try after five minutes. A cloud still gets text only after a click. Tested with a fake service, not with a real API.
- Opens and saves text files (`TextFile`: keeps encoding and line ends, never overwrites a file that changed elsewhere); Word documents go to Word. `Formatter.Tidy` tidies the format without a model.
- New rule: have / has went → went or gone, and 26 more verbs.
- The test window `DeskRig` is DPI-aware now; places of the underlines checked at 100 % and 150 % scaling (coordinates on the invisible desktop, not by eye).
- Five models compared; Qwen3-4B stays the default, see `docs/MODELS.md`.

## 2027-01-01 — Fixes before the release of 0.1.0

- The grammar pass before a rewrite no longer touches quotations (`TextTools.KeepQuotes`) and may not lose limits or facts (`Judged` now also checks this step). The later checks compared with the text it had already changed, so they could not notice.
- New checks: at the earliest / latest, at least / most, only, unless, "you owe", take back → return, not want → refuse (`LimitWords`, `Changed`).
- False alarms: "at the earliest" became "at the early", and "ten minutes" was to be deleted from "It takes ten minutes at most". Figures are no longer suggested for deletion (`IsTaste`).
- The program and the README say that a local rewrite has to be checked before use.
- The user's decision: the ten roles need not all reach 90 (mean of round two: 71.6); publish after these fixes. No role has scored the program since.

## 2027-01-01 — Qwen3-4B against Qwen3-8B (both Q4_K_M): no change

- 36 new sentences with subtle mistakes: 4B corrected 27, 8B 31. 24 correct but unusual sentences: 2 against 4 false alarms.
- 40 rewrites, judged by an agent that did not know the models: 14 wins each, 12 ties; serious changes of meaning 4 (in 4 rewrites) against 7 (in 4), minor ones 9 against 23; quality 3.40 against 3.55 of 5. Prompts and checks were tuned on the 4B model, and the sample is small.
- Speed: a sentence takes 0.13 s against 2.1 s, a rewrite 3.1 s against 35.6 s. Other programs held much of the graphics memory and about 2 GB of the 8B model were pushed into ordinary memory; its speed with free graphics memory was not measured.
- Gap found: the grammar pass before a rewrite does not lock quotations (the 8B model made "I fixed" of "I fix"). Not fixed yet.
- Tools: `tools/compare_models.py`, `tools/shared_model.py [port] [model file]`.

## 2026-12-31 — Round two finished: changes after roles 7–10

Scores: 7 business 66 (round one 67), 8 job seeker 77 (76), 9 chat 70 (73), 10 power user 74 (75). Mean of all ten 71.6, round one 71.2; nobody reached 90 and there is no clear progress. Every round uses new agents and new texts; roles 8–10 of round one already had an improved version and the package changed during round two, so the rounds are not strictly comparable. The changes below came after the scores.

- **Underlines in the editor were misplaced** from about the fifth line break: WPF counts line breaks differently in line numbers and character positions. Only character positions are used now.
- **Rewrites that change the meaning**: "before 5 May" to "by 5 May", "I" to "you", asking a colleague to visiting them, a hope to a promise are now retried, left as written or reported.
- **What to write next**: experience and reasons nobody mentioned become [blanks]; it does not contradict a price already given; no figures in the Chinese that the English lacks.
- **False alarms**: the end of an unfinished sentence is not judged; contractions and "Thanks" are marked from 74 instead of 60–65; "Fingers crossed", "hit target", "In my third year I", stretched words and chat abbreviations are left alone.
- **A spelling hint vanished** ("Intership"): long words that lack one letter stay marked.
- New rules: dont → doesn't (also after nouns and names), didnt went, arrive to, have been ... last, comply to, control the invoice, actual price list, until Friday, "As a customer, we", some dangling modifiers, the batch ... were, Lead → Led in resumes.
- Messages to recruiters count as job texts; "correct all" says so when nothing must be changed; a chat message that begins like the last one keeps its skipped words; the limit for long texts in other programs is 60,000 characters instead of 20,000 (not tried with a long text yet).

Tests (packaged program, unpacked7): units 134 + 16, browser 16/16, Word and other programs 24/24. Corpus: own 131/133 with 0/64 false alarms, roles 19/21 with 0/17, heldout 154/160 with 1/140, blind 145/150 with 0/150 (one detection less in each of the last two).

Still open: ignored words are hinted again after a restart (the card says so now); undo of typing takes back too much; a closed site still sends its text to the local program; "more concise" shortens little; the overall review is thin.

## 2026-12-31 — Round two: changes after roles 4–6

Scores: 4 professor 74 (round one 72), 5 writer 67 (67), 6 office worker 75 (68).

- **Quoted speech was rewritten**: quotations are locked during a rewrite and put back as they were; if that fails the original stays.
- **Verdicts and facts were exchanged** (left the sample → were excluded; not fatal → not critical; I am not convinced → does not support; an invented "due to"): code compares sentence by sentence, a doubtful sentence stays as written, and what is still doubtful is shown.
- **"Put back" wrote a rewrite that was only previewed**: with a preview open the button now says that the rewrite is applied too.
- Quotations and brackets with several sentences keep their punctuation; low formality no longer lower-cases sentence starts; ignored words are left alone by rewrites.
- When a message asks for several things, "what to write next" answers each, with [blanks] for unknowns and a "check that this is true" mark on statements; no more "I can't assist".
- Capitalised words inside a sentence wait for the model before a spelling hint; the quick check reuses what the model said about unchanged sentences.
- One-word completions are no longer dropped.
- New scene "article / creative"; referee reports count as academic. Long unchanged parts of a rewrite are folded.
- New rules: have not confirm, I still waiting, the rest 300 units, ", however"; false alarms on "Were the instrument as" and "moved on 1974" are gone.

Tests (packaged program): units 129 + 16, browser 16/16, Word and other programs 24/24. Corpus: blind 146/150 with 0/150 false alarms, heldout 155/160 with 1/140, own 131/133 with 0/64.

Still open: most dangling modifiers are missed; the overall review is thin; there is no list of ignored words.

## 2026-12-31 — Round two: changes after roles 1–3

Scores: 1 beginner 68 (round one 71), 2 undergraduate 76 (72), 3 researcher 69 (66). Hardly any progress in points; new texts found new problems.

- **Right hints vanished after a second**: when the model's version is refused as too different, the quick hints stay; for the moment after a correction the known answers stay too.
- **What to write next** always speaks for the writer, leaves personal facts as [blanks], keeps dates and does not ask twice; friendly letters get no "if you agree"; inserting works in an empty reply box.
- **Putting back**: no full stop added to half a sentence; the caret stands behind an applied rewrite in the browser; inserted sentences never land inside a word or sentence.
- **LaTeX**: package names, settings and % comments are skipped; no $ added to plain text.
- **Claims**: a hedge that disappears or is added is reported; "not always" is left alone.
- **Skipping**: text that was deleted, undone or replaced by another text no longer counts as deliberate; only chat-like text sent as it was does.
- **Grey completion was rare**: requests made while the model loads are no longer lost; threshold from -1.7 to -2.4.
- New rules: a + vowel, a $n$, each of ... is, each + singular, compare with, 3 dataset, I and my friend, very love; the false "be used to + verb" is gone; meanings follow noun or verb use.
- A Chinese word in an English sentence gets an English offer (click only); reviews of academic introductions name overclaims, a missing gap and a missing contribution.

Tests (packaged program): units 128 + 16, browser 16/16, Word and other programs 24/24. Corpus: blind 146/150 with 0/150 false alarms, heldout 156/160 with 1/140.

## 2026-12-31 — Changes after roles 8–10

Role 8 (job seeker) 76, 9 (chat) 73, 10 (power user) 75.

- **A double click on a fix button damaged the text ("vendorss")**: a used hint is gone at once, a hint must still exist when it is applied, and a word that got more letters is another word.
- **Deliberate spellings were marked again in every chat message**: a message sent unchanged after its hint was visible for 2 seconds settles the word; the same misspelling found later in a long text no longer counts as deliberate.
- **Put back in Word** finds the paragraph after text was added before it, keeps the panel open with a message if it cannot, and includes a preview that was not applied yet.
- **Long texts** are checked in portions from the caret: first hints after 1.2 s for 10,120 words (before: 16.6 s for 8,700).
- Resumes: scene detected, bullets kept, skills not raised ("a little" to "familiarity" is refused).
- "Correct all" waits for a running check and works once by click when live checking is off; an empty reply box has a way in.
- Verbs get verb meanings; new rules: borrow me, he dont, am very like, many homework, tell to, alot, rollback, since one year and others.

Tests (packaged program): units 126 + 16, browser 15/15, Word and other programs 24/24.

## 2026-12-31 — Changes after the first round of role tests

Agents in roles 1–7 operated the packaged program and scored it 71, 72, 66, 72, 67, 68, 72 (roles 8–10 only test the new version). Main problems and what was done:

- **Rewrites changed facts** (a lowest price became a highest one, lost sentences, negation, stronger claims): text is now rewritten line by line, and code compares figures, sentences, negation and the direction of limits. A bad result is tried again, three times at most, then only the grammar is corrected; a changed strength of claim is shown to the user.
- **"What to write next" agreed to the other side's terms**: when a message asks for something and the writer has not answered yet, it offers one sentence each to agree, decline and discuss, labelled by the program; figures nobody wrote stay open.
- **Completion off topic**: it stops when the whole of it is less than about 20 % sure, writes no dates or figures, stays away after a sign-off, and knows the message being answered (on this computer only).
- **The caret jumped after a correction**: editor and extension now return to where the writer was.
- **Missed errors**: sentences that the model returned unchanged are read a second time; "yesterday" in one sentence informs the tense of the next; LaTeX environments are protected.
- Overall advice: the model names the role of each paragraph, code decides the order; in rich text the order is only advised.
- Interface: view of the clean result; stale previews close; a site switched off can be reopened at once; the selection bar follows the scene.

Tests (packaged program): units 115 + 16, browser 13/13, Word and other programs 23/23. Corpora: own 131/133 found, no false alarm; second set 157/160, 1 false alarm; former blind set 147/150, none (all used for tuning by now).

**Still weak**: the 4B model sometimes adds a detail ("45 days" became "a 45-day lead time") that code may not notice; dangling modifiers are mostly missed.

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
