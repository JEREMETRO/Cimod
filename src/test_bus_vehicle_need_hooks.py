"""Exercise both native estimate entry points, including their different mean units."""
from pathlib import Path
import os
import shutil
import subprocess

ROOT = Path(__file__).resolve().parents[1]


def main():
    from bus_timetable_patch import TARGETS, apply
    expected = {('LinePanel', 'CalculateNeededVehicles', 0),
                ('SelectionPanel', 'CalculateNeededVehicles', 0),
                ('InfoTool', 'GetVehiclesByLine', 5)}
    assert expected.issubset(set(TARGETS)), 'Both native vehicle estimate hooks are missing'
    import clr
    clr.AddReference(str(ROOT / 'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
    from Mono.Cecil import AssemblyDefinition
    out = ROOT / 'jobs/test_workspace/bus-vehicle-need-hooks'
    out.mkdir(parents=True, exist_ok=True)
    assembly = AssemblyDefinition.ReadAssembly(str(ROOT / 'data/test_Assembly-CSharp.dll'))
    try:
        assert apply(assembly.MainModule, True)
        # Offline formatting test: replace only the two Unity/locale-dependent
        # leaf providers. Execute the installed native depot formatter itself.
        from Mono.Cecil.Cil import Instruction as I, OpCodes as O, MethodBody
        line_type=assembly.MainModule.GetType('LineData')
        name=next(m for m in line_type.Methods if str(m.Name)=='GetName')
        name.Body=MethodBody(name)
        name.Body.Instructions.Add(I.Create(O.Ldarg_0))
        name.Body.Instructions.Add(I.Create(O.Ldfld,next(f for f in line_type.Fields if str(f.Name)=='m_name')))
        name.Body.Instructions.Add(I.Create(O.Ret))
        locale=next(m for m in assembly.MainModule.GetType('Locale').Methods
                    if str(m.Name)=='Get' and m.Parameters.Count==1 and str(m.Parameters[0].ParameterType)=='System.String')
        locale.Body=MethodBody(locale)
        locale.Body.Instructions.Add(I.Create(O.Ldstr,'{0}/{1}'))
        locale.Body.Instructions.Add(I.Create(O.Ret))
        assembly.Write(str(out / 'Assembly-CSharp.dll'))
    finally:
        assembly.Dispose()
    managed = Path(os.environ.get('CIM2_ORIGINAL_MANAGED',
        r'D:/Program Files (x86)/Steam/steamapps/common/Cities in Motion 2/CIM2_Data/Managed'))
    for name in ('UnityEngine', 'Assembly-CSharp-firstpass', 'SteamworksManaged', 'Ionic.Zlib'):
        shutil.copy2(managed / (name + '.dll'), out / (name + '.dll'))
    exe = out / 'BusVehicleNeedHooksHarness.exe'
    subprocess.run(['C:/Windows/Microsoft.NET/Framework/v4.0.30319/csc.exe',
        '/nologo', '/noconfig', '/nostdlib', '/langversion:3', '/platform:x86',
        '/out:' + str(exe), '/r:' + str(out / 'Assembly-CSharp.dll'),
        '/r:' + str(managed / 'mscorlib.dll'), '/r:' + str(managed / 'System.dll'),
        '/r:' + str(managed / 'UnityEngine.dll'),
        str(ROOT / 'src/bus_vehicle_need_hooks_harness.cs')], check=True)
    subprocess.run([str(exe)], cwd=out, check=True, timeout=30)


if __name__ == '__main__':
    main()
