# Keeping the Convai key private

The headset never holds the Convai key. It asks the ITQAN server for a short-lived
token (`POST /convai/token`, signed-in accounts only) and connects the patient with it.
Gemini already works this way: its key exists only on the server.

Follow the steps in this order. Until step 3 everything keeps working as before.

## 1. Update the server

Check first that this folder is the same version as the server that is live now.
If the live server has newer code, do not deploy this folder over it. Add these to the newer code instead:

- the new file `lib/convai-token.mjs`
- in `server.mjs`: the `createConvaiTokens` import, the `mintConvaiToken` line, and the `/convai/token` block
- in `scripts/stage-railway.mjs`: the `convai-token.mjs` line

In Railway, open the evaluator service, then Variables, and add `CONVAI_API_KEY`. Then deploy as
described in `RAILWAY.md`.

## 2. Check the server

Opening a POST to `/convai/token` without signing in must answer 401. A 404 means the new code is not live.

    curl -i -X POST https://<domain>/convai/token

## 3. Switch Unity

Edit > Project Settings > Convai SDK > Credentials: set Auth Mode to **Auth Token**. Leave the
Token Endpoint URL empty. Press Play in the Editor: the patient must connect (the Editor uses the locally saved key).

Build the APK. The Console must say "the Convai key was kept out of this build". Sign in on
the headset and check the tutorial and the case. The patient needs a signed-in account.

## 4. Replace the old key

Earlier APKs, version control and chats may hold the old key. Create a new key in Convai, put it
in Railway and in Project Settings, then delete the old one. Earlier APKs stop connecting after that.
