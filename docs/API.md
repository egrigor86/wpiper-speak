# The API

Turn it on from the API page in wpiper-speak. The page shows the address, and **Copy example command**
gives you one to try. With the usual settings the address is `http://localhost:8036/speak`.

## Asking

Send the text in whichever way suits the caller:

| | |
|---|---|
| Plain text | `POST` with `Content-Type: text/plain` and the text as the body |
| JSON | `POST` with `Content-Type: application/json` and `{"text": "Hello", "voice": "christopher"}` |
| Form | `POST` with the fields `text` and `voice` |
| Address only | `GET http://localhost:8036/speak?text=Hello&voice=christopher` |

`voice` is optional; without it, the voice chosen in the window speaks. `input` works in place of `text`
in JSON. If a key is needed, send the header `Authorization: Bearer <key>` or `X-Api-Key: <key>`.
Text can be up to 1 MB.

## What comes back

You choose this in the window, not in the request, so a caller cannot make the computer play or save things
you did not allow.

| When asked | Reply |
|---|---|
| Send back the finished audio file | a WAV file |
| Stream the audio as it is made | a WAV file, one sentence at a time. Its length is not known at the start, so the header gives the largest possible |
| Play it on this computer | `{"seconds": 1.7, "playing": true}`, before it finishes playing. Several requests play one after another |
| Save it on this computer | `{"seconds": 1.7, "saved": "2026-01-31 091500 Hello.wav"}` |
| Play and save it | both |

Problems come back as `{"error": "..."}` with status 400 (the request), 401 (the key), 403 (a web page
without a key), 404 (the route), 405, 413 (too long) or 500 (the speech failed; the window says why).

## Safety

- **Only this computer** refuses everything else. **Anything on my network** can make Windows ask about its
  firewall the first time; allow private networks only.
- Turning on the network turns on the key too. You can turn it off, but then anyone on the network can use it.
- It uses plain HTTP, so others on the network could read the text and key as they pass. Do not open the port to the internet.
- The key is kept unencrypted in your settings file.
- Web pages from other sites cannot use it.
