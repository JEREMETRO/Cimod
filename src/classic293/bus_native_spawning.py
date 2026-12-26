"""Bind directional dispatch to the existing game's road vehicle creation code."""
from Mono.Cecil import MethodDefinition, MethodAttributes, ParameterDefinition, ParameterAttributes
from Mono.Cecil.Cil import Instruction as I, OpCodes as O, MethodBody, VariableDefinition
from System import Int32
from classic293.simulation_optimization_core import clone_method


def _one(methods, name):
    matches = [m for m in methods if str(m.Name) == name]
    if len(matches) != 1:
        raise ValueError(f"Expected exactly one {name}, got {len(matches)}")
    return matches[0]


def _bind(module, bridge, native):
    bridge.Body = MethodBody(bridge)
    il = bridge.Body.GetILProcessor()
    for parameter in bridge.Parameters:
        il.Append(I.Create(O.Ldarg, parameter))
    il.Append(I.Create(O.Call, native))
    il.Append(I.Create(O.Ret))
    bridge.Body.MaxStackSize = bridge.Parameters.Count + 1


def install_native_spawner(module, runtime_type):
    """Add helper methods only. The main installer owns Tick* hooks and undo."""
    owner = module.GetType("LineData")
    original = _one(owner.Methods, "TickVehicleSpawning")
    bridge = _one(runtime_type.Methods, "NativeSpawn")
    lead_bridge = _one(runtime_type.Methods, "NativeLead")
    if any(str(m.Name).startswith("CIM2_Bus") for m in owner.Methods):
        raise ValueError("A directional native helper is already present")
    originals = list(original.Body.Instructions)
    # Restoring a signed timetable backup can leave Cecil instruction offsets
    # stale until the module is written. Recalculate offsets from the opcodes
    # and operands before validating and cloning the native spawning layout.
    offsets = []
    cursor = 0
    for instruction in originals:
        offsets.append(cursor)
        cursor += instruction.GetSize()
    delta = offsets[-1] - 0x789
    normalized = [offset - delta for offset in offsets]
    by_offset = dict(zip(normalized, originals))
    required = {
        0x47F:"m_nextDeparture", 0x485:"m_departureOffset", 0x492:"m_depot",
        0x498:"m_nextSizeClass", 0x49E:"m_nextTrainConfiguration", 0x4A4:"DepartVehicle",
        0x4CC:"m_messageSent", 0x4D8:"m_messageSent", 0x4E3:"m_depot",
        0x52E:"m_depot", 0x707:"InsertVehicle", 0x726:"m_nextDeparture",
        0x74A:"m_nextStopIndex", 0x759:"m_waitingForPath",
        0x765:"m_lastDeparture", 0x76D:"m_nextDeparture", 0x784:"StartPathFind",
    }
    for offset, name in required.items():
        instruction = by_offset.get(offset)
        if instruction is None or str(getattr(instruction.Operand, "Name", "")) != name:
            raise ValueError(f"Unknown native spawn layout at {offset:04x}: expected {name}")
    for offset, opcode in ((0x47E,"ldarg.0"),(0x48B,"ldloc.2"),(0x749,"ldc.i4.1"),
                           (0x758,"ldc.i4.0"),(0x783,"ldc.i4.0"),(0x789,"ret")):
        if str(by_offset[offset].OpCode.Name) != opcode:
            raise ValueError(f"Unknown native opcode at {offset:04x}")
    if original.Body.ExceptionHandlers.Count:
        raise ValueError("Native spawn unexpectedly contains exception handlers")

    native = clone_method(owner, original,"CIM2_BusSpawnNative")
    native.Attributes = MethodAttributes.Assembly | MethodAttributes.HideBySig
    native.ReturnType = module.TypeSystem.Boolean
    for p in list(bridge.Parameters)[1:]:
        native.Parameters.Add(ParameterDefinition(p.Name,p.Attributes,p.ParameterType))
    args = {str(p.Name):p for p in native.Parameters}
    copies = dict(zip(normalized, native.Body.Instructions))
    instructions = native.Body.Instructions
    while instructions[0] != copies[0x47E]:
        instructions.RemoveAt(0)
    def replace(i, code, operand=None):
        i.OpCode=code
        i.Operand=operand
    def field_as_arg(offset, name):
        item=copies[offset]
        if item.Previous.OpCode!=O.Ldarg_0:
            raise ValueError("Expected this before native field read")
        replace(item.Previous,O.Nop)
        replace(item,O.Ldarg,args[name])
    for offset,name in ((0x47F,"departure"),(0x485,"lead"),(0x492,"depot"),
                        (0x498,"size"),(0x49E,"config"),(0x4E3,"depot"),
                        (0x52E,"depot"),(0x726,"departure")):
        field_as_arg(offset,name)
    replace(copies[0x48B],O.Ldarg,args["now"])
    replace(copies[0x4CB],O.Ldarg,args["warned"])
    replace(copies[0x4CC],O.Ldind_I1)
    replace(copies[0x4D6],O.Ldarg,args["warned"])
    replace(copies[0x4D8],O.Stind_I1)
    for offset,name in ((0x749,"next"),(0x758,"start"),(0x783,"start")):
        replace(copies[offset],O.Ldarg,args[name])
    succeeded=VariableDefinition(module.TypeSystem.Boolean)
    native.Body.Variables.Add(succeeded)
    for offset in range(0x75E,0x772):
        if offset in copies:
            replace(copies[offset],O.Nop)
    replace(copies[0x75E],O.Ldc_I4_1)
    replace(copies[0x75F],O.Stloc,succeeded)
    replace(copies[0x789],O.Ldloc,succeeded)
    instructions.Add(I.Create(O.Ret))
    native.Body.InitLocals=True
    _bind(module,bridge,native)

    # Equivalent to TickPaths IL_0162..01a0 and IL_01ea..0204 for a
    # direction's first leg: same road length, stop dwell and clock scaling.
    timing=_one(owner.Methods,"TickPaths")
    refs={str(i.Operand.Name):i.Operand for i in timing.Body.Instructions
          if hasattr(i.Operand,"Name")}
    lead=MethodDefinition("CIM2_BusLeadNative",MethodAttributes.Assembly|MethodAttributes.HideBySig,module.TypeSystem.Int64)
    lead.Parameters.Add(ParameterDefinition("start",getattr(ParameterAttributes,"None"),module.TypeSystem.Int32))
    owner.Methods.Add(lead)
    il=lead.Body.GetILProcessor()
    no_dwell=I.Create(O.Ldc_I4_0)
    total=I.Create(O.Add)
    for item in (
        I.Create(O.Ldarg_0),I.Create(O.Ldfld,refs["m_type"]),I.Create(O.Ldarg_0),
        I.Create(O.Ldarg_1),I.Create(O.Call,refs["CalculateSegmentLength"]),
        I.Create(O.Ldarg_0),I.Create(O.Ldfld,refs["m_stops"]),I.Create(O.Ldarg_1),I.Create(O.Ldc_I4_1),I.Create(O.Add),
        I.Create(O.Ldarg_0),I.Create(O.Ldfld,refs["m_stops"]),I.Create(O.Ldlen),I.Create(O.Conv_I4),I.Create(O.Rem),
        I.Create(O.Ldelem_Ref),I.Create(O.Ldfld,refs["m_stop"]),I.Create(O.Callvirt,refs["CanStopHere"]),
        I.Create(O.Brfalse,no_dwell),I.Create(O.Ldarg_0),I.Create(O.Ldfld,refs["m_type"]),
        I.Create(O.Ldfld,refs["m_stopTime"]),I.Create(O.Ldc_I4,Int32(12)),I.Create(O.Shl),
        I.Create(O.Br,total),no_dwell,total,I.Create(O.Ldc_I4_1),I.Create(O.Ldarg_0),
        I.Create(O.Ldfld,refs["m_gameState"]),I.Create(O.Ldfld,refs["m_frameTimeSpan"]),I.Create(O.Conv_I8),
        I.Create(O.Callvirt,refs["CalculateDuration"]),I.Create(O.Ret)
    ): il.Append(item)
    _bind(module,lead_bridge,lead)
    return [native,lead]


