# wpiper-speak

Speaks text with a [Piper](https://github.com/OHF-voice/piper1-gpl) or
[wpiper](https://github.com/egrigor86/wpiper) voice. For Windows; no Python.

## The window

Open `wpiper-speak-gui.exe`. Choose the folder your voices are in, type something, and pick **Play**,
**Save** or **Play and save**. The button at the top of the sidebar folds it away, and minimizing puts
the window in the system tray (turn that off in the View menu). Playing starts once all of the speech
has been made. Your choices are kept in `%LOCALAPPDATA%\wpiper-speak\settings.json`; what you type is not.

## The API

The **API** page lets other programs and devices ask for speech. Choose the port and who can
connect, and add as many routes as you like. Each has its own name, and its own choice of voice and of what
happens to the speech: send it back, stream it, play it here, save it here, or send it on to an outgoing route.
See [docs/API.md](docs/API.md) for how to call it.

## The API tester

`wpiper-speak-tester.exe`, also in the Help menu, tries an API the way another program would: this one, or any
that works like wpiper's `/speak` and `/profiles`. It sends each line of text in turn, then saves and plays the reply.

## The command line

```
echo The washing is done | wpiper-speak --model christopher.onnx --out done.wav
```

It reads UTF-8 text from standard input and needs both of the voice's files, `name.onnx` and
`name.onnx.json`, side by side. Only voices that use espeak phonemes work, which is most of them. A
voice with several speakers uses the first. Run without options, `wpiper-speak` opens the window.

## Build

Needs the .NET 10 SDK:

```
dotnet publish WPiperSpeak.csproj -c Release -o publish
```

Building sends anonymous usage data to Avalonia unless `AVALONIA_TELEMETRY_OPTOUT=1` is set. The
program itself sends nothing.

Keep the whole `publish` folder together; the program needs the files beside it. Each CI run also
builds it on Windows, checks it against wpiper, and attaches it as `wpiper-speak-win-x64`.

## What is here

| | |
|---|---|
| `Program.cs`, `Speaker.cs`, `Phonemizer.cs`, `Voice.cs` | the program: command line, text to phonemes, phonemes to audio |
| `App/` | the window |
| `native/win-x64/`, `build-espeak.sh` | the espeak-ng DLL and the script that builds it |
| `espeak-ng-data/` | language data, including Australian English |
| `tests/check.py` | compares phonemes with wpiper's, and makes some audio (Windows only) |
| `tests/App/`, `tests/open-window.ps1` | test the window without a screen, and the real one on Windows |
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

It also uses [ONNX Runtime](https://github.com/microsoft/onnxruntime) and
[Avalonia](https://github.com/AvaloniaUI/Avalonia) (both MIT).
