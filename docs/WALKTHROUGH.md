# Visual walkthrough

The first section was taken on real Windows. Everything after it shows the compiled x64 program, version 0.5.0-preview.1, at 200 % scaling **on Wine 10 under Linux, not on Windows.** The blur behind floating bars and dialogs is Desky's own and is real here. Text uses a font of that system instead of Segoe UI, and menus have hard black corners there.

Nothing was edited, except that the recording with simulated Windows carries a line that says so. Each picture has one of these labels:

- **Real:** the program did this itself in that environment.
- **Sample data:** the interface is real, but the desktops and icon positions were prepared for the picture.
- **Simulated state:** the condition was created by hand, for example by changing the desktop setting outside Desky.
- **Test server:** real downloads, checks and installation, but from a local server and with a test key instead of GitHub. "0.5.0-preview.2" exists only there.
- **Simulated Windows:** a test build in which a stand-in answers instead of Windows' Explorer. Interface and switching logic are the real ones. The stand-in takes its time on purpose, so the steps can be seen.

Wine can't change the desktop folder the way Windows does and shows neither desktop icons nor Desky's right-click menu. So **no picture below the first section shows that switching, restoring icons or that menu works on Windows.** "Google Drive" here is a prepared drive with that label. No sync app was running.

All screenshots except the contrast theme also exist in dark mode: add `-dark` to the file name.

## On real Windows

Windows Server 2025 (build 26100) with its own Explorer, on a virtual machine of GitHub Actions, at 100 % scaling. A script pressed the mouse buttons and keys. The folders are plain local ones, with no sync app. The other menu entries belong to programs that are installed there. What was and wasn't checked is listed in [Testing](TESTING.md#what-is-verified).

| | |
| --- | --- |
| **Switching to a desktop with larger icons and back.** About 40 pictures per second, original timing. In one picture the icon images are still blank, because Explorer loads them after showing the icons | ![Switching](recordings/0-switching-windows-server.gif) |
| **The window** | ![Window](screenshots/windows-server/1-window.jpg) |

| Local desktop in use | Universal desktop in use |
| --- | --- |
| ![Right-click menu with Local Desktop checked](screenshots/windows-server/2-menu-local.jpg) | ![Right-click menu with Universal Desktop checked](screenshots/windows-server/3-menu-universal.jpg) |

| **Desktop** in File Explorer | |
| --- | --- |
| ![Menu of Desktop in the navigation pane](screenshots/windows-server/4-menu-file-explorer.jpg) | |

| Two icons moved with the mouse | Icons enlarged with Ctrl + mouse wheel |
| --- | --- |
| ![Local desktop](screenshots/windows-server/5-local-icons.jpg) | ![Universal desktop](screenshots/windows-server/6-universal-icons.jpg) |

## Recordings

| | |
| --- | --- |
| **Setup.** Real | ![Setup](recordings/1-setup.gif) |
| **Pages and settings.** Real | ![Pages and settings](recordings/2-navigation.gif) |
| **Adding and editing a desktop.** Real | ![Adding and editing](recordings/3-add-and-edit.gif) |
| **Switching: it works, it goes back, icons can't be saved.** Simulated Windows | ![Switching](recordings/4-switching-simulated.gif) |
| **Toggles, buttons and light under the pointer.** Real | ![Controls](recordings/5-controls.gif) |
| **Dialogs.** Real | ![Dialogs](recordings/6-dialogs.gif) |
| **Checking, downloading, a rejected download, updating.** Test server | ![Updates](recordings/7-update.gif) |
| **Light and dark.** Real | ![Light and dark](recordings/8-themes.gif) |

## Setup

| | |
| --- | --- |
| ![Welcome](screenshots/01-welcome.png) | ![Which desktops do you want?](screenshots/14-which-desktops.png) |
| ![Universal Desktop, nothing chosen yet](screenshots/02-universal-desktop.png) | ![The current desktop is assigned as Universal](screenshots/03-universal-uses-current-desktop.png) |
| ![So it is taken for Local](screenshots/04-local-current-desktop-taken.png) | ![Google Drive](screenshots/05-universal-google-drive.png) |
| ![OneDrive isn't set up on this PC](screenshots/06-onedrive-not-found.png) | ![Any other folder](screenshots/07-another-folder.png) |
| ![Only local: the second desktop](screenshots/27-only-local-second.png) | ![Only universal: ready](screenshots/28-only-universal.png) |
| ![Local Desktop](screenshots/08-local-desktop.png) | |
| ![A new folder as Local](screenshots/09-local-new-folder.png) | ![The current desktop as Local](screenshots/10-local-uses-current-desktop.png) |
| ![Ways to switch](screenshots/11-switching-options.png) | ![Ready](screenshots/12-ready.png) |

**Real, with prepared folders.** Nothing is chosen for you, and assigning moves and switches nothing.

## Desktops

| | |
| --- | --- |
| ![Right after setup](screenshots/13-first-home.png) | ![Three desktops](screenshots/15-main-window.png) |
| ![Adding a desktop](screenshots/16-add-desktop.png) | ![Editing](screenshots/17-edit-desktop.png) |
| ![Menu of a desktop](screenshots/18-desktop-menu.png) | ![Removing](screenshots/19-remove-desktop.png) |
| ![Maximized](screenshots/24-maximized.png) | ![Smallest width](screenshots/25-narrow.png) |

**Sample data**, except the first, which is **real**. The small screens are drawn from saved icon positions.

![The tray menu](screenshots/26-tray-menu.png)

**Real, sample data.** In Wine's taskbar.

## When something goes wrong

| | |
| --- | --- |
| ![Desky asks before switching without icon positions](screenshots/20-ask-without-icon-positions.png) | ![After Cancel nothing has changed](screenshots/21-switch-canceled.png) |
| ![Switch anyway, then going back](screenshots/22-switch-failed.png) | ![The current folder isn't one of the desktops](screenshots/23-current-folder-not-added.png) |

**Real.** Wine has no icon positions to read, and it refused the new folder, so Desky went back. Last picture: **simulated state**, the folder was changed outside Desky.

## Settings

| | |
| --- | --- |
| ![General](screenshots/30-settings-general.png) | ![Switching](screenshots/31-settings-switching.png) |
| ![Advanced](screenshots/34-settings-advanced.png) | |
| ![Updates, in a build without an update source](screenshots/33-settings-updates.png) | ![Contrast theme, forced in a test build](screenshots/35-contrast-theme.png) |

**Real**, except the contrast theme. Wine has no such setting, so it was forced in a test build with simulated Windows.

## Updates

| | |
| --- | --- |
| ![Before checking](screenshots/40-update-check.png) | ![An update is available](screenshots/41-update-available.png) |
| ![Downloading](screenshots/42-update-downloading.png) | ![The download was changed](screenshots/43-update-tampered.png) |
| ![Signed with another key](screenshots/44-update-foreign-signature.png) | ![No connection](screenshots/45-update-offline.png) |
| ![Updated](screenshots/46-updated.png) | ![Up to date](screenshots/47-up-to-date.png) |

**Test server.** The server really sent a release with a foreign signature, a changed installer, and nothing at all.

## About

| | |
| --- | --- |
| ![About](screenshots/50-about.png) | ![License](screenshots/51-license.png) |
| ![Third-party notices](screenshots/52-third-party-notices.png) | ![Privacy](screenshots/53-privacy.png) |

**Real.**
