"""Reject unknown peer payloads and revalidate mutations after a successful read."""
from multiplayer_combined_harness import root,read,installed,sync,autosave,stage,hashes,OpCodes
import json
out=root/'jobs/multiplayer-combined-negative';out.mkdir(parents=True,exist_ok=True)
before=hashes();a=installed();target=out/'verified.dll'
try:a.Write(str(target))
finally:a.Dispose()
for fault in ('auto-payload','auto-helper','auto-getter','mp-payload','mp-helper','stage-payload','stage-helper','entry-order'):
    a=read(target)
    try:
        module=a.MainModule
        # This first successful read must not leave proof caches for the later
        # call on the very same mutated Cecil objects.
        assert sync.inspect(module)['enabled']
        helpers={str(t.FullName):t for t in module.Types}
        owner=helpers[sync.HELPER];auto=helpers[autosave.HELPER];boarding=helpers[stage.HELPER]
        shutdown=sync._targets(module)['BeginShutdown']
        if fault=='auto-payload':autosave._blocks(shutdown)[0][3].Operand=next(m for m in auto.Methods if str(m.Name)=='Reset')
        elif fault=='auto-helper':next(m for m in auto.Methods if str(m.Name)=='Shutdown').Body.Instructions[0].OpCode=OpCodes.Nop
        elif fault=='auto-getter':next(m for m in auto.Methods if str(m.Name)=='QuickEnabled').Body.Instructions[0].OpCode=OpCodes.Ldc_I4_2
        elif fault=='mp-payload':sync._blocks(shutdown)[0][3].Operand=next(m for m in owner.Methods if str(m.Name)=='Reset')
        elif fault=='mp-helper':next(m for m in owner.Methods if str(m.Name)=='BeginShutdown').Body.Instructions[0].OpCode=OpCodes.Nop
        elif fault=='stage-payload':stage._blocks(sync._targets(module)['Reset'])[0][2].Operand=next(m for m in boarding.Methods if str(m.Name)=='Invalidate')
        elif fault=='stage-helper':next(m for m in boarding.Methods if str(m.Name)=='Reset').Body.Instructions[0].OpCode=OpCodes.Nop
        else:
            block=autosave._blocks(shutdown)[0];anchor=sync._blocks(shutdown)[0][0];il=shutdown.Body.GetILProcessor()
            for i in block:il.Remove(i)
            for i in block:il.InsertBefore(anchor,i)
        for name,check in [('sync',sync.inspect),('auto',autosave.read_autosave),('stage',stage.inspect_stage_transit)]:
            try:check(module)
            except RuntimeError:pass
            else:raise AssertionError(name+' accepted unknown '+fault+' after an earlier successful read')
        try:sync.set_enabled(module,False)
        except RuntimeError:pass
        else:raise AssertionError('unknown '+fault+' was overwritten on disable')
        assert any(str(t.FullName)==sync.HELPER for t in module.Types)
    finally:a.Dispose()
    print('PASS combined unknown shape and per-call cache invalidation',fault,flush=True)
assert hashes()==before,'combined source changed during negative validation'
(out/'source-hashes.json').write_text(json.dumps(before,indent=2),encoding='utf-8')
