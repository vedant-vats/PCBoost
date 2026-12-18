# PCBoost

A free, open-source app for Windows 10 and 11 that frees disk space and sets up Windows for games.

<!-- Screenshots: add the images to docs/ and replace these lines. -->
| Dashboard | Clean |
|---|---|
| _Screenshot: docs/dashboard.png_ | _Screenshot: docs/clean.png_ |

| Boost | History |
|---|---|
| _Screenshot: docs/boost.png_ | _Screenshot: docs/history.png_ |

## What it does

- **Dashboard** shows free space, memory, graphics card temperature and clock (NVIDIA only), and the settings that affect games.
- **Clean** scans first and shows the size of each item. You choose what goes. Emptying the Recycle Bin, Windows
  component cleanup and resetting the shader cache always ask first.
- **Boost** changes the power plan, Game Mode, GPU scheduling and Memory Integrity, and can close background apps you list.
- **History** lists every change. Each settings change has an Undo button.

## Good to know

- Deleted files and closed apps can't be brought back. Undo covers settings only.
- Turning off Memory Integrity can make some games faster, but it makes your PC less secure.
- PCBoost never touches the Prefetch folder, Unreal Engine's DerivedDataCache or Virtual Machine Platform.
- It works offline and sends nothing.

## Install

Download `PCBoost-Setup.exe` from the Releases page and run it. It needs 64-bit Windows 10 version 1809 or later.

The installer isn't code-signed, so Windows may show a SmartScreen warning.

Uninstall it from **Settings > Apps > Installed apps**. Uninstalling doesn't change your settings back, so use
**History > Undo all settings** first if you want that. The history stays in `C:\ProgramData\PCBoost`.

## Build it yourself

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) and
[Inno Setup 6](https://jrsoftware.org/isdl.php) (6.6 or later).

```powershell
dotnet test tests/PCBoost.Tests
dotnet publish src/PCBoost.App -c Release -o publish
ISCC.exe installer\PCBoost.iss
```

The installer is written to `Output\PCBoost-Setup.exe`.

To try the app without changing your PC, make a debug build and run `PCBoost.exe --sandbox C:\some\empty\folder`.

## License

[MIT](LICENSE). The app includes .NET, the Windows App SDK and the Windows Community Toolkit, which have their own licenses.
