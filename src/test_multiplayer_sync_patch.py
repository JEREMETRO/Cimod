from pathlib import Path
import importlib.util
root=Path(__file__).resolve().parents[1]
assert importlib.util.find_spec('multiplayer_sync_patch') is not None, 'multiplayer deferred-deserialization patch is missing'
import multiplayer_sync_patch as sync
import clr
clr.AddReference(str(root/'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
from Mono.Cecil import AssemblyDefinition
from Mono.Cecil.Cil import OpCodes
import hashlib
import multiplayer_sync_blob
assert multiplayer_sync_blob.SOURCE_SHA256=={'MultiplayerSyncRuntime.cs':hashlib.sha256((root/'src/runtime/MultiplayerSyncRuntime.cs').read_bytes()).hexdigest()}, 'rebuild multiplayer runtime after source changes'

def read(path=None):return AssemblyDefinition.ReadAssembly(str(path or root/'data/test_Assembly-CSharp.dll'))
def snapshot(module):
    return {str(m.FullName):sync.method_signature(m) for t in sync.walk(module.Types) for m in t.Methods if m.HasBody}
def native_access(module):
    return {str(t.FullName):(int(t.Attributes),tuple((str(f.FullName),int(f.Attributes)) for f in t.Fields))
            for t in sync.walk(module.Types) if not str(t.FullName).startswith(sync.HELPER)}

a=read()
try:
    before=snapshot(a.MainModule)
    access=native_access(a.MainModule)
    assert sync.inspect(a.MainModule)=={'enabled':False,'version':1}
    sync.set_enabled(a.MainModule,True)
    assert sync.inspect(a.MainModule)=={'enabled':True,'version':1}
    assert native_access(a.MainModule)==access,'installer changed native type or field visibility'
    installed=snapshot(a.MainModule)
    sync.set_enabled(a.MainModule,True)
    assert installed==snapshot(a.MainModule),'repeat install changed IL'
    targets=sync._targets(a.MainModule)
    shutdown=next(i for i in targets['Reset'].Body.Instructions if str(getattr(i.Operand,'FullName',''))=='System.Void GameState::OnShutdownThreads()')
    assert shutdown.Next==sync._blocks(targets['Reset'])[0][0],'reset must follow native worker shutdown to prevent old-context resurrection'
    assert targets['BeginShutdown'].Body.Instructions[0]==sync._blocks(targets['BeginShutdown'])[0][0],'shutdown tombstone must precede all native worker shutdown operations'
    peek=targets['Peek'];items=list(peek.Body.Instructions)
    frame=next(i for i in items if str(i.OpCode)=='stfld' and str(i.Operand.Name)=='m_frameIndex')
    assert str(frame.Next.Operand).startswith(sync.BEGIN),'frame gate must precede native reference payload parsing'
    assert any(str(getattr(i.Operand,'Name',''))=='Peek' for i in sync._blocks(peek)[0])
    lookup=targets['RecordLookup']
    for i in lookup.Body.Instructions:
        if str(i.OpCode)=='ret':assert str(i.Previous.Previous.Operand).startswith(sync.END),'every lookup return must record missing identities'
    out=root/'jobs/test_workspace/multiplayer';out.mkdir(parents=True,exist_ok=True)
    target=out/'Assembly-CSharp.dll';a.Write(str(target))
    b=read(target)
    try:
        assert sync.inspect(b.MainModule)['enabled']
        assert all(str(r.Name)!='MultiplayerSyncTemplate' for r in b.MainModule.AssemblyReferences)
        assert all(int(r.Version.Major)==2 for r in b.MainModule.AssemblyReferences if str(r.Name) in ('mscorlib','System'))
        sync.set_enabled(b.MainModule,False)
        assert before==snapshot(b.MainModule),'serialized uninstall changed original methods'
        assert not any('CIM2Multiplayer' in str(x.FullName) for x in b.MainModule.GetTypeReferences())
    finally:b.Dispose()
    sync.set_enabled(a.MainModule,False)
    assert before==snapshot(a.MainModule),'uninstall changed native IL or access'
    sync.set_enabled(a.MainModule,False)
finally:a.Dispose()
print('multiplayer install/roundtrip/uninstall/native frame gate passed')
from unittest.mock import patch
for label,load in (('f684',sync._legacy_template),('ee-clock',sync._clock_legacy_template)):
    a=read()
    try:
        with patch.object(sync,'_template',side_effect=load):
            sync.set_enabled(a.MainModule,True)
        assert sync.inspect(a.MainModule)['enabled'] and sync.needs_upgrade(a.MainModule),'reviewed legacy sync must remain readable and need upgrade: '+label
        sync.set_enabled(a.MainModule,True)
        assert not sync.needs_upgrade(a.MainModule),'enabled legacy must migrate even without a setting change'
        upgraded=out/('upgraded-'+label+'.dll');a.Write(str(upgraded))
        b=read(upgraded)
        try:
            assert not sync.needs_upgrade(b.MainModule)
            sync.set_enabled(b.MainModule,False)
            assert before==snapshot(b.MainModule),'legacy migration/uninstall must recover exact native methods'
        finally:b.Dispose()
    finally:a.Dispose()
    for mutation in ('body','metadata'):
        a=read()
        try:
            with patch.object(sync,'_template',side_effect=load):sync.set_enabled(a.MainModule,True)
            helper=next(t for t in a.MainModule.Types if str(t.FullName)==sync.HELPER)
            method=next(m for m in helper.Methods if str(m.Name)=='ContinueStep')
            if mutation=='body':method.Body.Instructions[0].OpCode=OpCodes.Nop
            else:method.HasThis=True
            for operation in (sync.inspect,sync.needs_upgrade,lambda module:sync.set_enabled(module,True),lambda module:sync.set_enabled(module,False)):
                try:operation(a.MainModule)
                except RuntimeError:pass
                else:raise AssertionError('tampered legacy sync accepted: '+label+' '+mutation)
        finally:a.Dispose()
    print('strict reviewed legacy migration:',label,flush=True)
print('strict legacy sync migration and tamper rejection passed')
for fault in ('body','metadata'):
    a=read()
    try:
        m=sync._targets(a.MainModule)['Receive']
        if fault=='body':m.Body.Instructions[0].OpCode=OpCodes.Nop
        else:m.HasThis=False
        try:sync.set_enabled(a.MainModule,True)
        except RuntimeError:pass
        else:raise AssertionError('unknown unpatched native '+fault+' accepted')
        assert not any(str(t.FullName)==sync.HELPER for t in a.MainModule.Types),'rejected install added a helper'
    finally:a.Dispose()
for fault in ('native-body','native-shape','helper-body','helper-shape','hook-branch','rpc-attribute','missing-hook','foreign-caller','frame-handler','frame-loop','step-leave'):
    a=read(target)
    try:
        ts=sync._targets(a.MainModule);helper=next(t for t in a.MainModule.Types if str(t.Name)==sync.HELPER)
        if fault=='native-body':list(ts['Receive'].Body.Instructions)[-1].OpCode=OpCodes.Nop
        elif fault=='native-shape':ts['Receive'].HasThis=False
        elif fault=='helper-body':next(m for m in helper.Methods if str(m.Name)=='Pump').Body.Instructions[0].OpCode=OpCodes.Nop
        elif fault=='helper-shape':next(m for m in helper.Methods if str(m.Name)=='Pump').HasThis=True
        elif fault=='hook-branch':
            hook=sync._blocks(ts['Receive'])[0]
            next(i for i in hook if str(i.OpCode)=='brfalse').Operand=list(ts['Receive'].Body.Instructions)[-1]
        elif fault=='rpc-attribute':next(m for t in a.MainModule.Types if str(t.Name)=='GameState' for m in t.Methods if str(m.Name)==sync.RPC).CustomAttributes.Clear()
        elif fault=='missing-hook':ts['Pump'].Body.Instructions.Remove(ts['Pump'].Body.Instructions[0])
        elif fault=='frame-handler':ts['ContinueFrame'].Body.ExceptionHandlers[0].TryStart=sync._items(ts['ContinueFrame'],True)[6]
        elif fault=='frame-loop':
            m=ts['ContinueFrame'];block=sync._blocks(m)[0]
            next(i for i in sync._items(m,True) if i.Operand==block[0]).Operand=sync._items(m,True)[6]
        elif fault=='step-leave':
            block=next(b for b in sync._blocks(ts['BeforeStep']) if str(b[0].Operand).startswith(sync.BEGIN+'ContinueStep:'))
            next(i for i in block if str(i.OpCode)=='leave').Operand=sync._items(ts['BeforeStep'],True)[-3]
        else:
            other=next(m for t in a.MainModule.Types if str(t.Name)=='LocalPlayer' for m in t.Methods if str(m.Name)=='DataAvailable')
            call=next(i for i in ts['Pump'].Body.Instructions if str(i.OpCode)=='call')
            other.Body.Instructions.Insert(0,call)
        try:sync.set_enabled(a.MainModule,False)
        except RuntimeError:pass
        else:raise AssertionError('unknown multiplayer shape accepted: '+fault)
    finally:a.Dispose()
print('multiplayer unknown body, CLR metadata, hook, RPC and foreign caller rejected')


# This isolated executable tests the real serializer and action checks. Only the
# six CODebug void logging overloads and cached Unity singleton getter are
# replaced in diagnostic copies; production hook candidates remain untouched.
import json
import subprocess
from Mono.Cecil.Cil import Instruction
from Mono.Cecil import AssemblyDefinition
scaffold=[]
for mode,input_path in [('baseline',root/'data/test_Assembly-CSharp.dll'),('patched',target)]:
    a=read(input_path)
    try:
        types={str(t.FullName):t for t in sync.walk(a.MainModule.Types)}
        changed=[]
        for m in types['CODebug'].Methods:
            if m.HasBody and str(m.ReturnType)=='System.Void' and str(m.Name) in ('Log','Warn','Error'):
                changed.append(str(m.FullName));m.Body.Instructions.Clear();m.Body.ExceptionHandlers.Clear();m.Body.Variables.Clear();m.Body.Instructions.Add(Instruction.Create(OpCodes.Ret))
        getter=next(m for m in types['SingletonGameObject`1'].Methods if str(m.Name)=='get_instance')
        cached=next(i.Operand for i in reversed(list(getter.Body.Instructions)) if str(i.OpCode)=='ldsfld')
        changed.append(str(getter.FullName));getter.Body.Instructions.Clear();getter.Body.ExceptionHandlers.Clear();getter.Body.Variables.Clear()
        getter.Body.Instructions.Add(Instruction.Create(OpCodes.Ldsfld,cached));getter.Body.Instructions.Add(Instruction.Create(OpCodes.Ret))
        assert len(changed)==7,'diagnostic scaffold unexpectedly changed'
        diagnostic=out/(mode+'.diagnostic.dll');a.Write(str(diagnostic));scaffold.append({'mode':mode,'changed_methods':changed})
    finally:a.Dispose()
(out/'native-scaffold.json').write_text(json.dumps(scaffold,indent=2),encoding='utf-8')
exe=out/'MultiplayerNativeHarness.exe'
subprocess.run(['C:/Windows/Microsoft.NET/Framework/v4.0.30319/csc.exe','/nologo','/platform:x86','/optimize+','/out:'+str(exe),str(root/'src/multiplayer_sync_native_harness.cs')],check=True)
unity='D:/Program Files (x86)/Steam/steamapps/common/Cities in Motion 2/CIM2_Data/Managed/UnityEngine.dll'
for mode in ('baseline','patched'):
    result=subprocess.run([str(exe),unity,str(out/(mode+'.diagnostic.dll')),mode],cwd=out,capture_output=True,timeout=45)
    log=result.stdout.decode('utf-8',errors='replace')+result.stderr.decode('utf-8',errors='replace')
    (out/(mode+'.native-results.txt')).write_text(log,encoding='utf-8');print(log,flush=True)
    assert result.returncode==0,'native multiplayer diagnostic failed: '+mode
