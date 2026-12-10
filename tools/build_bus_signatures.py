from pathlib import Path
import sys
from build_provenance import begin, finish
root=Path(__file__).resolve().parents[1]
build_dir, provenance = begin(root, 'bus-signatures')
sys.path[:0]=[str(root),str(root/'src')]
import clr
clr.AddReference(str(root/'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
from Mono.Cecil import AssemblyDefinition
from bus_timetable_patch import _targets,_method_contract,_path_method,_path_backup,_install,contracts
assembly=AssemblyDefinition.ReadAssembly(str(root/'data/test_Assembly-CSharp.dll'))
try:
 native={key:_method_contract(method) for key,method in _targets(assembly.MainModule).items()}
 path_native=_method_contract(_path_method(assembly.MainModule))
 helpers=_install(assembly.MainModule)
 owned=tuple(helpers)
 installed=contracts(assembly.MainModule,owned)
 path_installed=_method_contract(_path_method(assembly.MainModule))
 path_backup=_method_contract(_path_backup(assembly.MainModule))
 (root/'src/bus_hook_signatures.py').write_text('"""Generated bus native and helper contracts; review with runtime sources."""\nNATIVE = '+repr(native)+'\nOWNED = '+repr(owned)+'\nINSTALLED = '+repr(installed)+'\nPATH_NATIVE = '+repr(path_native)+'\nPATH_INSTALLED = '+repr(path_installed)+'\nPATH_BACKUP = '+repr(path_backup)+'\n',encoding='utf-8',newline='\n')
 out=build_dir/'Assembly-CSharp.dll';assembly.Write(str(out))
finally:assembly.Dispose()
print('Bus component original, native-spawn, UI, save and removal contracts generated')
finish(build_dir, provenance, [out, root/'src/bus_hook_signatures.py'])
