# altium-schlib-autosearch

[![Quality Gate](https://sonarcloud.io/api/project_badges/measure?project=lazy-jubei_altium-schlib-autosearch&metric=alert_status)](https://sonarcloud.io/summary/new_code?id=lazy-jubei_altium-schlib-autosearch)

Automatically finds and adds `.SchLib` libraries from folders and subfolders, alongside `.PcbLib` files resolved through Altium’s project search paths.

## Install

1. Close Altium and CircuitMaker and run the installer from [Releases](https://github.com/lazy-jubei/altium-schlib-autosearch/releases/latest).
2. Select the exact Altium Designer 26, CircuitMaker 2.3, or CircuitMaker Extras folder. Use **Browse CM** for custom CircuitMaker folders. No destination is selected automatically.
3. In **Project Options → Search Paths**, add your library folder (for example, `libs\*.*`) and enable **Recursive**.
4. Open **Panels → Library Search Paths** and enable discovery. Libraries appear in the normal **Components** panel and update automatically.

Follows the active project and preserves manually installed libraries. Tested previously with Altium Designer 26.11.1. The v1.2.0 release preserves the exact Altium DLL and INS from the previously published v1.1.1 release, retaining its .NET 8 build compatibility even when current AD26 uses .NET 10.

### CircuitMaker 2.3 / Extras (review candidate)

The installer supplies a separate 32-bit .NET Framework 4.8 DLL and only adds
`SchLibSearchPaths.dll` and `SchLibSearchPaths.ins` to the chosen CircuitMaker
System directory. It refuses unrecognized CircuitMaker executable/SDK hashes
and existing unowned plug-in files. Stock, Extras, and Altium are separate
targets; no vendor executable, shortcut, global file association, or extension
registry is changed for CircuitMaker. Its add-on ownership/backup data is kept
per selected installation under `%LOCALAPPDATA%\Altium\SchLibSearchPaths-CircuitMaker`.
CircuitMaker Extras and stock may still share manufacturer-managed application
settings when installed side by side on Windows. Do not use simultaneous sessions.
Run setup in the intended Wine prefix when on macOS or Linux.

CircuitMaker starts with discovery off. Configure the project's Search Paths
using the application's normal UI, then explicitly enable the add-on in its
panel. It never forces unavailable/disabled Search Paths or changes licensing,
sign-in, or access controls. If your project or build does not expose Search
Paths, the add-on cannot enable it. Full signed-in CircuitMaker GUI and
project-level testing is still pending.

Before uninstalling, disable discovery in that installation's panel to remove
only owned library registrations. Close all Altium/CircuitMaker windows and
select that exact installation's **Remove**. Files altered by another installer
are refused. If a transaction was interrupted, keep the app closed and inspect
the backup location reported in the add-on data directory instead of forcing
the install.

To uninstall, disable discovery in the panel, close Altium, and choose **Remove** in the installer.

## Build

Requires Windows, PowerShell 7, .NET Framework 4.8 and locally installed AD26 and reviewed CircuitMaker 2.3 SDK files:

```powershell
.\Build.ps1 -AltiumSystem 'C:\Program Files\Altium\AD26\System'
.\Build.ps1 -CircuitMaker -AltiumSystem 'C:\Program Files (x86)\Altium\CM2\System'
.\installer\Build-Installer.ps1
```

For a release that preserves the original Altium payload exactly, pass
`--reuse-altium-release /path/to/SchLibSearchPaths-Setup-1.1.1.exe`
to `tools/build-release.py`; this verifies the prior published installer SHA-256
and the Altium DLL SHA-256 before extraction. Rebuilding the Altium variant
instead binds it to the installed AD26 runtime; use corresponding reference
assemblies and test that runtime before distributing a rebuilt variant.

For an offline compiler review on macOS/Linux, `tools/build-release.py --help` uses a local Microsoft .NET SDK Roslyn compiler, separately supplied vendor SDK directories, and .NET Framework 4.8 reference assemblies. Only project-owned files are embedded.
