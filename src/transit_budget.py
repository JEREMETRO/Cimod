"""Persist the user's search budget in the generated game assembly."""
def validate_search_strength(value):
    value = int(value)
    if not 1 <= value <= 4096:
        raise ValueError('寻路搜索强度必须在 1～4096 之间')
    return value


def configure_search_strength(module, value):
    from Mono.Cecil.Cil import Instruction, OpCodes
    from System import Int32
    value = validate_search_strength(value)
    helper = module.GetType('CIM2ArrivalMargin')
    method = next(m for m in helper.Methods if str(m.Name) == 'SearchLimit')
    method.Body.Instructions.Clear()
    method.Body.Instructions.Add(Instruction.Create(OpCodes.Ldc_I4, Int32(value)))
    method.Body.Instructions.Add(Instruction.Create(OpCodes.Ret))
