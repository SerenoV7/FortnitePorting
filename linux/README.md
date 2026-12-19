# Linux support

Everything needed to run FortnitePorting on Linux lives in this folder. The rest of the
repository stays identical to upstream (`h4lfheart/FortnitePorting`).

```
linux/
  src/       new C# code, compiled into the app (PlatformCompat.cs holds all Linux logic)
  patches/   small edits to existing upstream files, one patch per topic
  apply.sh   applies the patches (idempotent); `apply.sh --revert` removes them
  build.sh   apply.sh + submodules + `dotnet publish -r linux-x64` into linux/out
  doctor.sh  step-by-step check of the Blender add-on (extracted? installed? does it load?)
  appimage/  AppRun, .desktop file and build-appimage.sh (publish folder -> .AppImage)
```

The CI workflow has to live in `.github/workflows/linux-build.yml` because GitHub only reads that path.

## Build

Needs the .NET 10 SDK and a system libvlc (`vlc` / `libvlc-dev`, used by video previews).

```bash
git clone --recursive https://github.com/serenov7/FortnitePorting/
linux/build.sh
linux/out/FortnitePorting
```

## CI

`.github/workflows/linux-build.yml` runs on every push (and manually) and uploads two artifacts:

- `FortnitePorting-linux-x64-<sha>`: `.tar.gz` of the loose executable folder (tar keeps the executable bit)
- `FortnitePorting-AppImage-<sha>`: the `.AppImage` (GitHub's artifact zip drops the executable bit, so `chmod +x` it after downloading)

Add it only to the `linux` branch. The upstream Windows workflows also run on pushes to your fork; disable them in the Actions tab if you don't want them.

Both builds expect a system libvlc and ICU on the host. The AppImage does not bundle them. Running it needs FUSE, or start it with `--appimage-extract-and-run`.

## What the patches do

| Patch | Fixes |
|---|---|
| 0001 | Compiles `linux/src/**` into the FortnitePorting project |
| 0002 | Blender file picker looks for `blender` instead of `blender.exe`; Blender version is read with `blender --version` (FileVersionInfo returns nothing for ELF files); add-on is installed into `~/.config/blender/<ver>/scripts/startup` instead of the Windows layout |
| 0003 | Native programs are launched directly; "show in folder" uses `xdg-open`; URL scheme registered through a `.desktop` file instead of the Windows registry; file dialogs return real local paths; no Windows self-updater check |
| 0005 | Plugin files are extracted even if a Windows-only dependency step fails (the decoders and vgmstream are skipped on Linux), failures are logged, and Windows backslashes in resource names can't end up in file names |
| 0004 | "Is Blender already running" check no longer throws for other users' processes and follows symlinks such as `/usr/bin/blender` |

Every change in an upstream file is guarded by `OperatingSystem.IsWindows()`, so Windows behaviour is unchanged.

## Staying in sync with upstream

Keep `main` as a pure mirror of upstream and do not commit the patched sources. Patches are
applied to the working tree at build time.

```bash
git fetch upstream && git checkout main && git merge --ff-only upstream/main
git submodule update --init --recursive
linux/build.sh
```

The `linux` branch only adds the `linux/` folder, so merging `main` into it never conflicts.

### When a patch no longer applies

`apply.sh` prints which patch failed. Upstream edited one of the lines it touches. Apply the
change by hand, then regenerate that patch:

```bash
git diff -- <files of that patch> > linux/patches/<name>.patch
git checkout -- <those files>
```

## Add-on not working?

```bash
linux/doctor.sh /path/to/blender
```

It checks whether FortnitePorting extracted the add-on, whether the copy into `~/.config/blender/<ver>/scripts/startup` happened, whether Blender's Python has `zstandard` (distro builds of Blender sometimes don't), and whether Blender opens port 40000 with the add-on loaded. FortnitePorting's own log (Info > Open Log) shows `Failed to prepare ...` lines if a setup step threw.

## Not covered yet

- **Audio decoders**: `binkadec.exe`, `radadec.exe`, `vgmstream-cli.exe` are Windows binaries (`DependencyService`). Binka/Rada audio needs Linux builds of those tools or Wine.
- **Audio playback**: music player, sound previews and the TimeWaster game use NAudio `WaveOutEvent`, which is Windows-only.
- **Clipboard images**: `Clowd.Clipboard` is Windows-only.
- **Epic launcher detection** (`InstallationSetupViewModel`) reads a Windows path; set the archive directory by hand.
- Flatpak Blender config path is a best guess; Snap is untested.

## Status

Written against upstream commit 1ff46da. Not yet compiled or run on a Linux machine.
