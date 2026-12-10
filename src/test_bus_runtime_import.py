"""Exercise imported CLR2 calendar code inside the real game assembly."""
from pathlib import Path
import os,subprocess
ROOT=Path(__file__).resolve().parents[1]
OUT=ROOT/'jobs/test_workspace/bus-runtime-import';OUT.mkdir(parents=True,exist_ok=True)
CSC=Path(os.environ.get('WINDIR','C:/Windows'))/'Microsoft.NET/Framework/v4.0.30319/csc.exe'
MANAGED=Path('D:/Program Files (x86)/Steam/steamapps/common/Cities in Motion 2/CIM2_Data/Managed')
import clr
clr.AddReference(str(ROOT/'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
from Mono.Cecil import AssemblyDefinition
from bus_runtime_import import merge_helpers
subprocess.run([str(CSC),'/nologo','/noconfig','/nostdlib','/target:library','/langversion:3','/out:'+str(OUT/'BusTemplate.dll'),'/r:'+str(MANAGED/'mscorlib.dll'),str(ROOT/'src/runtime/BusServiceCalendar.cs'),str(ROOT/'src/runtime/BusTimetableConversion.cs')],check=True)
a=AssemblyDefinition.ReadAssembly(str(ROOT/'data/test_Assembly-CSharp.dll'));t=AssemblyDefinition.ReadAssembly(str(OUT/'BusTemplate.dll'))
try:
 original_names={str(x.Name) for x in a.MainModule.AssemblyReferences}
 helpers=merge_helpers(a.MainModule,t)
 assert 'CIM2.Bus.Calendar' in helpers
 assert 'CIM2.Bus.TimetableConversion' in helpers
 assert not any(str(x.Name)=='BusTemplate' for x in a.MainModule.AssemblyReferences),'Imported helper must be self-contained'
 a.Write(str(OUT/'Assembly-CSharp.dll'))
finally:a.Dispose();t.Dispose()
source=ROOT/'src/bus_runtime_import_harness.cs'
subprocess.run([str(CSC),'/nologo','/out:'+str(OUT/'ImportHarness.exe'),str(source)],check=True)
subprocess.run([str(OUT/'ImportHarness.exe'),str(OUT/'Assembly-CSharp.dll')],check=True,timeout=30)
print('PASS original-game imported CLR2 calendar and conversion execute without an external template dependency')
