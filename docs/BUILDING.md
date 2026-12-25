# Building

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (LTS). Any editor works, and nothing paid is required.

```
dotnet build Desky.slnx
dotnet test Desky.slnx
dotnet publish src/Desky.App -c Release -r win-x64 -o publish/win-x64
```

You may build Desky for yourself, but not distribute the result. See the [license](../LICENSE).

Use `win-arm64` for ARM64. A local build can't check for updates unless you follow [Updates](UPDATES.md#for-maintainers). The published folder is self-contained: `Desky.exe` plus the native libraries of WPF. All of them are needed. Publish from a clean checkout or delete `bin`, `obj` and the output folder first: publishing again can leave the native libraries out.

To build the installer, install [Inno Setup 6](https://jrsoftware.org/isinfo.php) and run:

```
ISCC.exe /DVersion=0.5.0-preview.1 /DArch=x64 /DSource=..\publish\win-x64 installer\Desky.iss
```

## Linux and macOS

`dotnet build`, `dotnet publish` and `dotnet test tests/Desky.Core.Tests` work with **Microsoft's** SDK. Source-built SDKs from Linux distributions lack the WPF build tools. The app and `Desky.Windows.Tests` run only on Windows.

## Releasing

Update the version in `Directory.Build.props` and `CHANGELOG.md`, then choose **Actions > Release > Run workflow** on GitHub, or push a tag such as `v0.5.0-preview.1`. The Release workflow builds both architectures, signs the update manifest and creates a **draft** release for a maintainer to review. [Updates](UPDATES.md#for-maintainers) explains the signing key. A version with a hyphen is marked as a pre-release. Don't publish a stable version until the [manual checklist](TESTING.md#manual-checklist) is complete.

## Texts for the repository and stores

Description: *Different devices. Same desktop. Switch your Windows desktop between synced and local folders. Free, source-available, privacy-first.* Don't call Desky "open source".

## Shader

`src/Desky.App/Theme/Shaders/Lens.ps` is the compiled form of `Lens.hlsl` and is checked in, so nobody needs a shader compiler to build Desky. After a change, compile it with the Windows SDK:

```
fxc /T ps_2_0 /E main /O3 /Fo Lens.ps Lens.hlsl
```

## Icon

`src/Desky.App/Assets/Desky.svg` is the source, and `Desky-small.svg` is a simplified drawing for small sizes. `Desky.ico` contains 16, 20, 24, 32, 48, 64 and 256 pixel renderings, and `Desky.png` is the 256 pixel version.
