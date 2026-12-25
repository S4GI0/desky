# Testing

```
dotnet test tests/Desky.Core.Tests        # any OS
dotnet test tests/Desky.Windows.Tests     # Windows; doesn't change your desktop
```

The tests in `RealExplorerTests` switch the desktop of the current user for real and put it back afterwards. They are skipped unless you opt in. Use a virtual machine or test account:

```powershell
$env:DESKY_SHELL_TESTS = 1
dotnet test tests/Desky.Windows.Tests --filter "FullyQualifiedName~RealExplorerTests" --logger "console;verbosity=detailed"
```

They need Explorer to be running and **Auto arrange icons** to be off. GitHub Actions runs them too, and shows them as skipped if the runner has no desktop session.

## What is verified

State of version 0.5.0-preview.1. **Windows:** the maintainer used 0.4.0 on one Windows 11 PC and reported that switching and restoring icons worked, with overlapping window buttons, icons that jumped for about a second, and a blotchy see-through background. That was normal use, not the checklist below. Nothing from 0.5.0 has been confirmed there, so the last column says "0.4.0" at most. "Wine" means the published x64 program was run on Wine 10 under Linux. Wine has no Explorer desktop with icons and doesn't provide `SHSetKnownFolderPath`, so **it says nothing about switching or icon positions on Windows**.

| Area | Compiled | Automated tests | Tried on Wine | Tested on Windows |
| --- | --- | --- | --- | --- |
| Switching transaction, rollback, crash recovery, locking | Yes | Yes, with a fake Explorer | Refused redirect, rollback, and recovery from a leftover journal | 0.4.0: switching |
| Changing the desktop folder in Windows | Yes | Test exists, not yet run | Not possible | 0.4.0 |
| Reading and placing real desktop icons | Yes | Test exists, not yet run | Only the connection to an empty view | 0.4.0 |
| Hiding the icons during a switch, and showing them after errors and crashes | Yes | Order, failures and recovery, with a fake Explorer | Only that the helper process starts, repairs the marker and ends | **No** |
| Right-click menu: what it says and where it leads, last local desktop, fallback | Yes | Yes | Registry entries and their commands, in a build with a simulated Explorer | **No** |
| Right-click menu: shown by Explorer, submenu, check mark, folder condition | Yes | Test asks the real shell (`ShellMenuRegistrationTests`), not yet run | Not possible. Wine doesn't support such entries | **No** |
| Window buttons: normal, maximized, restored, at 100, 125, 150 and 200 % | Yes | No | Yes, each one lights up and works by itself | **No** |
| Layout planning and storage | Yes | Yes | Storage only | **No** |
| Profiles, settings, validation, logs, report | Yes | Yes | Yes | **No** |
| File ids, write check, displays | Yes | Yes (`WindowsApiTests`) | Those tests pass | **No** |
| Setup with each combination, main window, dialogs, light and dark mode, smallest window size | Yes | No | Yes | **No** |
| Glass inside the window (blur, bent edge, light), animations, Reduce motion | Yes | No | Yes, drawn by software | **No** |
| Contrast theme | Yes | No | Forced in a test build, because Wine has no such setting | **No** |
| Smoothness, graphics memory and power use | – | – | Says nothing about real graphics hardware | **No** |
| Single instance and command line | Yes | Yes | Yes | **No** |
| Finding sync folders | Yes | Parsers | Google Drive (a drive labeled like it), Dropbox and Nextcloud, with sample folders | **No** |
| Tray icon and tray menu | Yes | No | Yes, in Wine's own taskbar | **No** |
| Global shortcuts | Yes | Registering, conflicts and pausing (`WindowsApiTests`) | Those tests pass; pressing one is not tested | **No** |
| Jump lists, taskbar pinning | Yes | No | No, missing in Wine | **No** |
| Explorer restart, display changes, late drives | Yes | Decision logic only | No | **No** |
| Assigning folders during setup, including one that is taken already; moving the universal role | Yes | Yes | Yes | **No** |
| Asking before a switch when icon positions can't be saved | Yes | Yes | Yes. Wine never offers icon positions, so it always asks | **No** |
| Update: signature, versions, download, wrong or damaged files | Yes | Yes | Yes, see below | **No** |
| Update: installing, going back after a failure, continuing after an interruption | Yes | No | Yes, see below | **No** |
| Installer: install, update while running, uninstall while running | Yes, with Inno Setup 6.4.3 | No | Yes, with a copy of the script that names the install folder directly, because Wine doesn't know `{autopf}` for one user | **No** |
| GitHub workflows | Never run | No | No | **No** |
| ARM64 build | Yes | No | No | **No** |

### The update workflow on Wine

