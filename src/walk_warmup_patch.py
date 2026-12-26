"""Gate the native single-player handoff on owner-thread walking preparation."""


def install(module):
    from Mono.Cecil.Cil import Instruction as I, OpCodes as O
    from simulation_optimization import _method, _widen

    timing = module.GetType('CIM2WalkTiming')
    if timing is None:
        raise RuntimeError('缺少加载期步行准备运行时。')
    hooks = [
        ('ObserveWalkLoading', 'System.Void', ['GameState']),
        ('AdvanceBeforeGameStart', 'System.Boolean', ['GameState']),
        ('KeepWalkLoadingScreen', 'System.Boolean', []),
        ('ShowWalkLoadingProgress', 'System.Single', ['UILabel']),
    ]
    observe, advance, keep_screen, show_progress = (_method(timing, name) for name, _, _ in hooks)
    for method, (_, result, parameters) in zip((observe, advance, keep_screen, show_progress), hooks):
        if (not method.IsStatic or str(method.ReturnType.FullName) != result or
                [str(p.ParameterType.FullName) for p in method.Parameters] != parameters):
            raise RuntimeError('加载期步行准备契约不匹配。')

    if not show_progress.IsPublic:
        raise RuntimeError('加载期进度接口必须公开。')

    update = _method(module.GetType('GameState'), 'Update')
    items = list(update.Body.Instructions)
    loading = [i for i in items if i.OpCode == O.Ldfld and
               str(i.Operand) == 'Threading.ActionThread GameState::m_loadingThread' and
               i.Previous.OpCode == O.Ldarg_0 and i.Next.OpCode in (O.Brfalse, O.Brfalse_S) and
               i.Next.Next.OpCode == O.Ret]
    starts = [i for i in items if i.OpCode == O.Call and str(i.Operand) == 'System.Void GameState::StartGame()']
    if len(loading) != 1 or len(starts) != 2 or any(i.Previous.OpCode != O.Ldarg_0 for i in starts):
        raise RuntimeError('无法识别原生加载与开局入口。')
    single = [i for i in items if i.OpCode in (O.Brfalse, O.Brfalse_S) and
              i.Operand in [call.Previous for call in starts] and i.Previous.OpCode == O.Ldsfld and
              str(i.Previous.Operand) == 'System.Boolean SessionData::m_multiPlayer']
    if len(single) != 1 or items.index(loading[0]) >= items.index(single[0]):
        raise RuntimeError('无法识别单人开局分支。')
    observe_at = loading[0].Previous
    start_at = single[0].Operand
    start_index = items.index(start_at)
    for handler in update.Body.ExceptionHandlers:
        for first, last in ((handler.TryStart, handler.TryEnd), (handler.HandlerStart, handler.HandlerEnd),
                            (handler.FilterStart, handler.HandlerStart)):
            if first is not None and items.index(first) <= start_index < (len(items) if last is None else items.index(last)):
                raise RuntimeError('单人开局分支位于异常处理范围内。')

    bar_type = module.GetType('LoadingBar')
    loading_bar = _method(bar_type, 'Update')
    labels = [field for field in bar_type.Fields if str(field.FullName) == 'UILabel LoadingBar::m_label'
              and not field.IsStatic]
    positions = [method for method in bar_type.Methods
                 if str(method.FullName) == 'System.Void LoadingBar::SetPosition(System.Single)'
                 and not method.IsStatic]
    if len(labels) != 1 or len(positions) != 1:
        raise RuntimeError('无法识别原生加载进度控件。')
    bar = list(loading_bar.Body.Instructions)
    states = [i for i in bar if i.OpCode in (O.Beq, O.Beq_S) and i.Previous.OpCode == O.Ldc_I4_S and
              int(i.Previous.Operand) == 19]
    unload = [i for i in bar if i.OpCode == O.Call and str(i.Operand) == 'System.Void LoadingBar::Unload()']
    returns = [i for i in bar if i.OpCode == O.Ret]
    if (len(states) != 1 or len(unload) != 1 or len(returns) != 1 or loading_bar.Body.ExceptionHandlers.Count or
            not bar.index(states[0].Operand) < bar.index(unload[0]) < bar.index(returns[0])):
        raise RuntimeError('无法识别原生加载画面卸载入口。')
    hide_at = states[0].Operand

    il = update.Body.GetILProcessor()
    observe_load = I.Create(O.Ldarg_0)
    for instruction in items:
        if instruction.Operand == observe_at:
            instruction.Operand = observe_load
    il.InsertBefore(observe_at, observe_load)
    il.InsertBefore(observe_at, I.Create(O.Call, observe))

    advance_load = I.Create(O.Ldarg_0)
    single[0].Operand = advance_load
    for instruction in (advance_load, I.Create(O.Call, advance), I.Create(O.Brtrue, start_at), I.Create(O.Ret)):
        il.InsertBefore(start_at, instruction)
    _widen(update)

    il = loading_bar.Body.GetILProcessor()
    hold = I.Create(O.Call, keep_screen)
    states[0].Operand = hold
    for instruction in (
        hold, I.Create(O.Brfalse, hide_at), I.Create(O.Ldarg_0), I.Create(O.Ldarg_0),
        I.Create(O.Ldfld, labels[0]), I.Create(O.Call, show_progress),
        I.Create(O.Call, positions[0]), I.Create(O.Br, returns[0]),
    ):
        il.InsertBefore(hide_at, instruction)
    _widen(loading_bar)
