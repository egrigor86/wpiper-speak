"""Checks wpiper-speak against wpiper itself. Windows only; needs a checkout of wpiper.

Usage: python check.py <wpiper checkout> <folder with wpiper-speak.exe>
"""
import json
import subprocess
import sys
import tempfile
import wave
from pathlib import Path

here = Path(__file__).parent
sys.path.insert(0, sys.argv[1])
exe = str(Path(sys.argv[2]) / "wpiper-speak.exe")
from wpiper.phonemize_espeak import EspeakPhonemizer  # noqa: E402

reference = EspeakPhonemizer(backend="bridge")
lines = (here / "sentences.txt").read_text(encoding="utf-8").splitlines()
voice = json.loads((here / "test_voice.onnx.json").read_text(encoding="utf-8"))
failed = False
with tempfile.TemporaryDirectory() as folder:
    for language in ("en-us", "en-au", "en-gb-x-rp", "en-gb", "de", "fr"):
        voice["espeak"]["voice"] = language
        model = Path(folder) / f"{language}.onnx"
        Path(f"{model}.json").write_text(json.dumps(voice), encoding="utf-8")
        run = subprocess.run([exe, "--model", str(model), "--phonemes"], input="\n".join(lines).encode(), capture_output=True)
        actual = run.stdout.decode("utf-8").splitlines()
        expected = ["|".join("".join(s) for s in reference.phonemize(language, line)) for line in lines]
        wrong = [(e, a) for e, a in zip(expected, actual) if e != a]
        print(f"{language}: {len(actual)} of {len(lines)} lines, {len(wrong)} differ. {run.stderr.decode(errors='replace')}")
        for e, a in wrong[:3]:
            print("  wpiper      ", ascii(e), "\n  wpiper-speak", ascii(a))
        failed |= bool(wrong) or len(actual) != len(lines)

    out = Path(folder) / "out.wav"
    subprocess.run([exe, "--model", str(here / "test_voice.onnx"), "--out", str(out)], input="Hello there. The washing is done.".encode(), check=True)
    with wave.open(str(out)) as audio:
        print("Audio:", audio.getparams())
        failed |= audio.getframerate() != 22050 or audio.getnframes() == 0
sys.exit(failed)
