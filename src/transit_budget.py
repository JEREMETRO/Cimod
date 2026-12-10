"""Persist the user's search budget in the generated game assembly."""

CANDIDATE_PERCENT_DEFAULT = 10


def validate_candidate_percent(value):
    if isinstance(value, str) and value.strip().isascii() and value.strip().isdigit():
        value = int(value.strip())
    if type(value) is not int or not 0 <= value <= 100:
        raise ValueError('随机候选范围必须为0～100的整数百分比')
    return value


def candidate_percent(module):
    """None means no runtime, 20 is the verified historical fixed window."""
    helper = module.GetType('CIM2ArrivalMargin')
    if helper is None:return None
    methods = [m for m in helper.Methods if str(m.Name) == 'RoutingCandidatePercent']
    if not methods:return 20
    if len(methods) != 1:raise RuntimeError('随机候选范围 getter 不唯一')
    method = methods[0]
    if method.HasThis or method.HasParameters or str(method.ReturnType.FullName) != 'System.Int32' or not method.HasBody:
        raise RuntimeError('随机候选范围 getter 结构无效')
    ins = method.Body.Instructions
    if len(ins) != 2 or str(ins[1].OpCode) != 'ret':raise RuntimeError('随机候选范围常量无效')
    opcode = str(ins[0].OpCode)
    if opcode in ('ldc.i4','ldc.i4.s'):value = int(ins[0].Operand)
    elif opcode in tuple('ldc.i4.'+str(i) for i in range(9)):value = int(opcode[-1])
    else:raise RuntimeError('随机候选范围常量无效')
    return validate_candidate_percent(value)


def configure_candidate_percent(module, value=None):
    from Mono.Cecil.Cil import Instruction, OpCodes
    from System import Int32
    helper = module.GetType('CIM2ArrivalMargin')
    method = next((m for m in helper.Methods if str(m.Name) == 'RoutingCandidatePercent'),None) if helper else None
    if method is None:raise RuntimeError('当前算路组件不支持自定义随机候选范围，请升级组件')
    current = candidate_percent(module)
    value = validate_candidate_percent(current if value is None else value)
    method.Body.Instructions.Clear()
    method.Body.Instructions.Add(Instruction.Create(OpCodes.Ldc_I4,Int32(value)))
    method.Body.Instructions.Add(Instruction.Create(OpCodes.Ret))
    return value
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
