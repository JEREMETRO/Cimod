"""Build bus timetable helpers only against the original Unity 4.3 CLR2 runtime."""
from pathlib import Path
import os,subprocess,base64,hashlib
from build_provenance import begin, finish
root=Path(__file__).resolve().parents[1]
out, provenance = begin(root, 'bus-runtime')
managed=Path(os.environ.get('CIM2_MANAGED_ROOT','D:/Program Files (x86)/Steam/steamapps/common/Cities in Motion 2/CIM2_Data/Managed'))
sources=sorted(p for p in (root/'src/runtime').glob('Bus*.cs') if p.name!='BusRoutingBridge.cs')
assert any(p.name=='BusDualDispatch.cs' for p in sources),'Core dispatch not ready'
assert any(p.name=='BusGameAdapter.cs' for p in sources),'Game adapter not ready'
dll=out/'BusTemplate.dll'
subprocess.run(['C:/Windows/Microsoft.NET/Framework/v4.0.30319/csc.exe','/nologo','/noconfig','/nostdlib','/langversion:3','/target:library','/optimize+','/out:'+str(dll),*['/r:'+str(managed/(n+'.dll')) for n in ['mscorlib','System','UnityEngine']],'/r:'+str(root/'data/test_Assembly-CSharp.dll'),*map(str,sources)],check=True)
(root/'src/bus_runtime_blob.py').write_text('"""Generated original-runtime bus timetable template."""\nSOURCE_SHA256 = '+repr({p.name:hashlib.sha256(p.read_bytes()).hexdigest() for p in sources})+'\nBLOB = '+repr(base64.b64encode(dll.read_bytes()).decode())+'\n',encoding='utf-8',newline='\n')
print('Bus timetable runtime built from',len(sources),'sources')
finish(out, provenance, [dll, root/'src/bus_runtime_blob.py'])
