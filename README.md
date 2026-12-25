<div align="center">

<img src="src/Desky.App/Assets/Desky.png" width="96" alt="">

# Desky

**Different devices. Same desktop.**

Free. Source-available. Privacy-first.

[![Build](https://github.com/S4GI0/desky/actions/workflows/build.yml/badge.svg)](https://github.com/S4GI0/desky/actions/workflows/build.yml)
![Windows 10 and 11](https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4)
![x64 and ARM64](https://img.shields.io/badge/x64%20%7C%20ARM64-555)
[![License: source-available](https://img.shields.io/badge/license-source--available-E8590C)](LICENSE)
![Status: preview](https://img.shields.io/badge/status-preview-8A8D93)

[Install](#install) · [Use](#use) · [Walkthrough](docs/WALKTHROUGH.md) · [Privacy](PRIVACY.md) · [Security](SECURITY.md)

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/screenshots/15-main-window-dark.png">
  <img src="docs/screenshots/15-main-window.png" width="560" alt="Desky's main window with sample desktops">
</picture>

</div>

Desky is a free Windows utility that switches your real Windows desktop between several folders. One of them can be your **Universal Desktop**: it lives in a synced folder, so the same desktop appears on every computer you use. Desky remembers where the icons were on each desktop and puts them back.

- **Your real desktop.** Desky changes the folder Windows itself uses. There is no overlay and no fake desktop window.
- **Every desktop keeps its own look**, separately for each monitor arrangement: icon positions, icon size, sorting, auto arrange, align to grid, and whether icons are shown.
- **Any combination.** One universal and one local desktop, only local ones, as many as you like, or only the universal one. Any desktop can take over the universal role later.
- **Any sync app.** Google Drive, OneDrive, Dropbox, Nextcloud, Syncthing, or any folder at all. Desky doesn't sync anything itself.
- **Private.** No account and no telemetry. Desky works offline and goes online only to look for updates, when you ask or opt in.
- **Your files stay where they are.** Switching never moves, copies or deletes files.

| Switching on Windows | From the desktop's own menu |
| --- | --- |
| ![Switching between two desktops with different icon sizes and positions](docs/recordings/0-switching-windows-server.gif) | ![Choose Desktop in the right-click menu](docs/screenshots/windows-server/2-menu-local.jpg) |

| Choose your desktops | Move the universal role |
| --- | --- |
| ![Setup asks which desktops you want](docs/screenshots/14-which-desktops.png) | ![Menu of a desktop](docs/screenshots/18-desktop-menu.png) |

The upper pictures are from Windows Server 2025, which shares its desktop with Windows 11. The recording has the original timing, on a virtual machine that was busy recording. The lower ones show the real program with sample data on Wine. The [visual walkthrough](docs/WALKTHROUGH.md) has every screen and says how each picture was made.

## Status

Version 0.5.0-preview.1 is a **preview**, not a stable release. The switching logic is covered by automated tests. The maintainer has used version 0.4.0 on a Windows 11 PC, where switching and restoring icons worked, and reported some flaws. Version 0.5.0 was tried on Windows Server 2022 and 2025, which share their Explorer with Windows 10 and 11: switching, icon positions and view settings, the right-click menu, ending Desky in the middle of a switch, and installing and uninstalling worked. **It has not been confirmed yet on Windows 10 or 11 themselves, with several monitors, with high scaling, or with a real sync folder.** See [what is and isn't verified](docs/TESTING.md#what-is-verified). Until the [manual checklist](docs/TESTING.md#manual-checklist) has been completed, try it where a mix-up of icon positions would not hurt.

## Install

Desky needs Windows 10 version 1809 or later, or Windows 11 (x64 or ARM64). You don't need to install .NET or have administrator rights.

Download from the [releases page](https://github.com/S4GI0/desky/releases). If it is still empty, [build Desky yourself](docs/BUILDING.md).

- **Installer:** run `Desky-<version>-<arch>-setup.exe`.
- **Portable:** unzip `Desky-<version>-<arch>-portable.zip` to a folder of its own and start `Desky.exe`.

Releases are **not code-signed**, so SmartScreen may warn about an unknown publisher. Compare your download with `SHA256SUMS.txt` on the release page.

## Use

1. On first launch, choose which desktops you want: universal and local, only local, or only universal. Then assign a folder to each. It can be the desktop you have now, another folder or a new one. Nothing is moved or switched. On your other computers, choose the same synced folder as Universal Desktop.
2. Switch from the tray icon, with a shortcut, from the main window, or from the **right-click menu** of the desktop.
3. For one-click switching, find **Desky Quick Switch** in the Start menu, right-click it and choose **Pin to taskbar**. With two desktops it toggles between them. With more, you decide in Settings whether it goes to the next one, the last used one, or shows a menu.

**Right-click the desktop**, or **Desktop** in File Explorer, and choose **Switch to Universal Desktop** or **Switch to Local Desktop**. The latter goes to the local desktop you used last. With several local desktops there is also **Choose Desktop**. On Windows 11, the entries are under **Show more options** (Shift+F10). You can turn them off in **Settings > Switching**. In a portable copy they are off at first.

**The universal role** is a label you can move: open the menu (•••) of a desktop and choose **Use as Universal Desktop**. No files move. Syncing its folder is up to your sync app.

To go back to a desktop, switch to it. **Uninstalling** leaves the desktop you are using in place, with all its files. Only if its folder can't be opened does the uninstaller choose one that works.

**Icons and view settings** are saved and restored at each switch. You keep changing them where you always did, in the **View** and **Sort by** menus of the desktop, and Desky has no settings for them. A new desktop starts with the Windows defaults. What Desky saves stays on this PC, so each of your computers can have its own. Desky doesn't watch your desktop in between. If it can't save them, it asks before it switches. While a switch runs, the icons are hidden, so you don't see them in the wrong places.

**Updates** are signed and come from the official GitHub Releases. Checking automatically is off until you turn it on. [How updates work](docs/UPDATES.md), also for portable copies.

## Good to know

- **Sync status:** Desky can't see whether your sync app is finished. Check that app.
- **Public Desktop:** Windows adds the items in `C:\Users\Public\Desktop` (often app shortcuts) to every desktop.
- **Shortcuts (`.lnk`)** on a shared desktop only work on computers that have the same app in the same place.
- **OneDrive desktop backup** wants to own the desktop folder and can conflict with switching. Desky detects it and explains what to do. It never changes OneDrive's settings.
- **Work computers:** if your organization manages the desktop folder, Desky can't switch it.
- **Auto arrange icons:** while it is on, Windows decides where icons go, and Desky leaves them alone.

More: [Architecture](docs/ARCHITECTURE.md) · [Recovery](docs/RECOVERY.md) · [Updates](docs/UPDATES.md) · [Building](docs/BUILDING.md) · [Testing](docs/TESTING.md) · [Privacy](PRIVACY.md) · [Security](SECURITY.md) ([audit](docs/SECURITY-AUDIT.md)) · [Contributing](CONTRIBUTING.md)

## License

Desky is **source-available** under the [Desky Source Available License 1.0](LICENSE) (draft, awaiting legal review). It is not open source.

- **You may** use official releases for free, read and audit the source code, and change and build it for yourself.
- **You need permission to** pass on Desky or changed versions, sell them, use the code in other products, or upload Desky to stores, download sites or package repositories. Please share the official link instead.

Every feature is free, and there are no paid versions. Versions up to 0.2.0-preview.1 were released under the MIT License, and those rights remain.
