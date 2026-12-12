Relay is now on by default. Nothing to set up.

## What changed

- **No relay settings.** The "Across the internet" block is gone from Settings. The app uses the deployed relay automatically; device-ID connections across networks just work.
- **Baked-in relay.** `https://deskpartner-relay.deskpartner.workers.dev` is the default. Advanced override stays in `state.json` (`RelayUrl`, `RelayEnabled`) for anyone hosting their own worker.
- Everything else is 1.3.0: TLS end to end through the relay, certificate pinning after first contact, same password and consent flow.

## Upgrading

Install `DeskPartner_Setup_v1.3.1_x64.exe`. That is the whole step — the relay connects on its own at launch.

## Limits

- The relay maps device IDs to rooms, not identities. First contact with a stranger's ID is trust-on-first-use; the password and consent dialog are the authorization.
- Free Workers plan is fine for occasional use; heavy screen streaming can hit daily limits.
