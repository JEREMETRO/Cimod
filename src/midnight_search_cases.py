"""Whole native search at midnight, with a branching graph and saved timetables."""
def verify(ns):
    import json,time
    from pathlib import Path
    new,sg,put,connect=[ns[x] for x in ('new','sg','put','connect')]
    flags=ns['flags']; report=[]
    old_time=ns['state'].GetType().GetField('m_simulationTime',flags).GetValue(ns['state'])
    def execute(start,end,nodes):
        task=new(ns['act']);put(task,'m_startSegments',ns['entries']([start]));put(task,'m_endSegments',ns['entries']([end]))
        layer=new(ns['layer']);put(layer,'m_priorityBuffer',ns['arr'](sg,[None]*1024))
        before=time.perf_counter()
        ns['act'].GetMethod('Execute',flags).Invoke(task,[layer])
        elapsed=time.perf_counter()-before
        assert elapsed<2.0, ('midnight search exceeded two seconds',elapsed)
        result=ns['act'].GetField('m_result',flags).GetValue(task)
        for name in ('m_startSegments','m_endSegments'):
            assert ns['act'].GetField(name,flags).GetValue(task) is None
        assert ns['act'].BaseType.GetField('m_ready',flags).GetValue(task)
        for node in nodes:
            for name in ('m_tempPathNext','m_tempBufferNext'):
                assert sg.GetField(name,flags).GetValue(node) is None
        return result,elapsed
    try:
        for kind in ('last-service','continuous-24h','unprepared-offset'):
            start=new(sg);nodes=[start];previous=[start]
            for _ in range(16):
                current=[new(sg),new(sg)]
                for node in current:connect(node,*previous)
                nodes.extend(current);previous=current
            departures=[9] if kind=='last-service' else list(range(0,1440,10))
            route=ns['line'](127,departures,[0,0,0] if kind=='unprepared-offset' else [0,0])
            end=ns['transport'](route,2 if kind=='unprepared-offset' else 0);nodes.append(end);connect(end,*previous)
            for hour,minute in ((23,59),(0,0),(0,1)):
                put(ns['state'],'m_simulationTime',ns['DateTime'](2013,5,8 if hour else 9,hour,minute,0))
                result,elapsed=execute(start,end,nodes)
                expected=kind=='continuous-24h' or (kind=='last-service' and hour==23)
                assert (result is not None)==expected,(kind,hour,minute)
                report.append(dict(case=kind,hour=hour,minute=minute,seconds=elapsed,accepted=result is not None))
        # Real rows from the user's 23:59 save. Only station 1 is used here:
        # prefab-dependent waypoint metadata is not reconstructed from JSON.
        saved=json.loads((ns['ROOT']/'data/fixtures/AkiyamaN5Timetables.json').read_text(encoding='utf-8'))
        calls=0;before=time.perf_counter()
        for record in saved['lines']:
            route=ns['line'](127,[],[0,0]);tables=[]
            for table in record['tables']:
                obj=new(ns['tt']);rows=[]
                for departure in table['departures']:
                    row=new(ns['rt']);put(row,'m_departure',ns['Int64'](departure));rows.append(row)
                put(obj,'m_rows',ns['arr'](ns['rt'],rows));put(obj,'m_activeDays',ns['Int32'](table['days']));tables.append(obj)
            put(route,'m_timeTables',ns['arr'](ns['tt'],tables))
            for hour,minute in ((23,59),(0,0),(0,1)):
                ticks=ns['DateTime'](2013,5,8 if hour else 9,hour,minute,0).Ticks
                assert bool(ns['helper'].GetMethod('CanBoard',flags).Invoke(None,[route,ns['Int32'](1),ns['Int64'](ticks),ns['Int32'](180),ns['Int32'](30)])),(record['id'],hour,minute)
                calls+=1
        report.append(dict(case='saved-24h-timetables',lines=len(saved['lines']),checks=calls,seconds=time.perf_counter()-before))
    finally:put(ns['state'],'m_simulationTime',old_time)
    (ns['TARGET'].parent/'midnight_search_cases.json').write_text(json.dumps(report,indent=2),encoding='utf-8')
    print('Midnight: 16-layer graphs bounded and cleaned; saved 24h timetables passed',flush=True)
    return report
