# v1.2.0-preview.1 (prerelease)

- Add separately compiled x86 .NET Framework 4.8 support for the reviewed CircuitMaker 2.3 build, distinct from the existing x64 Altium Designer build.
- Discover standard CircuitMaker / CircuitMaker Extras folders and allow explicit selection of another local installation; refuse unknown executable/SDK hashes or unowned plug-in files.
- Keep CircuitMaker extension installation local to the chosen System folder (two owned files); no registry or shortcuts changed. Keep per-installation discovery state and installer backups.
- Require opt-in and existing normal CircuitMaker project Search Paths availability. Do not enable hidden or disabled features in CircuitMaker.
- Preserve the exact prior published Altium Designer 26 DLL/INS (.NET 8), registration, state and panel behavior. Do not accidentally substitute a .NET 10-only DLL from a newer installation.
- Include the MIT license and installer payload integrity checks.
- Reserve a new, ordinary local CLI report before modifying a CircuitMaker target; refuse existing, redirected or unsupported paths. Recheck that the CAD applications remain closed immediately before live file changes.

CircuitMaker GUI and project-level synchronization require normal signed-in runtime verification. Installer validation does not establish that CircuitMaker exposes Search Paths for every project or configuration.
