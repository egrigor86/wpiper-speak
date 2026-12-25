# wpiper-speak

Speaks text with a [Piper](https://github.com/OHF-voice/piper1-gpl) or
[wpiper](https://github.com/egrigor86/wpiper) voice. One small Windows program; no Python.

```
echo The washing is done | wpiper-speak --model christopher.onnx --out done.wav
```

It reads UTF-8 text from standard input and needs both of the voice's files, `name.onnx` and
`name.onnx.json`, side by side. Only voices that use espeak phonemes work, which is most of them. A
voice with several speakers uses the first.

## Build

Needs the .NET 10 SDK:

```
dotnet publish WPiperSpeak.csproj -c Release -o publish
```

Keep the whole `publish` folder together; the program needs the files beside it. Each CI run also
builds it on Windows, checks it against wpiper, and attaches it as `wpiper-speak-win-x64`.

## What is here

| | |
|---|---|
| `Program.cs`, `Phonemizer.cs`, `Voice.cs` | the program: command line, text to phonemes, phonemes to audio |
| `native/win-x64/`, `build-espeak.sh` | the espeak-ng DLL and the script that builds it |
| `espeak-ng-data/` | language data, including Australian English |
| `tests/check.py` | compares phonemes with wpiper's, and makes some audio (Windows only) |
| `docs/NOTES.md` | what other programs rely on, and how it differs from wpiper |
| `reference/wpiper/` | parts of the Python wpiper to read while adding features; not built or shipped |

## Licence

GNU GPL version 3 or later (see [LICENSE](LICENSE)), because it includes GPL work:

- `native/win-x64/espeak-ng.dll`: [espeak-ng](https://github.com/espeak-ng/espeak-ng) at commit
  `724808c5`, unchanged, built by [build-espeak.sh](build-espeak.sh).
- `espeak-ng-data/`: from wpiper, including its Australian English voice. The changes to
  espeak-ng's sources are in [reference/wpiper/espeak-ng-en-au](reference/wpiper/espeak-ng-en-au/README.md).
- The conversion from text to model input follows piper1-gpl and wpiper, and `tests/test_voice.onnx`
  comes from piper1-gpl. That test voice only makes noise.
- `reference/wpiper/`: unchanged files from wpiper at commit `dd89b197`.

It also uses [ONNX Runtime](https://github.com/microsoft/onnxruntime) (MIT).
