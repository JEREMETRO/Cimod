"""Compile our runtime only; contract stubs contain no game implementation."""
from pathlib import Path
import base64, hashlib, os, subprocess
root=Path(__file__).resolve().parents[1]
from build_provenance import begin, finish
out, provenance = begin(root, 'directional-arrival-runtime')
csc=Path(os.environ['WINDIR'])/'Microsoft.NET/Framework/v4.0.30319/csc.exe'
sources=[root/'src/runtime'/name for name in ('Contracts.cs','ArrivalMargin.cs','AsyncTransit.cs','TransitSearch.cs','TransitTiming.cs','TransitTimingShared.cs','BusRoutingBridge.cs','TransitTimedSearch.cs','TransitStationRead.cs','TransitTimetableView.cs','TransitHeuristic.cs','TransitTopology.cs')]
dll=out/'ArrivalTemplate.dll'
managed=Path(os.environ['CIM2_MANAGED_ROOT'])
subprocess.run([str(csc),'/nologo','/noconfig','/nostdlib','/target:library','/optimize+',f'/out:{dll}',
                *['/reference:'+str(managed/(name+'.dll')) for name in ('mscorlib','System')],*[str(p) for p in sources]],check=True)
blob=base64.b64encode(dll.read_bytes()).decode()
hashes={p.name:hashlib.sha256(p.read_bytes()).hexdigest() for p in sources}
# Derive the migration from two independent installations on the game fixture.
# Pin the release by its trusted installed contract; never infer a migration
# from a method name or generate a whitelist from a user's DLL.
import sys
from unittest.mock import patch
sys.path.insert(0,str(root/'src'))
import clr
clr.AddReference(str(root/'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
from Mono.Cecil import AssemblyDefinition
import arrival_patch as arrival
from transit_install import install_transit_guards
from transit_budget import configure_search_strength

def installed_members(template):
    assembly=AssemblyDefinition.ReadAssembly(str(root/'data/test_Assembly-CSharp.dll'))
    try:
        with patch.object(arrival,'BLOB',template):
            install_transit_guards(assembly.MainModule,2,False,180,45)
        configure_search_strength(assembly.MainModule,256)
        return arrival._routing_members(assembly.MainModule)
    finally:assembly.Dispose()

from arrival_legacy_027 import release_blob
old=installed_members(release_blob());new=installed_members(blob)
if arrival._contract_hash(old) not in arrival._RELEASED_ROUTING:
    raise RuntimeError('Unrecognized released Arrival template')
if old.keys()-new.keys():raise RuntimeError('Arrival migration cannot remove a release member')
from arrival_legacy_028 import release_blob as release028,UPGRADE_MEMBERS as delta028
expected028=dict(old)
for key,(previous,current) in delta028.items():
    if expected028.get(key)!=previous:raise RuntimeError('Pinned 0.2.8 predecessor contract mismatch')
    expected028[key]=current
if installed_members(release028())!=expected028:
    raise RuntimeError('Pinned 0.2.8 installed contract does not match its immutable delta')
if expected028.keys()-new.keys():
    raise RuntimeError('Arrival migration cannot remove a verified 0.2.8 member: '+repr(sorted(expected028.keys()-new.keys())))
from arrival_legacy_029 import release_blob as release029, UPGRADE_MEMBERS as delta029
expected029 = dict(old)
for key, (previous, current) in delta029.items():
    if expected029.get(key) != previous:
        raise RuntimeError('Pinned 0.2.9 predecessor contract mismatch')
    expected029[key] = current
if installed_members(release029()) != expected029 or expected029.keys()-new.keys():
    raise RuntimeError('Unexpected 0.2.9 Arrival migration contract')
from arrival_legacy_029 import BOARDING_BODIES
from arrival_legacy_selection import SELECTION_MEMBERS
boarding = dict(expected029, **BOARDING_BODIES)
selection = dict(expected029)
for key, (previous, value) in SELECTION_MEMBERS.items():
    if old.get(key) != previous:raise RuntimeError('Selection predecessor mismatch')
    selection[key] = value
from029 = sorted(key for key in new if expected029.get(key) != new[key])
from_boarding = sorted(key for key in new if boarding.get(key) != new[key])
from_selection = sorted(key for key in new if selection.get(key) != new[key])
from arrival_legacy_032 import BLOB as release032, UPGRADE_MEMBERS as delta032
expected032 = dict(old)
for key, (previous, value) in delta032.items():
    if old.get(key) != previous:raise RuntimeError('Pinned 0.3.2 predecessor mismatch')
    expected032[key] = value
if installed_members(release032) != expected032 or expected032.keys()-new.keys():
    raise RuntimeError('Unexpected 0.3.2 Arrival migration contract')
from032 = sorted(key for key in new if expected032.get(key) != new[key])
delta={key:(old.get(key),value) for key,value in sorted(new.items()) if value!=old.get(key)}
if any(not (key.startswith('method ') or key.startswith(('field ','type ')) and previous is None)
       for key,(previous,_) in delta.items()):
    raise RuntimeError('Arrival migration supports method bodies and verified additions only')
(root/'src/arrival_runtime_blob.py').write_text('"""Generated by tools/build_arrival_runtime.py; only CIM2ArrivalMargin is imported."""\nSOURCE_SHA256 = '+repr(hashes)+'\nUPGRADE_MEMBERS = '+repr(delta)+'\nUPGRADE_FROM_029 = '+repr(tuple(from029))+'\nUPGRADE_FROM_BOARDING = '+repr(tuple(from_boarding))+'\nUPGRADE_FROM_SELECTION = '+repr(tuple(from_selection))+'\nUPGRADE_FROM_032 = '+repr(tuple(from032))+'\nBLOB = '+repr(blob)+'\n',encoding='utf-8')
print('runtime template built')

finish(out, provenance, [dll, root/'src/arrival_runtime_blob.py'])
