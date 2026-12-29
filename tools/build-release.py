#!/usr/bin/env python3
"""Build the two extension DLLs and installer with an installed Microsoft Roslyn compiler.
No vendor DLL is copied into the package. The --framework-dir must contain .NET Framework 4.8 reference assemblies.
"""
import argparse
import hashlib
import os
from pathlib import Path
import struct
import subprocess
import zipfile

ROOT = Path(__file__).resolve().parents[1]
NAMES = ("Altium.SDK", "Altium.SDK.Interfaces", "Altium.Dxp.Interfaces", "Altium.Edp.Interfaces", "Altium.Edp.Classes",
         "Altium.ActiveBOM.Contracts", "Altium.BOM.Contracts")


def managed(path):
    with path.open("rb") as f:
        if f.read(2) != b"MZ":
            return False
        f.seek(0x3c)
        offset = struct.unpack("<I", f.read(4))[0]
        f.seek(offset)
        if f.read(4) != b"PE\0\0":
            return False
        f.seek(offset + 24)
        magic = struct.unpack("<H", f.read(2))[0]
        if magic not in (0x10b, 0x20b):
            return False
        f.seek(offset + 24 + (96 if magic == 0x10b else 112) + 14 * 8)
        header=f.read(8)
        return len(header)==8 and all(struct.unpack("<II", header))


def runtime_refs(dirs):
    paths = {}
    for folder in dirs:
        for file in sorted(folder.glob("*.dll")):
            # The CLI header contains RVA (nonzero) and size for managed images.
            if managed(file):
                paths.setdefault(file.name.lower(), file)
    return paths.values()


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--dotnet", type=Path, required=True)
    p.add_argument("--csc", type=Path, required=True)
    p.add_argument("--altium-system", type=Path, help="Required when rebuilding the Altium variant rather than preserving the public release")
    p.add_argument("--circuitmaker-system", type=Path, required=True)
    p.add_argument("--framework-dir", type=Path, required=True)
    p.add_argument("--reuse-altium-release", type=Path,
                   help="Preserve the exact published v1.1.1 Altium DLL and INS (verified against its public SHA-256)")
    p.add_argument("--out", type=Path, default=ROOT / "build")
    args = p.parse_args()
    dest = args.out.resolve()
    dest.mkdir(parents=True, exist_ok=True)
    env = dict(os.environ, DOTNET_CLI_HOME=str(dest / "dotnet-home"), DOTNET_SKIP_FIRST_TIME_EXPERIENCE="1",
               DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_NOLOGO="1")
    src = [ROOT / "SearchPathLibraries.cs", ROOT / "LibraryPanel.cs"]

    def compile(output, arch, refs, sources, *extra):
        output.parent.mkdir(parents=True, exist_ok=True)
        for reference in refs:
            if not reference.is_file():
                raise FileNotFoundError(reference)
        subprocess.run([str(args.dotnet), str(args.csc), "/nologo", "/noconfig", "/nostdlib",
                        "/optimize+", "/deterministic+", "/platform:" + arch, "/out:" + str(output),
                        *extra, *("/r:" + str(f) for f in refs), *(str(f) for f in sources)],
                       check=True, env=env)
        print(output, hashlib.sha256(output.read_bytes()).hexdigest(), flush=True)

    ad = dest / "altium/SchLibSearchPaths.dll"
    cm = dest / "circuitmaker/SchLibSearchPaths.dll"
    ad_ins=ROOT/"SchLibSearchPaths.ins"
    if args.reuse_altium_release:
        # The previous public release targeted .NET 8, while newer AD26
        # installations may use .NET 10. Preserve the already-shipped AD payload
        # verbatim instead of accidentally dropping older AD26 runtimes.
        approved="715a15d5284bd20b4b15ca19c944e790d0b77bf08d7862e110f3de57085e5b2e"
        if hashlib.sha256(args.reuse_altium_release.read_bytes()).hexdigest()!=approved:
            raise ValueError("Prior Altium release installer digest does not match published v1.1.1")
        ad.parent.mkdir(parents=True,exist_ok=True)
        ad_ins=ad.parent/"SchLibSearchPaths.ins"
        with zipfile.ZipFile(args.reuse_altium_release) as prior:
            ad.write_bytes(prior.read("SchLibSearchPaths.dll"))
            ad_ins.write_bytes(prior.read("SchLibSearchPaths.ins"))
        assert hashlib.sha256(ad.read_bytes()).hexdigest()=="ab379eac31ba9c49df4a40c6fc6708fe6e6cac6de4e2c187990c7c08648759d1"
        print("Reused published AD v1.1.1", ad, hashlib.sha256(ad.read_bytes()).hexdigest(),flush=True)
    else:
        if args.altium_system is None: raise ValueError("--altium-system is required when rebuilding the Altium DLL")
        s = args.altium_system
        runtime = s / "DotNet/Runtime/shared"
        ad_refs = list(runtime_refs([max((runtime / name).iterdir(), key=lambda x: tuple(int(i) for i in x.name.split("."))) for name in
                                    ("Microsoft.NETCore.App", "Microsoft.WindowsDesktop.App")]))
        ad_refs.extend(s / (name + ".dll") for name in (*NAMES, "Altium.WorkspaceManager.Core"))
        compile(ad, "x64", ad_refs, src, "/target:library")
    fx_refs = [args.framework_dir / (name + ".dll") for name in
               ("mscorlib", "System", "System.Core", "System.Windows.Forms", "System.Drawing", "System.Web.Extensions")]
    compile(cm, "x86", fx_refs + [args.circuitmaker_system / (name + ".dll") for name in NAMES],
            src, "/target:library", "/langversion:5", "/define:CIRCUITMAKER")
    # Fixed ZIP timestamps, predictable allowlist, and the MIT license in both deliveries.
    payload = dest / "installer/payload.zip"
    payload.parent.mkdir(parents=True, exist_ok=True)
    files = {
        "altium/SchLibSearchPaths.dll": ad,
        "altium/SchLibSearchPaths.ins": ad_ins,
        "altium/Control.ps1": ROOT / "Control.ps1",
        "altium/README.md": ROOT / "README.md",
        "altium/LICENSE": ROOT / "LICENSE",
        "circuitmaker/SchLibSearchPaths.dll": cm,
        "circuitmaker/SchLibSearchPaths.ins": ROOT / "SchLibSearchPaths.ins"
    }
    with zipfile.ZipFile(payload, "w", compression=zipfile.ZIP_DEFLATED) as z:
        for key, file in files.items():
            info=zipfile.ZipInfo(key, date_time=(2026,12,29,0,0,0))
            info.compress_type=zipfile.ZIP_DEFLATED
            z.writestr(info, file.read_bytes())
    digest=hashlib.sha256(payload.read_bytes()).hexdigest().upper()
    manifest=payload.parent / "PayloadManifest.cs"
    manifest.write_text('namespace LibrarySearchPathsSetup { internal static class PayloadManifest { internal const string Sha256="' + digest + '"; } }')
    installer_refs = fx_refs + [args.framework_dir / (name + ".dll") for name in
                               ("System.Xml.Linq", "System.Xml", "System.IO.Compression")]
    compile(dest / "SchLibSearchPaths-Setup-1.2.0-preview.1.exe", "anycpu", installer_refs,
            [ROOT / "installer/Setup.cs", manifest], "/target:winexe", "/resource:" + str(payload)+",payload.zip")


if __name__ == "__main__":
    main()
