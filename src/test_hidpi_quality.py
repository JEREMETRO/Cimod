"""Native graphics selection, cameras and simulation stay bytecode-identical."""
from pathlib import Path
import sys
import clr

root=Path(__file__).resolve().parents[1];sys.path.insert(0,str(root/'src'))
clr.AddReference(str(root/'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
from Mono.Cecil import AssemblyDefinition
from autosave_patch import fingerprint,walk,_prime
import hidpi_patch as hp

a=AssemblyDefinition.ReadAssembly(str(root/'data/test_Assembly-CSharp.dll'))
try:
    _prime(a.MainModule)
    protected={}
    for t in walk(a.MainModule.Types):
        for m in t.Methods:
            if not m.HasBody:continue
            name=str(t.Name); method=str(m.Name)
            keep=(name=='SettingsManager' and method!='Awake') or (name=='SettingsDialog' and method not in ('Start','Update','OnDestroy','ApplySettings')) or name in ('GameState','CameraController','SecondaryCamera','DynamicShadowQuality','PathManager') or str(t.FullName).startswith('PathManager/')
            if keep:protected[str(m.FullName)]=fingerprint(m)
    assert protected
    hp.apply(a.MainModule,{'enabled':True})
    methods={str(m.FullName):m for t in walk(a.MainModule.Types) for m in t.Methods if m.HasBody}
    for name,before in protected.items():assert fingerprint(methods[name])==before,name
    writes=[]
    helper=next(t for t in a.MainModule.Types if str(t.Name)==hp.HELPER)
    for m in helper.Methods:
        if not str(m.Name).startswith('FramePacing') or not m.HasBody:continue
        for ins in m.Body.Instructions:
            operand=str(ins.Operand)
            if '::set_' in operand:
                writes.append(operand)
                assert operand in ('System.Void UnityEngine.QualitySettings::set_vSyncCount(System.Int32)',
                                   'System.Void UnityEngine.Application::set_targetFrameRate(System.Int32)'),operand
    assert len(writes)==2,writes
    print('PASS original graphics selector/camera/simulation methods unchanged:',len(protected))
    print('PASS pacing writes only native presentation cadence; no image-quality setters')
finally:a.Dispose()
