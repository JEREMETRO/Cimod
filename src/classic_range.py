"""Reversible percentage arithmetic for the two 0.2.8 timed-search bounds."""

DEFAULT = 10


def _pattern(name, percent):
    # floor(x*p/100) without overflowing UInt64 even at the score sentinel.
    unsigned = name == 'CandidateBound'
    load = 'ldarg.0' if unsigned else 'ldloc.0'
    div, rem = ('div.un', 'rem.un') if unsigned else ('div', 'rem')
    if percent is None:
        return ['ldc.i4.5', 'conv.i8', div]
    return [100, 'conv.i8', div, percent, 'conv.i8', 'mul',
            load, 100, 'conv.i8', rem, percent, 'conv.i8', 'mul',
            100, 'conv.i8', div, 'add']


def _rewrite(method, percent):
    from Mono.Cecil.Cil import OpCodes
    from System import Int32
    name = str(method.Name)
    load = 'ldarg.0' if name == 'CandidateBound' else 'ldloc.0'
    body = method.Body
    code = list(body.Instructions)
    starts = [i+2 for i in range(len(code)-2)
              if str(code[i].OpCode) == str(code[i+1].OpCode) == load
              and str(code[i+2].OpCode) in ('ldc.i4.5', 'ldc.i4')]
    if len(starts) != 1:
        raise ValueError('无法识别随机候选范围入口')
    start, = starts
    old = None
    if str(code[start].OpCode) == 'ldc.i4':
        old = int(code[start+3].Operand)
        if not 0 <= old <= 100:
            raise ValueError('随机候选范围无效')
    expected = _pattern(name, old)
    block = code[start:start+len(expected)]
    if len(block) != len(expected) or any(
            (str(ins.OpCode) != 'ldc.i4' or int(ins.Operand) != op)
            if type(op) is int else str(ins.OpCode) != op
            for ins, op in zip(block, expected)):
        raise ValueError('随机候选范围计算校验失败')
    if old == percent:
        return old
    if old is not None and percent is not None:
        raise ValueError('重复写入随机候选范围')
    if any(str(i.OpCode.OperandType).endswith('BrTarget') and i.Operand in block for i in code):
        raise ValueError('随机候选范围存在非预期跳转')
    ops = {str(x): x for x in (OpCodes.Ldarg_0, OpCodes.Ldloc_0, OpCodes.Div,
           OpCodes.Div_Un, OpCodes.Rem, OpCodes.Rem_Un, OpCodes.Mul,
           OpCodes.Add, OpCodes.Conv_I8, OpCodes.Ldc_I4_5)}
    il = body.GetILProcessor()
    for op in _pattern(name, percent):
        ins = il.Create(OpCodes.Ldc_I4, Int32(op)) if type(op) is int else il.Create(ops[op])
        il.InsertBefore(block[0], ins)
    for ins in block:
        il.Remove(ins)
    return old


def configure(module, percent=None):
    """Detach before standard validation, or install after the stock editor writes."""
    if percent is not None and (type(percent) is not int or not 0 <= percent <= 100):
        raise ValueError('随机候选范围必须为 0～100 的整数')
    owner = module.GetType('CIM2ArrivalMargin')
    if owner is None:
        return DEFAULT
    methods = [m for m in owner.Methods if str(m.Name) in ('CandidateBound', 'SelectTimed')]
    if not methods:
        return DEFAULT
    if sorted(str(m.Name) for m in methods) != ['CandidateBound', 'SelectTimed']:
        raise ValueError('随机候选范围入口不完整')
    values = {_rewrite(m, percent) for m in methods}
    if len(values) != 1:
        raise ValueError('随机候选范围不一致')
    old, = values
    return 20 if old is None else old
