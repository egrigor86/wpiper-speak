# The API

Turn it on from the API page in wpiper-speak. **Incoming routes** are where other programs ask for speech.
Add as many as you like; **Copy example** gives you a command to try one. With the usual settings the address is `http://localhost:8036/speak`.

## Asking

Send the text in whichever way suits the caller:

| | |
|---|---|
| Plain text | `POST` with `Content-Type: text/plain` and the text as the body |
| JSON | `POST` with `Content-Type: application/json` and `{"text": "Hello", "voice": "christopher"}` |
| Form | `POST` with the fields `text` and `voice` |
| Address only | `GET http://localhost:8036/speak?text=Hello&voice=christopher` |

`voice` is optional; without it, the voice chosen in the window speaks. If the route always uses one voice,
`voice` is ignored. `input` works in place of `text`
in JSON. If a key is needed, send the header `Authorization: Bearer <key>` or `X-Api-Key: <key>`.
Text can be up to 1 MB.

## Voices

`GET /voices` or `GET /profiles` lists the voices, in the forms wpiper's own server uses:

```
{"voices": ["amy", "christopher"], "available_profiles": ["amy", "christopher"],
 "default": "christopher", "default_profile": "christopher", "supported_response_formats": ["wav"]}
```

Change these names under **Connection**, or empty the box to turn the list off. They need the key if speech does.

## What comes back

You choose this for each route in the window, not in the request, so a caller cannot make the computer play or save things
you did not allow.

| When asked | Reply |
|---|---|
| Send back the finished audio file | a WAV file |
| Stream the audio as it is made | a WAV file, one sentence at a time. Its length is not known at the start, so the header gives the largest possible |
| Play it on this computer | `{"seconds": 1.7, "playing": true}`, before it finishes playing. Several requests play one after another |
| Save it on this computer | `{"seconds": 1.7, "saved": "2026-01-31 091500 Hello.wav"}` |
| Play and save it | both |
| Send it to an outgoing route | `{"seconds": 1.7, "sent": "Kitchen speaker"}`, once it has arrived |

Problems come back as `{"error": "..."}` with status 400 (the request), 401 (the key), 403 (a web page
without a key), 404 (the route), 405, 413 (too long), 415 (audio instead of text) or 500 (the speech failed; the window says why).

## Outgoing routes

An outgoing route is another address that finished speech can go to, from an incoming route or from **Send to**
on the Speak page. wpiper-speak sends a `POST` with the WAV file as the body and `Content-Type: audio/wav`. The
file's name, taken from the text, is in `Content-Disposition`. If the route has a key, it goes in
`Authorization: Bearer <key>`. Any 2xx answer within 60 seconds counts as delivered; redirects are not followed.

## Safety

- **Only this computer** refuses everything else. **Anything on my network** can make Windows ask about its
  firewall the first time; allow private networks only.
- Turning on the network turns on the key too. You can turn it off, but then anyone on the network can use it.
- It uses plain HTTP, so others on the network could read the text and key as they pass. Do not open the port to the internet.
- Keys are kept unencrypted in your settings file.
- Web pages from other sites cannot use it.
