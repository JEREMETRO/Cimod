"""Shared isolated real-assembly setup for combined component regression scripts."""
from pathlib import Path
import hashlib
import json
import sys
sys.dont_write_bytecode=True
root=Path(__file__).resolve().parents[1]
import clr
clr.AddReference(str(root/'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
from Mono.Cecil import AssemblyDefinition
from Mono.Cecil.Cil import Instruction,OpCodes
import multiplayer_sync_patch as sync
import autosave_patch as autosave
import autosave_editor
import stage_transit_patch as stage
settings=dict(autosave_editor.DEFAULT_SETTINGS,quicksave_enabled=True,interval_minutes=7)

def read(path=None):return AssemblyDefinition.ReadAssembly(str(path or root/'data/test_Assembly-CSharp.dll'))
def installed():
    assembly=read()
    stage.install_stage_transit(assembly.MainModule)
    autosave.configure_autosave(assembly.MainModule,settings)
    sync.set_enabled(assembly.MainModule,True)
    return assembly

def hashes():
    names=('multiplayer_sync_patch.py','multiplayer_sync_blob.py','autosave_patch.py','autosave_runtime_blob.py','autosave_hook_signatures.py','autosave_legacy_v1.py','stage_transit_patch.py','stage_legacy_reader.py','stage_runtime_blob.py','stage_legacy_blob.py','stage_hook_signatures.py','runtime_import.py')
    return {name:hashlib.sha256((root/'src'/name).read_bytes()).hexdigest() for name in names}

def diagnostic(assembly,path):
    types={str(t.FullName):t for t in sync.walk(assembly.MainModule.Types)};changed=[]
    for m in types['CODebug'].Methods:
        if m.HasBody and str(m.ReturnType)=='System.Void' and str(m.Name) in ('Log','Warn','Error'):
            changed.append(str(m.FullName));m.Body.Instructions.Clear();m.Body.ExceptionHandlers.Clear();m.Body.Variables.Clear();m.Body.Instructions.Add(Instruction.Create(OpCodes.Ret))
    getter=next(m for m in types['SingletonGameObject`1'].Methods if str(m.Name)=='get_instance')
    cached=next(i.Operand for i in reversed(list(getter.Body.Instructions)) if str(i.OpCode)=='ldsfld')
    changed.append(str(getter.FullName));getter.Body.Instructions.Clear();getter.Body.ExceptionHandlers.Clear();getter.Body.Variables.Clear()
    getter.Body.Instructions.Add(Instruction.Create(OpCodes.Ldsfld,cached));getter.Body.Instructions.Add(Instruction.Create(OpCodes.Ret))
    assert len(changed)==7,'combined diagnostic seams changed'
    assembly.Write(str(path))
    path.with_suffix('.scaffold.json').write_text(json.dumps(changed,indent=2),encoding='utf-8')
