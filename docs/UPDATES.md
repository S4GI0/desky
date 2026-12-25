# Updates

Desky can update itself from the official GitHub Releases. There is no other server, account or token.

## For users

- **Settings > Updates > Check now** looks for a new version, shows its number, date and release notes, and offers **Update now**.
- **Check automatically** does the same once a day while Desky runs. It is off until you turn it on. It only tells you about a new version, once per version. Nothing is downloaded or installed until you choose **Update now**.
- **Update now** downloads and verifies the installer, waits for a running switch to finish, installs, and starts Desky again. Your desktops, settings, shortcuts, icon positions and files aren't touched.
- Previews are offered other previews and stable versions. A stable version is offered stable versions only.
- [Privacy](../PRIVACY.md#update-checks) lists every request. Without internet, everything else in Desky works as usual.

### Portable copies

A portable copy can check for updates and show the release notes, but **it can't install them**. Desky can't know which files in that folder belong to it, and an interrupted replacement couldn't be repaired. Instead of **Update now** there is **Open release page**:

1. Download the new `-portable.zip` and compare it with `SHA256SUMS.txt`. Desky's signature check doesn't cover files that you download yourself.
2. Exit Desky from its tray icon.
3. Replace the program files with those in the zip. Settings are in `%LOCALAPPDATA%\Desky` and stay.

## What happens

1. Desky asks GitHub for the latest 20 releases and ignores drafts and versions that aren't newer.
2. For the newest one it downloads `desky-update.json` and its signature. Unless the signature matches the public key inside `Desky.exe`, the release is rejected. The version in the signed file must also be the version of the release, so an old signed file can't be reused.
3. The installer for the same architecture (x64 or ARM64) is downloaded to `%LOCALAPPDATA%\Desky\updates` and compared with the signed size and SHA-256 hash. If it differs, it is deleted. After the check the file stays open and locked, so it can't be exchanged before it starts.
4. When no switch is running, Desky starts the installer. New switches are refused from then on. The installer asks Desky to exit, which again waits for a running switch.
5. The installer keeps a copy of the current program files, replaces them, removes the copy and starts Desky.
6. At its next start, Desky compares its version with the one that should be there and says whether the update worked.

### If something goes wrong

| Problem | Result |
| --- | --- |
| No connection, or the download stops | Nothing was changed. The partial file is deleted. |
| Signature, version, size or hash is wrong | Rejected, with a message. Nothing is started. |
| The installer fails | It puts the previous program files back and starts the previous version, which says that the update didn't work. The verified installer is kept, so another try needs no download. |
| Power loss while files are replaced | Windows starts the installer again at the next sign-in (`RunOnce`). It first puts the previous files back, then installs the update. |
| An older installer is started by hand | It asks first, and refuses when run silently. Previews of the same version count as equal here. |

## Why not a framework

Two mature projects with an MIT license were compared from their source code in December 2026.

| | Velopack 1.2 | NetSparkle 3.1 | Desky |
| --- | --- | --- | --- |
| Authenticity of the update feed | SHA hashes from the same unsigned feed; relies on the server, or on Windows code signing, for which Desky has no certificate | Ed25519 signatures | RSA signature, provided by Windows |
| GitHub Releases | Built in | Needs a separate feed file | Built in |
| Installation | Replaces the installer and moves the program to its own folder layout | Runs your installer from a generated batch file in the temporary folder | Runs the existing installer directly while the file is locked |
| Waiting for a desktop switch, restoring the old version | Not known to it | Not known to it | Part of the design |
| Extra code to ship | 1 library and its updater | 2 libraries | About 400 lines, no library |

Velopack lacks the signed feed that Desky requires. NetSparkle has it, but its download list, installer start and recovery would have to be replaced, which leaves little more than the signature check. .NET already contains that. Desky contains no cryptography of its own.

## For maintainers

### Once, before the first release with updates

1. Create the key pair on a trusted computer, **outside the repository**:

   ```
   dotnet run --project tools/Desky.ReleaseTool -- keygen ../desky-update-key.pem
   ```

2. Add the printed public key as a line in `eng/update-public-key.txt`. It is public and belongs in the repository.
3. In the GitHub repository, create an environment named `release`, require a reviewer for it, and store the content of the `.pem` file there as the secret `DESKY_UPDATE_SIGNING_KEY`.
4. Keep an offline backup of the `.pem` file. **Without the key, installed copies can't be updated anymore.** Anyone who has it can sign updates.

A build without a public key or repository says that it can't check for updates. The Release workflow fills in the repository by itself and fails if a public key is set but the private one is missing. Without a public key it creates a release that can't update itself. Local builds need `-p:DeskyUpdateRepository=owner/name`.

### Each release

The Release workflow builds the packages, signs `desky-update.json` in the `release` environment, checks the result with the public key from the repository and creates a draft. The release notes shown in Desky are the section of that version in `CHANGELOG.md`. Users see the update once a maintainer publishes the draft. Never replace files of a published release: publish a new version instead.

### Replacing the key

Add the new public key as a second line and release a version signed with the **old** key. When users have had time to update, sign with the new key and remove the old line. If the private key was stolen, do this at once and tell users to install the new version by hand from the official page, because the thief can sign updates for old versions.

### Testing the workflow

```
dotnet publish src/Desky.App -c Release -r win-x64 -p:Version=0.5.0-preview.1 -p:DeskyUpdateRepository=desky/desky -p:DeskyUpdateKeyFile=<test key>.pub -p:DeskyUpdateTestServer=http://127.0.0.1:8765 -o publish/win-x64
```

builds a version that uses a local server instead of GitHub. The server must answer `/repos/<owner>/<name>/releases` like GitHub's API and `/<owner>/<name>/releases/download/v<version>/<file>`. Use a key made for the test. Never release such a build. [Testing](TESTING.md) lists what was tried this way.
