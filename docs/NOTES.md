# Notes

This program began as the `wpiper-speak` folder of HomeHub (HomeAssistantWindows, commit `ac6d558`),
which still has its own copy.

## What HomeHub relies on

Keep these working, or change HomeHub's `PiperSpeech.cs` too:

- It runs `wpiper-speak.exe --model <voice.onnx>`, writes UTF-8 text to standard input and closes it.
- Standard output is one complete WAV file and nothing else.
- Exit code 0 means success. Otherwise standard error says why, in words fit for a log.
- It gives up after 60 seconds, and starts the program again for each announcement.

## Compared with wpiper

The phonemes are the same; `tests/check.py` checks that. Differences in the rest:

| | wpiper | wpiper-speak |
|---|---|---|
| Speed and variation (`length_scale`, `noise_scale`, `noise_w`) | options | always the voice's own settings |
| Sentences | `synthesize.py` runs them all through the model at once | one at a time, with a 0.2 second pause |
| Voices with several speakers | not supported | uses the first |
| Output | WAV, MP3, Opus, FLAC, PCM, AAC | 16-bit mono WAV |
| Web server | `wpiper_server.py`, several addresses, OpenAI-compatible | the API page, any number of routes, WAV only ([API.md](API.md)) |
| Audiobooks, subtitles, spelling out numbers | `wpiper/audiobook/` | none |

## Worth knowing

- `wpiper-speak.exe`, `wpiper-speak-gui.exe` and `wpiper-speak-tester.exe` are small starters for one program,
  `wpiper-speak.dll`. Windows decides from the .exe whether to open a console, so one cannot do both well.
- `espeak-ng.dll` is espeak-ng `724808c5`, the revision piper1-gpl uses. The Australian changes were
  made against `688cb603`. Only the data was rebuilt for them, not the DLL.
- espeak-ng is not thread-safe. A program that serves several requests must take turns.
- Windows has an older `onnxruntime.dll` of its own, so `Voice.cs` loads ours by its full path first.
- espeak-ng ends the whole program, without a message, if its data is missing.
- `reference/wpiper/` leaves out training. The full project is https://github.com/egrigor86/wpiper.
