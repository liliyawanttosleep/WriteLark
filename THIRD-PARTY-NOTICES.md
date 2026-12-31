# Third-party components

WriteLark itself is under the MIT licence (`LICENSE`). The download contains these components; the licence texts are in `licenses` (in the repository: `third_party/licenses`).

| Component | Used for | Licence |
|---|---|---|
| [Harper](https://github.com/Automattic/harper) 3.5.0 (`harper-ls.exe`, unchanged) | spelling and grammar | Apache-2.0 |
| [llama.cpp](https://github.com/ggml-org/llama.cpp) b13868 (unchanged) | runs the local model | MIT |
| LLVM OpenMP (part of the llama.cpp download) | | Apache-2.0 with LLVM exceptions |
| [ECDICT](https://github.com/skywind3000/ECDICT) (reduced to `dict.db` by `tools/build_dict.py`) | Chinese meanings | MIT |
| [WPF UI](https://github.com/lepoco/wpfui) | controls | MIT |
| [NotifyIcon for WPF](https://github.com/hardcodet/wpf-notifyicon) | tray icon | MIT |
| [Anthropic C# SDK](https://github.com/anthropics/anthropic-sdk-csharp) | optional Claude API | Apache-2.0 |
| [.NET](https://github.com/dotnet/runtime) runtime, Microsoft.Data.Sqlite | | MIT |
| SQLitePCLRaw / SQLite | reads `dict.db` | Apache-2.0 / public domain |

The local model [Qwen3-4B](https://huggingface.co/Qwen/Qwen3-4B-GGUF) (Apache-2.0) is not part of the download. The program fetches it when the user asks for it.
