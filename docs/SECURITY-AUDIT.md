# Security review before the first public release

Version 0.5.0-preview.1, December 2026. Done by the project itself with the help of an AI assistant. **It is not an independent audit, and it doesn't mean that Desky is free of vulnerabilities.**

## Scope and method

Everything in the repository and in the packages: source code, installer, build scripts, workflows, dependencies, documentation and screenshots. How something was checked is part of each result:

| Short | Meaning |
| --- | --- |
| Static | Read the code, or searched it |
| Test | Automated test. The tests of `Desky.Core` ran on Linux, with real temporary folders and a fake Explorer |
| Wine | The compiled x64 program ran on Wine 10 under Linux |
| Windows | Tried on Windows Server 2022 and 2025 with the real Explorer, on virtual machines of GitHub Actions. Not on Windows 10 or 11, see [Testing](TESTING.md#what-is-verified) |

Assumed attackers: someone on the network or in control of the release page, someone who can write to a shared desktop folder, another Windows user on the same PC, and damaged or manipulated data files. Out of scope: programs that already run as the same user. They can change the desktop without Desky.

Severity: **Critical** runs foreign code without any action. **High** lets an outsider run code or lose the user's files. **Medium** weakens a protection. **Low** needs unlikely conditions or has little effect. **Informational** is worth knowing.

## Findings

No Critical or High findings. All findings below are fixed unless they say otherwise.

| # | Severity | Component | Finding | Fix | Checked |
| --- | --- | --- | --- | --- | --- |
| 1 | Medium | Workflows | Actions were referenced by version tags that their owners can move. The release workflow has access to the signing key | Pinned to commits. Dependabot proposes updates | Static |
| 2 | Medium | Workflows | The packaging job installed whatever version of Inno Setup a package source offered | One version, downloaded from its official release and compared with a SHA-256 value in the repository | Static. The hash was computed from that download |
| 3 | Medium | Folder check | A folder that is a link or junction to a protected place, for example the Windows folder, was accepted as a desktop | The real target is checked as well | Test (links), Wine (check for protected folders) |
| 4 | Low | Workflows | The checkout left its access token on disk for later steps, and a release tag was used as a version without a check | Token isn't kept, tag must be a version number | Static |
| 5 | Low | Opening folders | `explorer.exe` was started by name, so Windows searched for it, first next to Desky. A portable copy may be in a folder others can write to | Folders are opened through the Shell API | Static, Wine |
| 6 | Low | Native libraries | System functions were looked up without limiting the search to the system folder | Limited to `System32` for all calls of Desky's own code | Static |
| 7 | Low | Recovery | An unusable but readable journal file blocked repairs, and with them every later switch | Treated as no journal | Test |
| 8 | Low | Icon layouts | A layout file with missing parts caused an error during a switch | Unusable layouts are skipped | Test |
| 9 | Low | Right-click menu (new) | Explorer loads a text from a file if a label starts with `@`. A desktop named like that would have pointed Explorer to a file | Such labels get an invisible character in front. Control characters are removed, `&` is escaped | Test |
| 10 | Low | Start from the desktop (new) | Started from the right-click menu, Desky would have kept the desktop folder as its working folder. A USB drive couldn't have been removed, and libraries might have been searched there | The working folder is set to the system folder first | Static |
| 11 | Low | Update test server | A test build can use a local server. Nothing prevented building the official version that way by mistake | The build stops if that is tried for the official repository or on GitHub Actions | Tried |
| 12 | Low | View settings (new) | A changed layout file could have asked Explorer for an absurd icon size or a very long list of sort columns | Only values that Explorer's own menus can produce are used, otherwise the saved view is ignored | Test |
| 13 | Informational | `.gitignore` | Private keys in common formats weren't excluded | Added | Static |
| 14 | Informational | Packages | Two libraries contained the full path of the folder they were built in, which can include a user name | Release builds no longer contain it | Searched the packages |

### The right-click menu

It got a separate look because it is new and close to Explorer.

- Entries are written to `HKEY_CURRENT_USER` only. No administrator rights, no library loaded by Explorer, no restart of Explorer. *(Static, Test, Wine)*
- A command is the quoted path of `Desky.exe` and one of `--switch-local`, `--switch-universal` or `--switch <id>`. Names and paths of desktops are never part of it, and there is no `%1` for Explorer to fill in. A test uses the name `" --exit & calc %1`. *(Test)*
- The command line is a closed set. Ids must be complete GUIDs in one format, and extra words are refused. An id that doesn't belong to a desktop does nothing. *(Test, Wine)*
- It uses the same pipe, lock and switch engine as the rest. Of two commands at the same moment, one ran and the other was refused. *(Wine, with a simulated Explorer)*
- The condition for the folder entry contains the path of the current desktop in quotation marks. Windows doesn't allow quotation marks in paths, and Desky writes no such entry if it finds one. *(Static)*
- Turning it off removes every key. The uninstaller removes them too and leaves keys of other programs. *(Test, Windows)*
- The first version of the entries passed its tests and didn't appear on real Windows at all. It was corrected, and the submenu, the check mark and the commands were then tried there. *(Windows)*

### View settings of each desktop

- Only the documented interface `IFolderView2`. No registry values of Explorer, no code or memory of another process. *(Static)*
- Hiding icons for a switch and the user's **Show desktop icons** are different things and are never mixed up. Desky was ended at five moments during a switch: the icons were back in under 0.1 seconds, and after the next start the desktop, its settings and positions were right. *(Test, Windows)*
- Stored on this PC only, without names of anything but the icons. There is no background reading. *(Static, Test)*

## Reviewed without a finding

- **Secrets and personal data.** No keys, tokens, passwords, personal paths or names in the source, screenshots or packages. *(Search, and a look at each screenshot)*
- **Files.** Desky never deletes with "and everything in it", never moves or copies desktop files, and creates only empty folders the user asked for. A folder made during a failed setup is removed only if it is empty. *(Static, Test)*
- **Shared folders.** Desky reads names, attributes and file ids of synced items, and never their contents. Nothing in a synced folder can start a command, change a setting or name another folder. Shortcuts and programs in a shared desktop are as dangerous as in any shared folder. *(Static)*
- **Named pipe.** Only the same Windows user, at most 256 bytes, and only the closed set of commands. *(Static, Test)*
- **Updates.** The signature is checked before anything in the manifest is used. Size and hash of the installer are checked, and the file stays locked until it was started. Older versions are refused. The address and key can't be changed by a setting. *(Static, Test, Wine with a local server: foreign signature, changed installer, broken connection)*
- **Signing key.** It isn't in the repository, and no public key is set yet, so this version doesn't update itself. *(Static)*
- **Privileges.** `asInvoker`, installation for one user, registry changes only for that user. *(Static, Wine)*
- **Reading other programs' files.** Settings of sync apps are read defensively, and XML without external entities. *(Static, Test)*
- **Log and diagnostic report.** No paths, file names or names of desktops. *(Test)*
- **Dependencies.** Desky uses only .NET. Test packages have no known vulnerabilities (`dotnet list package --vulnerable`, December 2026). Licenses of .NET, WPF and the parts they contain are included.
- **License statements.** "Source-available" everywhere, no claim to be open source, and the MIT rights of early versions are mentioned.

## Remaining risks

1. **Releases have no Windows code signature.** Nobody can tell from the first download alone who built it. `SHA256SUMS.txt` protects only against damage.
2. **An attacker on the network can hide an update**, but not forge one.
3. **.NET is part of the packages.** Security fixes for .NET reach users only with a new version of Desky.
4. **Whoever holds the update key can publish updates.** Keep it offline or in a protected GitHub environment with a required reviewer.
5. **Icons may stay hidden** if Desky and its helper process are both ended during a switch, until Desky starts again. See [Recovery](RECOVERY.md).
6. **The option to restart Explorer** closes folder windows and hides the taskbar for a moment. It is off by default.
7. **The release workflow has never run**, and updating was tried only on Wine. Windows 10 and 11, ARM64, several monitors and real sync folders weren't part of this review. The [manual checklist](TESTING.md#manual-checklist) lists what to try.
