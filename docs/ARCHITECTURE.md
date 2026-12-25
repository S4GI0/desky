# Architecture

| Project | Purpose |
| --- | --- |
| `Desky.Core` | All decisions: profiles, switching transaction, recovery, layout planning, validation, storage. Plain .NET, no Windows calls. |
| `Desky.Windows` | Thin adapters for Known Folders, the desktop view, displays, tray, hotkeys, jump lists, provider discovery. |
| `Desky.App` | WPF user interface and composition root (`Services.cs`). |
| `tests/Desky.Core.Tests` | Runs anywhere. Uses real temporary folders and a fake Explorer. |
| `tests/Desky.Windows.Tests` | Runs on Windows. Includes opt-in tests against the real Explorer. |

## How a switch works

`SwitchEngine` runs these steps while holding an exclusive file lock. The main window, the tray, shortcuts, jump lists and the taskbar launcher all use this one path. Saving by hand and reloading use the same lock, so a switch waits up to 5 seconds for it:

1. **Validate** the destination, with a time limit so a dead network drive can't hang the app.
2. **Save the layout** of the current desktop to disk. If this fails, nothing is changed, and the user is asked whether to switch anyway. A command from another process gets "failed" as its answer until then.
3. **Hide the icons** and leave a marker file, then **write the journal** with source, destination and the raw registry value.
4. **Redirect** with `SHSetKnownFolderPath(FOLDERID_Desktop)`. This doesn't move files.
5. **Refresh and wait.** Desky sends `SHChangeNotify`, calls `IShellView::Refresh`, then reads the desktop repeatedly until it shows the destination's files twice in a row. If nothing happens, it refreshes again after 2, 4 and 8 seconds, but not while icons are arriving, because a refresh starts the listing over. It gives up after 12 seconds, or after 30 if Explorer is still changing something or too busy to answer. The log then says what was seen, in numbers only.
6. **Restore the icons**, read every position back, **show the icons**, and delete the marker and the journal.

If step 4 or 5 fails, the source is set again and its icons are restored. If step 6 fails, the switch stands and the user gets a warning, because the desktop itself works.

**After a crash**, a journal exists at the next start. If Windows already uses the destination and it is reachable, Desky completes the switch, since that is the desktop the user has been working on. If Windows uses a third folder that works, someone chose it later and Desky leaves it alone. Otherwise the source is restored, or else the folder from before Desky (`original-desktop.json`), or else the Windows default.

**Folder from before Desky.** It is recorded once, at the first start, as a safety net for repairs and uninstalling. It is not a profile and doesn't appear in the user interface: all profiles are equal, and one is as good to return to as another.

**Uninstalling** calls `Desky.exe --prepare-uninstall`. It finishes an interrupted switch and then leaves the desktop alone if its folder can be opened. Otherwise it switches to the folder from before Desky or the Windows default, because nobody could do so later.

### Hiding the icons

