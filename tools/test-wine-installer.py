#!/usr/bin/env python3
"""Test the real standalone installer CLI under Wine in a fresh disposable prefix.

Only the pinned executable and seven SDK DLLs are *copied* from a local CircuitMaker
installation into fixture folders. No project, vendor profile, license, or app is
launched. Provide an existing Wine runner with its normal managed runtime installed.
The test prefix and result logs are retained under --work (which must not exist).
"""
import argparse
import hashlib
import json
import os
from pathlib import Path, PureWindowsPath
import shutil
import subprocess
import zipfile

FILES = ("CircuitMaker.exe", "System/Altium.SDK.dll", "System/Altium.SDK.Interfaces.dll",
         "System/Altium.Dxp.Interfaces.dll", "System/Altium.Edp.Interfaces.dll",
         "System/Altium.Edp.Classes.dll", "System/Altium.ActiveBOM.Contracts.dll",
         "System/Altium.BOM.Contracts.dll")
PLUGINS = ("System/SchLibSearchPaths.dll", "System/SchLibSearchPaths.ins")


def hashes(root):
    return {str(p.relative_to(root)): hashlib.sha256(p.read_bytes()).hexdigest()
            for p in root.rglob("*") if p.is_file()}


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--wine", type=Path, required=True)
    parser.add_argument("--installer", type=Path, required=True)
    parser.add_argument("--payload", type=Path, required=True)
    parser.add_argument("--circuitmaker-root", type=Path, required=True)
    parser.add_argument("--work", type=Path, required=True)
    a=parser.parse_args()
    work=a.work.resolve()
    work.mkdir()
    prefix=work/"prefix"
    env=dict(os.environ,WINEPREFIX=str(prefix),WINEDEBUG="-all",WINEDLLOVERRIDES="winemenubuilder.exe=d;mshtml=")
    with (work/"wineboot.log").open("wb") as log:
        subprocess.run([str(a.wine.with_name("wineboot")),"-u"],env=env,stdout=log,stderr=subprocess.STDOUT,check=True)
    drive=prefix/"drive_c"
    fixture=drive/"SchLibReview";fixture.mkdir()
    exe=fixture/"setup.exe";shutil.copyfile(a.installer,exe)
    win=lambda relative:str(PureWindowsPath("C:/SchLibReview")/relative)
    results=[]
    def cmd(label,args,success=True):
        log=work/(label+".log")
        with log.open("wb") as stream:
            rc=subprocess.run([str(a.wine),win("setup.exe"),*args],env=env,
                              stdout=stream,stderr=subprocess.STDOUT).returncode
        assert (rc==0)==success,(label,rc,log.read_text(errors="replace"))
        results.append(label)
        print("PASS",label,flush=True)
    def action(label,operation,relative,success=True):
        cmd(label,["--"+operation+"-circuitmaker",win(relative),win(label+".txt")],success)
    def statefolder(relative):
        ident=hashlib.sha256(win(relative).upper().encode()).hexdigest().upper()
        folders=list((drive/"users").glob("*/AppData/Local/Altium/SchLibSearchPaths-CircuitMaker/"+ident))
        assert len(folders)==1,(relative,folders)
        return folders[0]

    orig=hashes_for_vendor(a.circuitmaker_root)
    names=("Stock/CM2","CircuitMaker-Extras","Unowned/CM2","Tampered/CM2","Rollback/CM2")
    for relative in names:
        folder=fixture/relative
        for name in FILES:
            output=folder/name;output.parent.mkdir(parents=True,exist_ok=True)
            shutil.copyfile(a.circuitmaker_root/name,output)
        (folder/"retained-shortcut.lnk").write_bytes(b"original shortcut")
        (folder/"ExtensionsRegistry.xml").write_text('<Extensions><Item HRID="Existing"/></Extensions>')
    (fixture/"Unowned/CM2/System/SchLibSearchPaths.dll").write_bytes(b"user-managed plugin")
    with (fixture/"Tampered/CM2/System/Altium.SDK.dll").open("ab") as stream:
        stream.write(b"tampered")
    baseline={relative:hashes(fixture/relative) for relative in names}
    with zipfile.ZipFile(a.payload) as z:
        assert set(z.namelist())=={"altium/SchLibSearchPaths.dll","altium/SchLibSearchPaths.ins","altium/Control.ps1",
                                 "altium/README.md","altium/LICENSE","circuitmaker/SchLibSearchPaths.dll","circuitmaker/SchLibSearchPaths.ins"}
        desired={key:hashlib.sha256(z.read("circuitmaker/"+Path(key).name)).hexdigest() for key in PLUGINS}

    cmd("ad-self-test",["--self-test",win("ad-fixture")])
    assert "PASS" in (fixture/"ad-fixture/result.txt").read_text()
    extras="CircuitMaker-Extras";stock="Stock/CM2"
    # Refuse preexisting logs without writing any result or touching the target.
    existing=fixture/"existing-report.txt"
    existing.write_bytes(b"retain existing user file")
    cmd("existing-log-install-refusal",["--install-circuitmaker",win(extras),win(existing.name)],False)
    assert existing.read_bytes()==b"retain existing user file"
    assert hashes(fixture/extras)==baseline[extras]
    for label,path in (
        ("inside-target-log-refusal",win(extras+"/new-report.txt")),
        ("relative-log-refusal","relative.txt"),
        ("device-log-refusal",win("NUL.txt")),
        ("parent-missing-log-refusal",win("not-present/new-report.txt")),
        ("ads-log-refusal",win("existing-report.txt:alternate.log")),
        ("unsupported-extension-refusal",win("new-report.dll")),
        ("network-log-refusal",r"\\invalid-network-share\tmp\report.txt"),
        ("traversal-log-refusal",win("Stock") + r"\..\report.txt")):
        cmd(label,["--install-circuitmaker",win(extras),path],False)
        assert hashes(fixture/extras)==baseline[extras]
        assert existing.read_bytes()==b"retain existing user file"
    # An existing link must never be reopened for writing. Windows reparse
    # paths are additionally rejected by the CLR File.GetAttributes gate.
    (fixture/"existing-link.txt").symlink_to(existing)
    cmd("existing-link-log-refusal",["--install-circuitmaker",win(extras),win("existing-link.txt")],False)
    assert existing.read_bytes()==b"retain existing user file"
    assert hashes(fixture/extras)==baseline[extras]
    plain=fixture/"plain-log-parent";plain.mkdir()
    (fixture/"linked-log-parent").symlink_to(plain,target_is_directory=True)
    cmd("linked-parent-log-refusal",["--install-circuitmaker",win(extras),win("linked-log-parent/new.txt")],False)
    assert not list(plain.iterdir())
    assert hashes(fixture/extras)==baseline[extras]
    action("extras-install","install",extras)
    assert "Installed in the selected CircuitMaker folder only." in (fixture/"extras-install.txt").read_text()
    assert hashes(fixture/extras)==dict(baseline[extras],**desired)
    assert hashes(fixture/stock)==baseline[stock]
    state=statefolder(extras)
    assert not (state/"state.json").exists()
    (state/"state.json").write_text('{"Enabled":false,"OwnedLibraries":[]}')
    saved=(state/"state.json").read_bytes()
    action("extras-reinstall","install",extras)
    assert (state/"state.json").read_bytes()==saved
    assert hashes(fixture/extras)==dict(baseline[extras],**desired)
    assert hashes(fixture/stock)==baseline[stock]
    action("stock-install","install",stock)
    assert statefolder(stock)!=state
    assert hashes(fixture/stock)==dict(baseline[stock],**desired)
    assert hashes(fixture/extras)==dict(baseline[extras],**desired)
    cmd("existing-log-remove-refusal",["--remove-circuitmaker",win(extras),win(existing.name)],False)
    assert existing.read_bytes()==b"retain existing user file"
    assert hashes(fixture/extras)==dict(baseline[extras],**desired)

    (state/"state.json").write_text(json.dumps({"Enabled":True,"OwnedLibraries":["dummy.SchLib"]}))
    action("owned-uninstall-refusal","remove",extras,False)
    assert hashes(fixture/extras)==dict(baseline[extras],**desired)
    (state/"state.json").write_bytes(saved)

    for relative,label in (("Unowned/CM2","unowned"),("Tampered/CM2","tampered")):
        action(label+"-refusal","install",relative,False)
        assert hashes(fixture/relative)==baseline[relative]
    action("unknown-target-refusal","install","NotInstalled",False)
    (state/"transaction.pending").write_text("synthetic interrupted test")
    action("interrupted-refusal","install",extras,False)
    assert hashes(fixture/extras)==dict(baseline[extras],**desired)
    (state/"transaction.pending").unlink()

    installed=fixture/extras/PLUGINS[0]
    initial=installed.read_bytes()
    installed.write_bytes(initial+b"modified")
    changed=hashes(fixture/extras)
    action("modified-update-refusal","install",extras,False)
    action("modified-remove-refusal","remove",extras,False)
    assert hashes(fixture/extras)==changed
    installed.write_bytes(initial)
    # A blocked documentation write occurs after the pair is staged/applied;
    # verify rollback to stock, no committed marker and no journal.
    rollback="Rollback/CM2"
    ident=hashlib.sha256(win(rollback).upper().encode()).hexdigest().upper()
    state_for_rollback=state.parent/ident
    state_for_rollback.mkdir()
    (state_for_rollback/"README.md").mkdir()
    action("rollback-after-write","install",rollback,False)
    assert hashes(fixture/rollback)==baseline[rollback]
    assert not (state_for_rollback/"transaction.pending").exists()
    assert not (state_for_rollback/"installed.json").exists()

    action("extras-remove","remove",extras)
    assert hashes(fixture/extras)==baseline[extras]
    assert hashes(fixture/stock)==dict(baseline[stock],**desired)
    action("extras-remove-idempotent","remove",extras)
    action("stock-remove","remove",stock)
    assert hashes(fixture/stock)==baseline[stock]
    assert "Removed this CircuitMaker add-on" in (fixture/"stock-remove.txt").read_text()
    assert hashes_for_vendor(a.circuitmaker_root)==orig
    (work/"result.txt").write_text("\n".join(["PASS: "+r for r in results]+["PASS: exact file preservation, independent stock/Extras paths and state, rollback, local vendor fixture never modified"]))
    print((work/"result.txt").read_text())


def hashes_for_vendor(root):
    return {name:hashlib.sha256((root/name).read_bytes()).hexdigest() for name in FILES}


if __name__=="__main__":
    main()
