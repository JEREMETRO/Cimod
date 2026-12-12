"""The three native UI reads of the depot's assigned-vehicle count."""
from contextlib import contextmanager


ASSIGNMENT_FIELD = 'System.Int32 DepotData::m_totalVehicles'
DISPLAY_READER = 'System.Int32 CIM2.Bus.BusDualDispatch::DisplayedDepotTotal(DepotData)'
DISPLAY_TARGETS = (('DepotPanel', 'Refresh'), ('InfoTool', 'FormatObjectInfo'),
                   ('DepotObject', 'LateUpdate'))


def display_sites(module, *, installed):
    from Mono.Cecil.Cil import OpCodes

    source = DISPLAY_READER if installed else ASSIGNMENT_FIELD
    opcode = OpCodes.Call if installed else OpCodes.Ldfld
    sites = []
    for owner, name in DISPLAY_TARGETS:
        methods = [m for m in module.GetType(owner).Methods if str(m.Name) == name and m.HasBody]
        if len(methods) != 1:
            raise RuntimeError('Unknown depot vehicle display method: ' + owner)
        reads = [i for i in methods[0].Body.Instructions if str(i.Operand) in (ASSIGNMENT_FIELD, DISPLAY_READER)]
        if len(reads) != 1 or reads[0].OpCode != opcode or str(reads[0].Operand) != source:
            raise RuntimeError('Unknown depot assignment count read: ' + owner)
        sites.append(reads[0])
    return sites


def install(module, reader):
    from Mono.Cecil.Cil import OpCodes

    for instruction in display_sites(module, installed=False):
        instruction.OpCode, instruction.Operand = OpCodes.Call, reader


def restore(module):
    from Mono.Cecil.Cil import OpCodes

    field = next(f for f in module.GetType('DepotData').Fields if str(f) == ASSIGNMENT_FIELD)
    for instruction in display_sites(module, installed=True):
        instruction.OpCode, instruction.Operand = OpCodes.Ldfld, field


def has_reader(module):
    owner = module.GetType('CIM2.Bus.BusDualDispatch')
    return owner is not None and any(str(method) == DISPLAY_READER for method in owner.Methods)


@contextmanager
def native_display(module):
    """Expose only the pre-bus count read to other component inspectors."""
    if not has_reader(module):
        yield
        return
    sites = display_sites(module, installed=True)
    reader = sites[0].Operand
    restore(module)
    try:
        yield
    finally:
        from Mono.Cecil.Cil import OpCodes
        for instruction in sites:
            instruction.OpCode, instruction.Operand = OpCodes.Call, reader