Explorer places icons by itself first and Desky corrects that, which was visible for about a second. So Desky hides the icon list (the `SysListView32` child of the desktop's shell view, found through `IOleWindow::GetWindow`) with `ShowWindow` before the redirect and shows it after the positions were checked. Wallpaper, taskbar and other windows aren't touched. The supported alternative, `FWF_NOICONS`, changes the user's own **Show desktop icons** option and would survive a crash, so it isn't used. If that option is off, Desky hides and shows nothing.

There are several ways back: every way out of a switch shows the icons, after 8 seconds they are shown even if the switch is still running, a small helper process (`Desky.exe --icon-guard`) shows them if Desky ends unexpectedly, and the marker makes a running Desky (every 30 seconds) and the next start do it. **Restore icon positions** shows them in any case.

A call into an Explorer that is stuck can take effect long after Desky has stopped waiting for it. Therefore Desky checks after every hiding whether the icons are still meant to be hidden, and when showing them fails, it also leaves a request in Explorer's own queue. Restarting Explorer creates a new list, which is visible.

**Remaining limit.** Explorer may create or show the list again while it loads the new folder. Desky checks every 60 ms and hides it again, so icons can still flash up briefly. Only code inside Explorer could rule that out.

### View settings of each desktop

Explorer keeps **one** set of view settings for whatever folder the desktop shows, so changing the icon size on one desktop changed it on all. Desky reads the set when it leaves a desktop and applies the saved one after the next desktop has loaded, all through the documented `IFolderView2`:

| Setting | Interface |
| --- | --- |
| View and icon size | `GetViewModeAndIconSize`, `SetViewModeAndIconSize` |
| Sorting, with direction | `GetSortColumns`, `SetSortColumns` |
| Auto arrange, align to grid | `SetCurrentFolderFlags` with `FWF_AUTOARRANGE`, `FWF_SNAPTOGRID` |
| Show desktop icons | the same with `FWF_NOICONS`. Explorer stores the choice by itself |

- **Order:** turn icons on if the last desktop had them off, then size, sorting, arrange and grid, wait until nothing moves, then positions, and turn icons off last if this desktop wants that. A new size or sorting makes Explorer line up all icons, so positions must come after them. With auto arrange on, Explorer decides and Desky doesn't place anything.
- **Two kinds of hiding** are kept apart. During a switch Desky hides the window of the icon list. The user's **Show desktop icons** is a setting and is saved per desktop. A crash undoes the first and never changes the second for good: the journal says which desktop is showing, and its settings are applied at the next start.
- **Where:** in the layout file of the desktop, on this PC only, one per monitor arrangement. On an unknown arrangement the latest one is used. Explorer reports the icon size before scaling, so 48 is medium at any DPI.
- **No saved settings:** a new desktop gets the Windows defaults (medium icons, by name, aligned to the grid, shown). For layouts from before 0.5.0 the size and sorting in use are kept, because all desktops shared them.
- **While auto arrange is on or icons are off,** the settings are saved, but the earlier positions are kept.
- **If applying fails,** the user is told, and what Explorer shows then isn't saved over the good settings.
- Desky writes no registry values of Explorer. **Limits:** Explorer may round a size or ignore a setting that a policy fixes. Desky then goes on with what Explorer made of it and notes it in the log. Grouping isn't offered by the desktop and isn't saved. If more icons exist than fit on the screen, Explorer puts several in one place. With **Align icons to grid** on, Windows 11's Explorer doesn't allow Desky to repeat that, so such icons may end up elsewhere, and Desky says how many. After icons were moved by hand, Explorer reports no sorting at all. Desky then sets sorting by name, which changes nothing visible, so the order of the last desktop doesn't stay.

### Detecting that Explorer is ready

`ReadinessEvaluator` compares the names Explorer shows with the names in the folder. The parent directory reported by shell objects isn't trusted on its own: the shell caches the desktop path per process, so Desky's own view of it may be out of date after a redirect. A name that is only in the new folder is proof enough. If old and new folder contain the same names and the reported path looks old, the result is ambiguous and accepted after 3 seconds.

### Restarting Explorer

This is off by default, because it closes folder windows and interrupts file copies. If the user turns it on and refreshing fails, the Restart Manager closes and restarts the one process that owns the desktop.

## Setup

`SetUpAsync` takes an optional universal folder and any number of local ones. The page offers three combinations: both, only local, only universal. Assigning, switching and syncing are separate: setup saves all profiles or none, creates folders that don't exist yet, and never switches, moves files or changes a sync app. The current desktop folder is offered on each page and given to no desktop by itself. Two folders can't be the same or inside each other.

**Universal** is a role and not a kind of profile: `UniversalProfileId` names at most one desktop, and all others are local. Moving it changes nothing on disk. Desky's own names ("Universal Desktop", "Local Desktop") follow the role, names chosen by the user don't.

## Right-click menu

`ShellMenu` in Core decides what the menu says, and `ShellMenuRegistration` writes it to `HKCU\Software\Classes`: under `DesktopBackground\Shell` for the desktop, and under `Directory\shell` with an `AppliesTo` condition for the one folder that is the desktop, which is what **Desktop** in the navigation pane points to. These are static verbs. The submenu uses an empty `SubCommands` value and a `shell` subkey, because the documented subkey form of `ExtendedSubCommandsKey` stayed empty on real Windows. Explorer reads them when the menu opens and starts `Desky.exe`, so Desky's code never runs inside Explorer and no administrator rights are needed.

- **Dynamic** means that Desky rewrites the entries when a switch ends or desktops are added, renamed, removed or change roles.
- The commands say where to go (`--switch-local`, `--switch-universal`, `--switch <id>`) and not "toggle", so an outdated menu can't lead to the wrong desktop. They go through the same pipe, checks and switch engine as everything else. While a switch is running, a second one is refused.
- `LastLocalProfileId` in the settings remembers the local desktop. If it was removed or became universal, the first local desktop whose folder can be opened is used.
- Without a universal desktop, the action goes back to the local desktop used before and shows its name.
- Static verbs have no real check state. The check mark is the item's icon.
- The uninstaller deletes the entries. Portable copies write them only if the user turns the menu on.

**Windows 11's short menu** shows only commands of apps with package identity that implement `IExplorerCommand` in a DLL loaded by the shell. For Desky that would mean a signed package, a certificate and native code inside a Windows process. It was left out for now: the entries are in the classic menu under **Show more options**. Reconsider it if releases become code-signed.

## Updates

`Updates/UpdateClient.cs` finds and verifies releases, `Updater.cs` decides when, and the installer replaces the files. See [Updates](UPDATES.md).

## Icon layouts

**When.** Positions are read only at a switch or when the user chooses Save, and set only at a switch or when the user chooses Restore. There is no timer, watcher or history. The one background check, every 30 seconds, asks whether the folder of the current desktop still exists and whether icons are still waiting to be shown again.

The desktop view is reached by the documented route `IShellWindows` → `IServiceProvider` → `IShellBrowser` → `IShellView` → `IFolderView2`. Positions are read with `GetItemPosition` and set with `SelectAndPositionItems`.

**Identity.** An item is identified by its kind and parsing name: a file name in the profile folder, a file name on the Public Desktop, or a `::{CLSID}` for virtual items. Display names and list indexes aren't used. If no name matches, the NTFS/ReFS file id is compared, which catches renames. Names come first because some cloud file systems don't keep file ids stable.

**Per display arrangement.** Each profile file holds only the latest layout for each monitor arrangement (geometry and DPI), at most 8. If there is none for the current arrangement, the latest one is converted: each icon keeps its grid cell on the corresponding monitor, and icons that don't fit go to the nearest free cell.

**New files** stay where Explorer put them unless that spot belongs to a remembered icon. **Missing files** are skipped, and the next save forgets them.

**Auto arrange** is respected: nothing is moved, and the last manual layout is kept. **Align to grid** is respected on the first attempt. Explorer refuses to put an icon on an occupied cell, so if icons end up elsewhere, the option is turned off while positioning and turned on again. A marker file makes sure that also happens after a crash.

**Protecting good layouts.** A layout isn't overwritten while icons are hidden, while the folder is unavailable, before Explorer shows the folder's files, or after a restore that failed with an error.

## User interface

- **One window, few levels.** Desktops, Settings and About are three pages behind one floating control. Dialogs are sheets inside the window (`Sheet.cs`). A question that comes from the tray while the window is closed gets a small window of its own.
- **Color has a meaning.** Orange marks only the desktop in use and the progress of a switch. Buttons are neutral, so the Windows accent color never competes with it.
- **The preview is real data.** It draws the saved icon positions. No desktop content is captured.
- **Messages are exact.** "Every icon is in place" appears only after each position was read back. Each error says what happened to the files and what to do next.
- **Theme.** `ThemeManager` follows Windows or the user's choice and hands over to system colors in contrast themes, without glass, light or blur. Text has a contrast of at least 4.5:1, also under the light of the pointer.

### Glass

Everything is WPF and documented Windows APIs. There is no UI library and no browser engine.

| Layer | How | Without it |
| --- | --- | --- |
| Window background | One opaque color. An earlier version let the desktop shine through with Acrylic, which made colors blotchy | – |
| Floating bars and sheets | A live picture of what is behind them inside the window, blurred, and bent near the rim by a small pixel shader (`Lens.hlsl`) | A more opaque fill, if the graphics hardware can't do it |
| Rim, shadow, light under the pointer | Drawn by `Glass.cs` | Always there, except in contrast themes |

`Materials.cs` decides which of them are used and reacts when Windows settings change. Content never relies on them for readability.

### Motion

- `Motion.cs` has one kind of movement: a damped spring that is calculated, not stepped. A new target starts from the current position **and speed**, so every movement can be interrupted.
- Movement connects places: the lens of a tab control flows to the next tab, pages arrive from the side where their tab is, and the active row moves to the desktop that became active.
- **Switching** (`SwitchStage`) shows the desktop you leave, the one you go to, and one segment per real step of `SwitchEngine`. There are no percentages, because nobody knows them. The light on the current segment only says that work is going on. The destination becomes the current desktop only after the engine reported success. Going back, failure and success differ in color, sign and movement. The switch never waits for the picture.
- Nothing moves at rest. The one endless animation runs during a switch, a check or an installation, and stops while the window is minimized or hidden.
- **Reduce motion** in Settings, or animation effects off in Windows, replaces movement with short fades.

## Trade-offs

- **Known Folder API instead of the registry.** The API updates everything Windows expects and respects policies. The raw registry value is recorded for manual recovery only.
- **The desktop is global.** The Known Folder applies to the whole user account, so Desky can't show different folders on different virtual desktops or monitors.
- **`desktop.ini`.** Explorer may create this hidden file in a folder used as a desktop. Desky doesn't.
- **One executable.** The taskbar launcher is `Desky.exe --quick-switch` with its own AppUserModelID. The process hands the command to the running instance and exits.
- **WPF's Fluent theme** (`ThemeMode`) gives a native Windows 11 look and dark mode without a UI library. Microsoft still marks the property as experimental.
- **Explorer calls have a time limit.** They run on a dedicated STA thread that is replaced if Explorer hangs.

## Known limitations

- Conflicts created by a sync app when two computers change the same file are up to that app.
- Programs that read the desktop path once at startup keep using the old folder until they restart.
- Icon size is an Explorer setting shared by all desktops.
