# Privacy

Desky has no accounts, telemetry, analytics, advertising, crash uploads or identifiers. It works fully offline. Its only use of the internet is looking for updates, described below. (Named pipes, used between two copies of Desky on the same PC, are restricted to your Windows user.)

## Update checks

Desky contacts GitHub only

- when you choose **Check for updates** or **Update now**, or
- once a day if you turn on **Settings > Updates > Check automatically**. This is **off** until you turn it on.

| Request | When | Purpose |
| --- | --- | --- |
| `api.github.com`, list of Desky releases | Each check | Find newer versions |
| `github.com`, `desky-update.json` and `desky-update.json.sig` | Only if there is a newer version | Release notes and signature |
| `github.com`, installer | Only when you choose **Update now** | The update |

GitHub forwards downloads to its own file servers (`*.githubusercontent.com`). The requests contain the program name `Desky`, and nothing about you, your PC, your desktops or your Desky version: no cookie, token or identifier. As with every website, GitHub sees your IP address and the time. [GitHub's privacy statement](https://docs.github.com/en/site-policy/privacy-policies/github-privacy-statement) applies. The Desky project receives nothing, but GitHub shows it how often each file was downloaded.

## What Desky stores

Everything is in `%LOCALAPPDATA%\Desky`, which does not roam or sync:

| File | Contents |
| --- | --- |
| `settings.json` | Names and folders of your desktops, shortcuts, options, time of the last update check |
| `original-desktop.json` and its backup copy | The desktop folder Windows used before Desky, for repairs only |
| `layouts\*.json` | For each desktop, only the latest arrangement per monitor setup: names of the items on it, their file system ids and positions, and your monitor sizes. No history |
| `updates\` | A downloaded installer and its log until the update is done, and the two version numbers |
| `switch-journal.json`, `icons-hidden.pending` | Only during a switch: the old and new folder, and a mark that icons are hidden, for recovery |
| `logs\desky.log` | Event codes, error numbers and times. No paths, file names or user names. Limited to about 1 MB |

A damaged JSON file is kept next to the original with the extension `.damaged`.

Outside that folder, Desky changes only your desktop folder setting, an optional startup entry (`HKCU\…\Run`), the right-click menu (`HKCU\Software\Classes`, with the names of your desktops and the path of the current one), an optional Start menu shortcut, and the jump lists of its own taskbar buttons.

## What Desky reads

- Icon positions and view settings of the desktop, only at the moment you switch or choose **Restore icon positions**. Desky doesn't watch your desktop in between.
- Whether the folder of the current desktop exists, every 30 seconds, to notice when a sync or USB drive disappears or returns. It doesn't look at the contents.
- The names and attributes of items directly on your desktops. File contents are never read, and online-only files are not downloaded.
- To suggest folders during setup: the folder paths in the local settings of OneDrive, Dropbox, Nextcloud and Syncthing, and the drive label of Google Drive. Some of these files also contain account names or, for Syncthing, an API key. Desky picks out the folder paths only and keeps nothing else.

## Diagnostic report

It is created only when you choose **Settings > Advanced > Save report** and is saved where you choose. It contains versions, options, counts, monitor sizes and the log. Desktop names, paths and file names are left out. Nothing is sent.
