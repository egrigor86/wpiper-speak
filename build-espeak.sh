#!/bin/bash
# Rebuilds native/win-x64/espeak-ng.dll on Linux. Needs git, cmake, ninja-build and gcc-mingw-w64-x86-64.
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
git init -q "$work/src"
cd "$work/src"
# The same revision as piper1-gpl, so that phonemes match what Piper voices were trained on.
git fetch -q --depth 1 https://github.com/espeak-ng/espeak-ng 724808c5a83f9ef95fdd0db886ba7ba537ff224a
git checkout -q FETCH_HEAD
cmake -G Ninja -S . -B "$work/build" -DCMAKE_BUILD_TYPE=Release -DBUILD_SHARED_LIBS=ON \
  -DCMAKE_SYSTEM_NAME=Windows -DCMAKE_C_COMPILER=x86_64-w64-mingw32-gcc \
  -DCMAKE_CXX_COMPILER=x86_64-w64-mingw32-g++ -DCMAKE_RC_COMPILER=x86_64-w64-mingw32-windres \
  -DUSE_ASYNC=OFF -DUSE_MBROLA=OFF -DUSE_LIBSONIC=OFF -DUSE_LIBPCAUDIO=OFF -DUSE_KLATT=OFF -DUSE_SPEECHPLAYER=OFF \
  -DCMAKE_C_FLAGS=-DN_PATH_HOME=4096 "-DCMAKE_SHARED_LINKER_FLAGS=-static -s"
ninja -C "$work/build" src/libespeak-ng/all
cp "$work/build/src/libespeak-ng.dll" "$here/native/win-x64/espeak-ng.dll"
