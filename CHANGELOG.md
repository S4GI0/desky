# Changelog

This project follows [Semantic Versioning](https://semver.org).

## 0.5.0-preview.2 (2026-12-25)

Preview. If you use 0.5.0-preview.1, install this version over it. Your desktops, settings and icon positions are kept.

### Fixed

- **The desktop could stay empty after a switch.** If Explorer was stuck for more than about 10 seconds, for example on a cloud drive, it could hide the icons after Desky had stopped waiting for it, and nothing showed them again. Files were never affected. Icons now come back as soon as Explorer responds
- **Restore icon positions** also shows icons that stayed hidden

## 0.5.0-preview.1 (2026-12-25)

Preview. Tried on Windows Server 2022 and 2025, not yet on Windows 10 or 11. See [what is verified](docs/TESTING.md#what-is-verified).

### New

- **Right-click menu** of the desktop, and of Desktop in File Explorer: switch between the universal and the last used local desktop, or choose one. On Windows 11 it is under **Show more options**. It can be turned off in Settings
- **Every desktop keeps its own view settings:** icon size (also custom sizes from Ctrl + mouse wheel), sorting, auto arrange, align to grid, and whether icons are shown. Until now Windows used one set for all of them. Change them in the desktop's own menus as always
- Choose your combination during setup: universal and local, only local, or only universal
- Any desktop can become the Universal Desktop later, or stop being it. A cloud marks the one that has the role

### Changed

- Icons are hidden while a switch puts them in place, so they no longer appear in wrong positions first. Desky shows them again after errors and crashes too. If you hide desktop icons yourself, they stay hidden
- Saving and restoring icons is part of every switch. The option to turn it off, **Save icon positions** and the **Icons** page in Settings are gone. **Restore icon positions** stays in the menus, for when another program moved your icons
- Desky waits until Explorer has settled instead of a fixed time
- The window background is opaque. The see-through one made colors look blotchy

### Fixed

- Switching could stop with "Explorer didn't show the new desktop in time" although Explorer was still loading, for example from a cloud drive. Desky restarted the loading every 2 seconds, ignored that the new desktop was already showing if single files were missing, and gave up after 12 seconds in any case. The log now records what Desky saw
- Windows' own window buttons no longer show through behind Desky's

### Security

- Results of a review of the whole project are in [docs/SECURITY-AUDIT.md](docs/SECURITY-AUDIT.md)
- A link or junction to a protected folder is refused as a desktop
- Damaged journal or layout files can no longer block switching
- System libraries are loaded from the Windows folder only, and folders are opened without searching for `explorer.exe`
- Workflows use fixed versions of actions and tools

## 0.4.0-preview.1 (unreleased)

Preview. Switching, icon positions, updates and the see-through window background have not been verified on a physical Windows PC.

### New

- New look: layered glass that blurs what is behind it and catches light under the pointer, in light and dark
- Switching is shown as it happens, from the desktop you leave to the one you go to. The new one is marked only after Windows shows it. Failed switches and returns look different
- Pages, tabs, dialogs, messages, toggles and themes change with short movements that can be interrupted
- **Settings > General > Reduce motion**. The Windows setting for animation effects is respected too

### Changed

- Desktops, Settings and About are pages of one window. Dialogs open inside it
- Settings has five short sections, and updates are one of them
- A message about an earlier switch goes away when a new one starts
- The window opens in its own color instead of flashing black
- On Windows 11, the maximize button offers the snap layouts

## 0.3.0-preview.1 (unreleased)

Preview. Switching, icon positions and updates have not been verified on a physical Windows PC.

### New

- Updates from GitHub with release notes, one click to install, a signature check and a way back if installing fails
- Checking for updates automatically is optional and off until you turn it on
- Setup has one page each for the Universal and the Local Desktop. Either can use your current desktop, another folder or a new one
- If a universal folder isn't synced yet, setup explains how to do that in your sync app

### Changed

- Icon positions are saved and restored only when you switch. Desky no longer checks them in the background
- If icon positions can't be saved, Desky asks before it switches
- Saving icon positions is on by default, also after updating. You can turn it off in Settings
- All desktops are equal: the separate command for restoring the original desktop is gone. Switch to a desktop to go back to it
- Uninstalling keeps the desktop you are using, unless its folder can't be opened
- Any desktop that isn't in use can be renamed, moved to another folder or removed
- License: Desky is now source-available under the Desky Source Available License 1.0. Earlier versions stay under the MIT License

### Removed

- Restoring icon positions by itself after Explorer restarts or monitors change. Use **Restore icon positions** in the tray menu

## 0.2.0-preview.1 (unreleased)

Preview. Switching and icon positions have not been verified on a physical Windows PC.

### Interface

- New icon, typography and colors, with matching light, dark and contrast themes
- Main window with the current desktop first and a preview drawn from saved icon positions
- Setup explains each step in plain words and says that your sync app does the syncing
- Settings regrouped, new appearance option, new About page with privacy, license and notices
- Messages can be dismissed, stay in the window, and offer the next step
- Works down to 440 x 400, scales sharply, and can be used with the keyboard and a screen reader
- Shortcut fields warn about combinations that type a character on your keyboard

### Fixed

- Restoring the original desktop, also by the uninstaller, was refused while Desky was reloading or saving icons
- Losing `original-desktop.json` no longer means losing the way back: there is a second copy
- An interrupted switch is repaired before the next one, without restarting Desky
- Icon positions are restored after Explorer restarts, and Explorer's temporary arrangement is never saved over them
- An unexpected error during a switch no longer closes Desky
- Desky says so if another copy is running but doesn't respond
- A drive that comes back updates every message in the window
- Saved layouts are no longer rewritten when nothing changed, and one save reads the desktop once

## 0.1.0 (unreleased)

First version.

- Switch the Windows desktop between any number of folders, with journaled rollback and crash recovery
- Save and restore icon positions per desktop and per monitor arrangement
- Tray menu, global shortcuts, jump lists and a pinnable quick-switch launcher
- First-launch setup that finds Google Drive, OneDrive, Dropbox, Nextcloud and Syncthing folders
- Restore original desktop, also run by the uninstaller
- Installer and portable builds for x64 and ARM64
