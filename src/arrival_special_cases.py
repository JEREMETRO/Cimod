"""Literal expected boarding times, run against the loaded game CLR helper."""
def verify(ns):
    line, helper, flags = (ns[x] for x in ('line', 'helper', 'flags'))
    Int32, Int64, DateTime, MIN = (ns[x] for x in ('Int32', 'Int64', 'DateTime', 'MIN'))
    results = []
    def ticks(day, hour, minute):
        return DateTime(2026, 9, day, hour, minute, 0).Ticks
    def check(name, obj, arrival, expected, index=0, gap=180, buffer=60):
        actual = int(helper.GetMethod('NextBoard', flags).Invoke(
            None, [obj, Int32(index), Int64(arrival), Int32(gap), Int32(buffer)]))
        results.append(dict(case=name, arrival=arrival, expected=expected, actual=actual, passed=actual == expected))
    # Service-date rows explicitly extend past midnight; 20-minute headway.
    overnight = line(127, list(range(350, 1471, 20)), [0, 0, 40])
    for name, arrival, expected in [
        ('overnight before first buffer', ticks(21,4,50)-1, -1),
        ('overnight first buffer inclusive', ticks(21,4,50), ticks(21,5,50)),
        ('overnight before midnight', ticks(21,23,55), ticks(22,0,10)),
        ('overnight midnight', ticks(22,0,0), ticks(22,0,10)),
        ('overnight final margin inclusive', ticks(22,0,20), ticks(22,0,30)),
        ('overnight final margin one tick late', ticks(22,0,20)+1, -1),
        ('overnight closed', ticks(22,2,0), -1),
    ]: check(name, overnight, arrival, expected)
    check('station offset crosses midnight', overnight, ticks(22,1,0), ticks(22,1,10), index=2)
    check('station offset final margin', overnight, ticks(22,1,0)+1, -1, index=2)
    peaks = line(62, list(range(420,541,15)) + list(range(1020,1141,15)), [0,0])
    for name, arrival, expected in [
        ('peak morning first buffer', ticks(21,6,0), ticks(21,7,0)),
        ('peak morning running', ticks(21,8,1), ticks(21,8,15)),
        ('peak morning margin inclusive', ticks(21,8,50), ticks(21,9,0)),
        ('peak morning margin tick late', ticks(21,8,50)+1, -1),
        ('peak morning last departure', ticks(21,9,0), -1),
        ('peak midday suspended', ticks(21,12,0), -1),
        ('peak evening buffer before', ticks(21,16,0)-1, -1),
        ('peak evening buffer inclusive', ticks(21,16,0), ticks(21,17,0)),
        ('peak evening first departure', ticks(21,17,0), ticks(21,17,0)),
        ('peak evening final margin', ticks(21,18,50), ticks(21,19,0)),
        ('peak evening margin tick late', ticks(21,18,50)+1, -1),
        ('Saturday peak disabled', ticks(26,8,0), -1),
        ('Sunday peak disabled', ticks(27,17,0), -1),
        ('Monday peak resumes', ticks(28,6,0), ticks(28,7,0)),
    ]: check(name, peaks, arrival, expected)
    weekdays = line(62, list(range(350,1471,20)), [0,0])
    check('Friday service continues Saturday', weekdays, ticks(26,0,20), ticks(26,0,30))
    check('Friday tail cutoff on Saturday', weekdays, ticks(26,0,20)+1, -1)
    check('Saturday service absent', weekdays, ticks(26,6,0), -1)
    check('Sunday has no Saturday tail', weekdays, ticks(27,0,0), -1)
    continuous = line(127, list(range(0,1440,10)), [0,0,40])
    for day in range(21,28):
        check('24h midnight day %d' % day, continuous, ticks(day,0,0), ticks(day,0,0))
        check('24h nearest late service day %d' % day, continuous, ticks(day,23,45), ticks(day,23,50))
        check('24h crosses day %d' % day, continuous, ticks(day,23,55), ticks(day+1,0,0))
    check('24h station offset nearest', continuous, ticks(21,23,45), ticks(21,23,50), index=2)
    # Observed in the actual Akiyama save: only depot 0 has a pending path.
    # Native passenger offsets start at station 1, independent of that path.
    depot_pending = line(127, list(range(0,1440,10)), [0,0,40])
    stops = ns['lt'].GetField('m_stops',flags).GetValue(depot_pending)
    ns['put'](stops[0], 'm_pathFind', ns['new'](ns['act']))
    for day,hour,minute in ((21,23,50),(22,0,0),(22,0,10)):
        check('24h pending depot %d:%d' % (hour,minute), depot_pending,
              ticks(day,hour,minute), ticks(day,hour,minute), index=2)
    ns['put'](stops[2], 'm_pathFind', ns['new'](ns['act']))
    check('outgoing path does not invalidate arrival offset', depot_pending,
          ticks(22,0,0), ticks(22,0,0), index=2)
    ns['put'](stops[2], 'm_pathDirty', True)
    check('outgoing dirty path does not invalidate arrival offset', depot_pending,
          ticks(22,0,0), ticks(22,0,0), index=2)
    ns['put'](stops[1], 'm_pathFind', ns['new'](ns['act']))
    check('routine vehicle routing retains valid offsets', depot_pending,
          ticks(22,0,0), ticks(22,0,0), index=2)
    ns['put'](stops[1], 'm_pathDirty', True)
    check('dirty incoming route is unavailable', depot_pending,
          ticks(22,0,0), -1, index=2)
    # Unordered, duplicate rows and separate tables must merge before finding gaps.
    unordered = line(127, [1140,1020,540,420,420], [0,0])
    check('unordered duplicate peak restart', unordered, ticks(21,16,30), ticks(21,17,0))
    split = line(127, list(range(0,720,10)), [0,0])
    other = line(127, list(range(720,1440,10)), [0,0])
    tables = ns['lt'].GetField('m_timeTables',flags)
    ns['put'](split,'m_timeTables',ns['arr'](ns['tt'], [tables.GetValue(split)[0], tables.GetValue(other)[0]]))
    check('two tables continuous noon', split, ticks(21,11,45), ticks(21,11,50))
    check('two tables native one tick', split, ticks(21,23,45), ticks(21,23,50)+1)
    check('zero buffer restart unavailable early', peaks, ticks(21,16,59), -1, buffer=0)
    check('zero buffer restart exact', peaks, ticks(21,17,0), ticks(21,17,0), buffer=0)
    empty = line(0, [420,540], [0,0])
    check('all days disabled', empty, ticks(21,7,0), -1)
    check('empty timetable', line(127, [], [0,0]), ticks(21,7,0), -1)
    sparse = line(2, [420,600,780], [0,0])
    check('gap equal threshold remains continuous', sparse, ticks(21,8,0), ticks(21,10,0))
    check('gap above threshold separates periods', sparse, ticks(21,8,0), -1, gap=179)
    check('single departure buffer', line(2,[420],[0,0]), ticks(21,6,30), ticks(21,7,0))
    check('single departure margin tick late', line(2,[420],[0,0]), ticks(21,6,50)+1, -1)
    check('overlapping buffers choose eligible next period', line(2,[420,440],[0,0]), ticks(21,6,55), ticks(21,7,20), gap=5)
    # A raw duration greater than one week still belongs to its original weekday.
    check('row beyond one week', line(1,[7*1440+1500],[0,0]), ticks(21,0,50), ticks(21,1,0))
    # Verify the midnight wait in a complete native path, including the transfer.
    old_time = ns['state'].GetType().GetField('m_simulationTime',flags).GetValue(ns['state'])
    try:
        ns['put'](ns['state'],'m_simulationTime',DateTime(2026,9,21,23,45,0))
        first = ns['transport'](line(127,list(range(0,1440,10)),[0,10]),0)
        second = ns['transport'](line(4,[10],[0,10]),0)
        ns['connect'](second,first)
        route = ns['execute']([first],[second])
        assert route is not None and list(route)==[first,second], '24h wait caused missed midnight transfer'
        ns['put'](ns['state'],'m_simulationTime',DateTime(2026,9,21,8,55,0))
        closed = ns['transport'](peaks,0)
        assert ns['execute']([closed],[closed]) is None, 'native path accepted expired morning period'
        ns['put'](ns['state'],'m_simulationTime',DateTime(2026,9,21,16,0,0))
        assert list(ns['execute']([closed],[closed]))==[closed], 'native path missed evening buffer'
    finally:
        ns['put'](ns['state'],'m_simulationTime',old_time)
    import json
    report = ns['TARGET'].parent / 'special_service_cases.json'
    report.write_text(json.dumps(results, indent=2), encoding='utf-8')
    failed = [r['case'] for r in results if not r['passed']]
    print('Special service cases: %d/%d passed; %s' % (len(results)-len(failed),len(results),report))
    assert not failed, failed
    return len(results)
