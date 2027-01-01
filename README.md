<img src="assets/app-512.png" width="96" align="left" alt="WriteLark icon">

# WriteLark 文雀

An English writing assistant for Chinese speakers: it checks while you write and explains every correction in Chinese.
<br clear="left">

[简体中文](README.zh-CN.md) · [Download for Windows](https://github.com/liliyawanttosleep/WriteLark/releases/latest)

- **Checks while you write** in web pages, Word and other desktop programs. Each card shows the correction, its Chinese meaning and a one-line reason. One click corrects it and moves on to the next.
- **Stays out of the way.** It never changes your text by itself. Hints you do not take go quiet, so deliberate misspellings are left alone.
- **Knows the scene**: chat, mail, job application, essay or paper, detected automatically or fixed by you, with a slider for formality or academic density.
- **Rewrites and completes**: more formal, more natural, shorter, politer, academic. You see each difference first, and one undo takes everything back. Grey text suggests what comes next; Tab accepts it.
- **Files and format**: open, edit and save txt, md and tex; Word documents are checked in Word. "整理格式" tidies spaces, punctuation, quotation marks, list marks and blank lines without touching a word.
- **Local by default.** Checking and completion only use engines on your computer. You can add your own API: in automatic mode it comes first and the local model steps in when it does not answer, or you fix one of the two. **Text is sent only when you click**.

## Getting started

1. Download the zip, unpack it anywhere except `Program Files`, and run `WriteLark.exe`. It sits in the notification area.
2. Models that are already in the model folder, LM Studio or Ollama are found, and one that fits into the graphics memory is chosen. If there is none, download the recommended one (2.5 GB) in 设置 → 本地模型 (settings, local model). Without it you still get basic spelling and grammar checks, but no errors that need an understanding of the sentence, no completion and no rewriting.
3. Browser (once): press 开始安装 in 设置 → 浏览器. The address of the extensions page is copied; paste it into Chrome or Edge, switch on developer mode, drop the selected `extension` folder onto the page and reload your pages. Later versions load by themselves.
4. Word and other programs need no installation. Where WriteLark cannot read the text, select it and press **Ctrl+Alt+G**.
5. Starting with Windows is a switch in 设置 → 程序.

Settings and words are in `data` in the program folder, so the folder can be moved as a whole. So is the model, unless a drive has a folder `AIModels`, which several programs can share. Measured comparison of models: [docs/MODELS.md](docs/MODELS.md). API keys are encrypted by Windows and must be entered again on another computer. The interface is in Chinese.

Windows 10 or 11, 64-bit. The local model wants 4 GB of graphics memory; where it is too slow, WriteLark falls back to its fast checks. The program is not code-signed, so Windows may warn about an unknown publisher.

## Limits

- **Google Docs, Tencent Docs, Kingsoft Docs, Shimo and Word for the web** cannot be read or changed safely by an extension, so there are no live underlines. Select text and press the button in the lower right corner, then put the result back. It goes back as plain text: formatting inside the selection is lost.
- Programs that draw their own interface (some chat programs) may not be readable either. Use the hotkey.
- Code editors, terminals and password managers are left alone. Programs running as administrator are not supported.
- **Check a rewrite before you use it.** The program compares figures, dates, quotations, negations and limits and warns about what it notices, but the small local model can still shift the meaning: in a test with 40 rewrites, 4 did so seriously and without a warning. For important texts use your own API, and read the result again.
- The checks miss some mistakes, mostly subtle ones that depend on the whole sentence (27 of 36 corrected in a hard test).

## Privacy

Password and payment fields are never read. The log never contains your text. There is no telemetry. The program goes online in two cases only: you click to download the model, or you click a button that uses your API.

## Building

You need the .NET 10 SDK. `tools\fetch_engines.ps1` gets Harper and llama.cpp; `tools\publish.ps1` makes `publish\WriteLark`. See [AGENTS.md](AGENTS.md) for the structure and tests and [the log](docs/DEVLOG.en.md) for the state of the work.

MIT licence. Components: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
