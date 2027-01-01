# Which local model / 本地模型怎么选

Measured 2027-01-01 on an RTX 5070 Ti Laptop (12 GB, about 4 GB held by other programs) with the program's own settings. Q4 files. Rewrites: 40 texts, two judges who did not know the models. 同一套题，评审不知道模型名。

| Model | 36 subtle mistakes, right | 150 unseen mistakes, right | False alarms (174 clean) | Check / rewrite, median | Rewrites with a serious change of meaning (judge 1 / 2) | Quality of 5 |
|---|---|---|---|---|---|---|
| **Qwen3-4B** (default) | 27 | 143 | 2 | 0.13 s / 3.5 s | 1 / 1 | 3.62 / 3.60 |
| Qwen3-8B | 31 | 146 | 9 | 0.2 s / 4.8 s | 2 / 2 | 3.62 / 3.73 |
| Qwen3.5-9B | 30 | 145 | 14 | 0.25 s / 5.2 s | 5 / 5 | 3.30 / 3.23 |
| Gemma 4 12B (QAT) | 34 | 147 | 14 | 1.9 s / 22 s (did not fit) | 8 / 8 | 3.23 / 3.25 |
| Qwen3.5-4B | 32 | 147 | 19 | 0.2 s / 4.8 s | 7 / 9 | 3.00 / 3.10 |

The prompts, the filters for false alarms and the checks of rewrites were tuned on Qwen3-4B, which favours it. 提示词和过滤规则是按 Qwen3-4B 调的，对它有利。

`ModelLibrary` looks in the model folder (setting, else `AIModels` on a drive, else `data/models`), LM Studio and Ollama, and takes the best tested model that fits into the free graphics memory. To add a model: `sh`-style comparison with `tools/compare_models.py`, then a line in `ModelLibrary.Tested`.
