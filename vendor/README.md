# vendor

Pins and mirrors for everything outside this repository.

- `sources.json` is committed and refreshed by `.github/workflows/refresh-vendor.yml` every day. It records the pinned commit, version and SHA-256 of each upstream archive.
- The actual files live in the `vendor-latest` release as `vendor-bundle.zip`, uploaded by the same workflow. That keeps git history small while still giving one place with the latest copies.

Contents of the bundle:

- `CivSwitchFS-kaiHEN-c493222.zip` and the extracted tree, from s8n
- `esptool-windows-amd64.zip` and `esptool\`, v5.6.0
- `CivSwitch-main.zip` and `CivSwitch\` (Gezine, includes `PicoSwitch/` for the UF2 build)

Rebuild locally with `bootstrap_sources.ps1`.
