# Security

## Reporting a vulnerability

Please use **Report a vulnerability** on the repository's Security tab (GitHub private vulnerability reporting) instead of a public issue. Only the latest release receives fixes.

## Security model

Desky runs as the signed-in user, without administrator rights, and changes only per-user settings.

- **No elevation.** The manifest requests `asInvoker`, and the installer is per-user.
- **No credentials.** Sync providers handle their own sign-in, and Desky needs no token for updates.
- **One use of the network:** looking for and downloading updates from GitHub, only when the user asks or has turned it on. See below.
- **No injection.** Explorer is controlled through documented COM interfaces only. During a switch, the window that shows the desktop icons is hidden and shown with `ShowWindow`. Nothing of Desky runs inside Explorer, and that includes the right-click menu. If you allow it, Explorer is restarted through the Restart Manager and never killed.
- **Small command surface.** Other processes can only ask Desky to show its window, switch to a desktop *that already exists in Desky* (by id or role), prepare for being uninstalled (which changes the desktop folder only if the current one can't be opened), or exit. A path can't be passed. The named pipe accepts only the same Windows user, and messages are limited to 256 bytes.
- **Right-click menu.** Its commands consist of the path of `Desky.exe` and a fixed word or an id. Names of desktops are used as labels only, and made harmless for Explorer.
- **Untrusted input.** Provider configuration files are parsed defensively. DTDs and external entities are disabled for XML.
- **Protected folders.** Drive roots, the Windows and Program Files trees, AppData, and the root of the user profile are refused as desktops, also through a link or junction.
- **No third-party runtime dependencies** besides .NET itself. Test projects use xUnit and Microsoft.NET.Test.Sdk.

Out of scope: software already running as the same user. It can change the desktop folder without Desky.

A shared desktop is as trustworthy as everyone who can write to that folder. Files and shortcuts that arrive by sync appear on your desktop, so share the folder only with people and devices you trust.

## Updates

An update runs a program from the internet, so Desky treats GitHub, the network and the release page as untrusted. [Updates](docs/UPDATES.md) explains the details.

- Each release has a manifest with version, architectures, sizes and SHA-256 hashes, signed with RSA-PSS (3072 bits, SHA-256). The public key is built into `Desky.exe`. Nothing in the manifest is used before its signature was checked.
- The downloaded installer must match the size and hash in the manifest. It stays locked against changes from that check until it has started.
- Only versions newer than the running one are accepted, and the version in the signed manifest must match the release it is attached to.
- There is no setting, file or environment variable that changes the source or the key.

**Limits.** Someone who can block or alter the connection can hide a new release, but not forge one. Whoever has the private key can sign updates, so it must stay outside the repository. The first download isn't protected by this: releases have no Windows code signature, and `SHA256SUMS.txt` detects damaged downloads but doesn't prove who built them.

## Auditing

[The latest review](docs/SECURITY-AUDIT.md) lists findings, fixes and remaining risks. It was done by the project itself, not by an independent party.

The source is available for independent security and privacy audits, and you may publish what you find. See section 2 of the [license](LICENSE).
