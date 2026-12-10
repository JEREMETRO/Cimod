"""The installed delegates must retain CLR runtime implementation metadata."""
from pathlib import Path
from unittest.mock import patch
import base64,clr,sys
ROOT=Path(__file__).resolve().parents[1]
clr.AddReference(str(ROOT/'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
from Mono.Cecil import AssemblyDefinition
import arrival_patch as arrival
from transit_install import install_transit_guards
template=Path(sys.argv[1]) if len(sys.argv)>1 else ROOT/'jobs/runtime-build/ArrivalTemplate.dll'
assembly=AssemblyDefinition.ReadAssembly(str(ROOT/'data/test_Assembly-CSharp.dll'))
try:
 with patch.object(arrival,'BLOB',base64.b64encode(template.read_bytes()).decode()):
  install_transit_guards(assembly.MainModule,2,False,180,30)
 owner=assembly.MainModule.GetType('CIM2ArrivalMargin')
 delegates=[t for t in owner.NestedTypes if t.BaseType is not None and str(t.BaseType.FullName)=='System.MulticastDelegate']
 assert len(delegates)>=3, 'Directional bridge delegates absent'
 for delegate in delegates:
  for method in delegate.Methods:
   assert method.IsRuntime and not method.HasBody, 'Lost CLR runtime delegate metadata: '+str(method.FullName)
 rows=arrival._routing_members(assembly.MainModule)
 assert any(key.startswith('type CIM2ArrivalMargin/Bus') for key in rows)
 print('PASS installed CLR delegate metadata and contract coverage')
finally:assembly.Dispose()