def terminal_anchors(method):
    """Return physically-finished-path branch, original destination and loop tail."""
    ins=list(method.Body.Instructions)
    candidates=[i for i in ins if i.OpCode in (O.Beq,O.Beq_S) and i.Previous is not None
                and i.Previous.OpCode==O.Ldc_I4_M1 and i.Previous.Previous is not None
                and str(getattr(i.Previous.Previous.Operand,"Name",""))=="m_waitingForPath"
                and i.Operand.OpCode==O.Ldarg_0 and str(getattr(i.Operand.Next.Operand,"Name",""))=="m_vehicles"
                and str(getattr(i.Operand.Next.Next.Next.Next.Operand,"Name",""))=="m_nextStopIndex"]
    tails=[i for i in ins if i.OpCode==O.Ldloc_0 and i.Next is not None
           and i.Next.OpCode==O.Ldc_I4_1 and i.Next.Next.OpCode==O.Sub and i.Next.Next.Next.OpCode==O.Stloc_0]
    if len(candidates)!=1 or len(tails)!=1:
        raise ValueError("Unsupported native terminal or running-vehicle loop layout")
    return candidates[0],candidates[0].Operand,tails[0]


def install_depot_transitions(targets, normalize_depot, alight):
    editor = targets['LineTool.LateUpdate']
    temp = next(f for f in editor.DeclaringType.Fields if str(f.FullName) == 'LineData LineTool::m_tempLine')
    current, = [f for f in editor.DeclaringType.Fields if str(f.FullName) == 'LineData LineTool::m_currentLine']
    if str(normalize_depot.FullName) != 'System.Void CIM2.Bus.BusGameAdapter::RestorePreviewMain(LineData,LineData)':
        raise RuntimeError('Unknown preview line repair')
    insertions = [i for i in editor.Body.Instructions if i.OpCode == O.Callvirt and
                 str(i.Operand) == 'System.Void LineData::InsertStop(System.Int32,IStopData)']
    if len(insertions) != 5 or any(str(i.Previous.Operand) != 'IStopData LineTool::m_mouseOverStop'
                                  for i in insertions):
        raise RuntimeError('Native temporary line insertion changed')
    il = editor.Body.GetILProcessor()
    for insertion in insertions:
        cursor = insertion
        for instruction in (I.Create(O.Ldarg_0), I.Create(O.Ldfld, temp),
                            I.Create(O.Ldarg_0), I.Create(O.Ldfld, current), I.Create(O.Call, normalize_depot)):
            il.InsertAfter(cursor, instruction)
            cursor = instruction
    from classic293.bus_native_routing import _widen_branches
    _widen_branches(editor)

    citizen = targets['CitizenData.TickTransport']
    fields = [i for i in citizen.Body.Instructions if i.OpCode == O.Ldfld and
              str(i.Operand) == 'System.Int32 LineData/Vehicle::m_nextStopIndex' and
              i.Next.OpCode == O.Ldc_I4_M1 and i.Next.Next.OpCode == O.Bne_Un]
    if len(fields) != 1:
        raise RuntimeError('Native forced-unload decision changed')
    field = fields[0]
    trip = field.Previous.Operand
    reservation = field.Next.Next.Next.Next.Next
    if (str(trip) != 'LineData/Vehicle CitizenData::m_currentTransport' or
            str(reservation.Operand) != 'System.Int64 LineData/Vehicle::m_nextDeparture' or
            reservation.Next.OpCode != O.Brtrue):
        raise RuntimeError('Native forced-unload path changed')
    il = citizen.Body.GetILProcessor()
    gate = field.Previous.Previous
    entry = I.Create(O.Ldarg_0)
    for branch in list(citizen.Body.Instructions):
        if branch.Operand == gate:
            branch.Operand = entry
    for item in (entry, I.Create(O.Ldfld, trip), I.Create(O.Call, alight),
                 I.Create(O.Brtrue, reservation.Next.Next)):
        il.InsertBefore(gate, item)


def remove_native_spawner(module):
    owner=module.GetType("LineData")
    for method in list(owner.Methods):
        if str(method.Name) in ("CIM2_BusSpawnNative","CIM2_BusLeadNative"):
            owner.Methods.Remove(method)
