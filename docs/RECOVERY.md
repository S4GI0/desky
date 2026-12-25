# Recovery

Desky changes one Windows setting: the location of your desktop folder. Your files are never part of a switch, so every problem below is about *which folder is shown*, not about lost files.

## In Desky

- To go back to another desktop, switch to it. If the folder you want isn't in the list, choose **Add desktop** and select it.
- If Desky or Windows stopped during a switch, start Desky again. It finishes or undoes the switch by itself.
- If icons are scattered, choose **Restore icon positions** in the tray menu. This brings back the positions from the last time you switched away from this desktop.

## The icons stay hidden

Desky hides them for a moment during a switch and shows them again by itself, also after a crash. If they don't come back, choose **Restore icon positions** in the tray menu, or right-click the desktop and choose **View > Show desktop icons** twice, or restart **Windows Explorer** in Task Manager.

## The desktop is empty after signing in

The folder is probably on a drive that isn't connected yet, for example because a sync app is still starting. If Desky is running, it reloads the desktop when the drive appears. Otherwise, press F5 on the desktop once the drive is there.

## After uninstalling

Windows keeps showing the desktop you used last. If its folder couldn't be opened, for example because a drive was missing, the uninstaller switched to the folder from before Desky or to the Windows default. No files are moved or deleted. To change the folder later, use the steps below.

If you deleted a portable copy and the right-click menu still lists Desky, run this in PowerShell:

```powershell
'DesktopBackground', 'Directory' | ForEach-Object { Remove-Item "HKCU:\Software\Classes\$_\shell\Desky.*" -Recurse }
```

## If an update fails

Desky keeps or restores the version you had. See [Updates](UPDATES.md#if-something-goes-wrong). If Desky doesn't start at all, run the latest installer from the official release page. It keeps your settings.

## Without Desky

`%LOCALAPPDATA%\Desky\original-desktop.json` shows the folder Windows used before Desky.

1. In File Explorer, open your user folder (`%USERPROFILE%`).
2. Right-click **Desktop**, then choose **Properties > Location**. If there is no Location tab, use the command below.
3. Enter the folder you want, or choose **Restore Default**, and select **Apply**.
4. **When Windows asks whether to move the files, choose No.**

Or run this in PowerShell, then sign out and in again:

```powershell
$key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders'
Set-ItemProperty $key -Name Desktop -Value '%USERPROFILE%\Desktop' -Type ExpandString
```

Replace the value if your desktop should be somewhere else, for example in OneDrive.