Two versions were built with a key made for the test and a local server in place of GitHub (see [Updates](UPDATES.md#testing-the-workflow)). The real program updated itself with the real installer (built from the modified script mentioned above). Nothing was tried with GitHub itself.

| Case | Result |
| --- | --- |
| Update from one version to the next | New version runs and says so. Settings, icon layouts and desktop files had the same checksums as before |
| Release signed with another key | Rejected before release notes or installer were used |
| One byte of the installer changed | Rejected, file deleted |
| Connection lost during the download, or download canceled | Nothing left behind, version unchanged |
| No connection | Message, everything else works |
| Installer fails half way | Previous files back, previous version starts and says that the update failed |
| Installer killed while replacing files, `Desky.exe` damaged | The command stored for the next sign-in completed the update. Wine doesn't run such commands at sign-in, so it was started by hand |
| Older installer over a newer version | Refused |
| A switch still waits for an answer when the download is complete | The installer started only after that |
| Checking automatically | Off: no request. On: found the update about two minutes after starting |

The program ended unexpectedly three times during this run. The output captured for one of them shows an error of Wine's display driver (X11 `RenderCreatePicture: BadMatch`), not of Desky. Watch for crashes on Windows anyway.

In Wine on a 4-core virtual machine, Desky used no measurable CPU time while its window was open and nothing happened, or while it was minimized. Measure both, and memory use, on Windows.

Please update this table when you complete a run on Windows.

## Manual checklist

Use a test account or virtual machine first. Note your Windows version, monitors and scaling with the results.

**Setup.** Put about 20 files, folders and shortcuts on the desktop, and arrange some of them away from the left edge. Turn off **Auto arrange icons**.

### Switching

- [ ] First launch shows the setup. Try all three combinations. Each page offers the current desktop, and none uses it by itself.
- [ ] Assign the current desktop as Universal. The Local page says that it is taken and leads back. Undo it and assign it as Local instead.
- [ ] Make another desktop the Universal Desktop and back, from its menu and in **Edit**. The cloud moves, no file does, and Windows shows the same desktop.
- [ ] Finish setup once with the current desktop assigned and once with two new folders. Windows still shows the same desktop, and no file has moved.
- [ ] Add a second desktop with a few files and switch. The real desktop shows them within a few seconds, without Explorer restarting.
- [ ] Creating, renaming, moving, deleting and opening items on the new desktop works, and changes appear in the folder.
- [ ] A file saved to "Desktop" in Notepad lands in the active folder.
- [ ] Switch back. All original files are there and unchanged.
- [ ] Switch to an empty folder and back, and between two folders with identical file names.
- [ ] Hold the shortcut or click quickly: only one switch runs.
- [ ] Sign out and in: the same desktop is still active.

### Icon positions

- [ ] After switching away and back, every icon is where it was, with **Align icons to grid** on and with it off. The option itself is unchanged.
- [ ] Recycle Bin and Public Desktop shortcuts keep a separate position per desktop.
- [ ] Move an icon and wait a few minutes without switching: the files in `%LOCALAPPDATA%\Desky\layouts` don't change. They change at the next switch, also from the tray, a shortcut, the taskbar button and a jump list.
- [ ] Make the `layouts` folder read-only and switch. Desky asks first. **Cancel** changes nothing, **Switch anyway** switches.
- [ ] Watch closely while switching, also to a desktop with 200 items and to a cloud drive: icons disappear, and come back in their places. Note it if they flash up in between. Wallpaper, taskbar and other windows stay as they are.
- [ ] End `Desky.exe` in Task Manager while the icons are hidden: they are back within a second. End `Desky.exe` and its helper process together: they are back after starting Desky.
- [ ] Restart Explorer while the icons are hidden: they are visible afterwards.
- [ ] Rename an item while its desktop is inactive. It returns to the same spot.
- [ ] Add and delete files while the desktop is inactive. Other icons don't move.
- [ ] With **Auto arrange icons** on, switching works, Desky explains that it doesn't restore positions, and the option stays on. Turn it off, switch away and back: the earlier manual layout returns.
- [ ] With **Show desktop icons** off, switching works, the icons stay hidden, and the layout is intact after turning it on again.
- [ ] Change resolution and scaling, unplug and replug a second monitor. No icon is unreachable, and **Restore icon positions** brings back the layout of the old arrangement.
- [ ] Use a second monitor to the left of or above the primary one, with different scaling.
- [ ] Restart Explorer in Task Manager. The tray icon returns. Desky doesn't move icons by itself. **Restore icon positions** in the tray menu brings back the last saved ones.

### Right-click menu

On Windows 10, and on Windows 11 with **Show more options** (Shift+F10).

- [ ] The desktop background and **Desktop** in File Explorer's navigation pane both show the entries with Desky's icon. Other folders don't. Note where **Desktop** appears in your navigation pane (pinned, or under This PC) and whether both work.
- [ ] One local desktop: only **Switch to …**, no submenu. The text matches the desktop in use after each switch, however it was started.
- [ ] Two or more local desktops: **Choose Desktop** is directly above, opens to the side, lists every desktop with its name, and marks the one in use. Switch from one local desktop to another.
- [ ] Add, rename and remove a desktop, and move the universal role. The menu is right the next time it opens, without restarting Explorer.
- [ ] Universal → Local goes to the local desktop used last, also after signing out and restarting the PC. Remove that desktop: it goes to another one.
- [ ] It works while Desky isn't running, and Desky's window doesn't open.
- [ ] Names with `&`, `@`, quotes and non-Latin letters look right.
- [ ] After uninstalling, the entries are gone, and entries of other programs are still there.

### Failure and recovery

- [ ] Rename the destination folder, then try to switch. Desky refuses and nothing changes.
- [ ] End `Desky.exe` in Task Manager during a switch. After a restart, the desktop is in a working state and Desky says what it did.
- [ ] Use a desktop on a USB drive, unplug the drive, and plug it in again. Desky warns, then reloads the desktop.
- [ ] Sign in with a Google Drive desktop active and **Start with Windows** on. The desktop appears once the drive is mounted.
- [ ] Turn on **Restart Explorer if needed**. Normal switching still doesn't restart Explorer.

### Sync providers

- [ ] For each of Google Drive, OneDrive, Dropbox, Nextcloud and Syncthing that you have: setup finds the folder, and a file created on one PC appears on the desktop of another.
- [ ] Online-only files show their status icon and are not downloaded by switching.
- [ ] With OneDrive desktop backup on, Desky shows a warning. Note what OneDrive does after a switch.

### Taskbar, tray and window

- [ ] Tray: left-click opens the window, right-click shows the menu, the menu closes when you click elsewhere, and the active desktop has an orange dot.
- [ ] Pin **Desky Quick Switch**. One click toggles two desktops without opening a window. Try each option with three desktops.
- [ ] Right-click both taskbar buttons: the jump list contains the desktops and they work.
- [ ] A shortcut that another app uses produces a warning. A Ctrl+Alt shortcut that types a character on your keyboard layout (try German or Turkish) does too.
- [ ] While a shortcut field has focus, pressing an existing Desky shortcut enters it and doesn't switch.
- [ ] Close the window for the first time: one notification says that Desky keeps running.
- [ ] Light mode, dark mode, a contrast theme, and 100, 150 and 200 % scaling look right. No text is cut off at the smallest window size.
- [ ] There is exactly one set of window buttons, at 100, 125, 150, 175 and 200 % scaling, normal, maximized and restored, also after moving the window to a monitor with different scaling and after changing the theme. Each button lights up and reacts by itself.
- [ ] The window background has one even color.
- [ ] Menus and tooltips have round corners and a soft shadow, no black edges.
- [ ] Movement is smooth at 60 Hz and above, also on integrated graphics and with the window maximized. In Task Manager, Desky uses no CPU and GPU while nothing happens.
- [ ] Switch, and switch pages or tabs quickly in between: nothing jumps, and the picture never shows a desktop as current before Windows does.
- [ ] **Reduce motion**, and animation effects off in Windows: nothing slides or grows.
- [ ] Starting Desky and opening its window shows no black or white flash, in light and dark mode.
- [ ] Drag the window by its upper edge, double-click there, snap it with Win+arrow keys, and maximize it on each monitor. The taskbar stays visible. On Windows 11, resting on the maximize button shows the snap layouts, and the button still lights up and works.
- [ ] Everything can be reached with the keyboard, and Narrator reads the buttons sensibly.

### Installation

- [ ] The installer runs without an administrator prompt.
- [ ] Uninstall within a few seconds after starting Desky, and again later, while each of your desktops is active: Windows keeps showing that desktop, all folders and files remain, and the startup entry and the right-click menu are gone.
- [ ] Uninstall while the folder of the current desktop is missing: Windows shows the folder from before Desky or the default one.
- [ ] Install a newer version over a running one.
- [ ] The portable version runs from a folder with spaces and non-English characters.
- [ ] On Windows 10 and Windows 11, and on ARM64 if available.

### Updates

Use two test versions as described in [Updates](UPDATES.md#testing-the-workflow), and repeat the first point with a real draft release of a test repository.

- [ ] Install the older version, make desktops, shortcuts and icon layouts, then update. Everything is still there, the taskbar button still works, and no file on any desktop has changed.
- [ ] Start a long switch, for example to a slow drive, while an update downloads. The installer waits.
- [ ] Turn off the PC while files are being replaced. After signing in, Desky is complete and works.
- [ ] Without internet, Desky starts and switches as usual, and checking shows a message.
- [ ] Watch the network with **Check automatically** off: Desky opens no connection.
- [ ] SmartScreen or antivirus software doesn't stop the update. If it does, the old version still works.
- [ ] A portable copy offers the release page instead of installing.
- [ ] An ARM64 PC gets the ARM64 installer.
