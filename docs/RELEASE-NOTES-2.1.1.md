# Winlestia 2.1.1

Released on 2026-12-28. The installer is still unsigned: SmartScreen warns about an unknown publisher; choose "More info", then "Run anyway", and check the SHA-256 below.

A small fix on top of [2.1.0](https://github.com/lilidoxdev/winlestia/releases/tag/v2.1.0). Nothing else changes.

## Fixed

- **Discord invitation:** back at the end of the guided tour, where 2.1.0 had dropped it, and shown as a card on the last page of the installer.

## Upgrading

- Download `WinlestiaSetup.exe` and run it over the existing install. Settings and data are kept.

## Install

Download `WinlestiaSetup.exe` from the [2.1.1 release](https://github.com/lilidoxdev/winlestia/releases/tag/v2.1.1) and run it.

SHA-256: `0fa1c7f4527f9aaaf2edb72e5bd4eb29936b21323293b2bae96a929ca2f9ec90`

Verify in PowerShell:

```powershell
Get-FileHash .\WinlestiaSetup.exe -Algorithm SHA256
```
