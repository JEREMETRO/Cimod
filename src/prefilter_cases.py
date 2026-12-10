"""Exercise the installed CLR prefilter and the real Execute early exit."""
def verify(n):
    h,f=n['helper'],n['flags']
    window=h.GetMethod('WindowActive',f)
    assert window is not None, '5-minute service-window prefilter is missing'
    def active(line,t,buffer=60):
        return bool(window.Invoke(None,[line,n['Int64'](t),n['Int32'](180),n['Int32'](buffer)]))
    def ticks(day,hour,minute=0):return n['DateTime'](2026,9,day,hour,minute,0).Ticks
    line=n['line'](62,list(range(480,1081,15)),[0,0,40])
    n['put'](line,'m_estimatedDuration',n['Int64'](60*n['MIN']))
    for t,expected in ((ticks(21,6,59),False),(ticks(21,7),True),(ticks(21,18,59),True),(ticks(21,19),False),(ticks(26,8),False)):
        assert active(line,t)==expected,(t,expected)
    night=n['line'](62,list(range(1320,1471,15)),[0,0,40])
    n['put'](night,'m_estimatedDuration',n['Int64'](60*n['MIN']))
    assert active(night,ticks(26,1,29))
    assert not active(night,ticks(26,1,30))
    continuous=n['line'](127,list(range(0,1440,10)),[0,0,40])
    n['put'](continuous,'m_estimatedDuration',n['Int64'](60*n['MIN']))
    assert active(continuous,ticks(21,0)) and active(continuous,ticks(27,23,59))
    state=n['state'];old=state.GetType().GetField('m_simulationTime',f).GetValue(state)
    field=state.GetType().GetField('m_transportManager',f);old_manager=field.GetValue(state)
    manager=n['new'](field.FieldType)
    a=n['transport'](continuous,1);b=n['transport'](line,1);c=n['transport'](continuous,2)
    n['connect'](b,a);n['connect'](c,b)
    for route in (line,continuous):
        n['put'](route,'m_active',True);n['put'](route,'m_complete',True)
    n['put'](manager,'m_firstLine',continuous);n['put'](continuous,'m_nextLine',line)
    try:
        n['put'](state,'m_transportManager',manager)
        n['put'](state,'m_simulationTime',n['DateTime'](2026,9,21,6,0,0))
        h.GetMethod('ResetWindowCache',f).Invoke(None,None)
        task=n['new'](n['act']);n['put'](task,'m_startSegments',n['entries']([a]));n['put'](task,'m_endSegments',n['entries']([c]))
        # Null priority buffer makes entering the native search fail: this must
        # finish entirely in the preflight and still publish readiness.
        n['act'].GetMethod('Execute',f).Invoke(task,[n['new'](n['layer'])])
        assert n['act'].GetField('m_result',f).GetValue(task) is None
        assert n['act'].GetField('m_startSegments',f).GetValue(task) is None
        assert n['act'].GetField('m_endSegments',f).GetValue(task) is None
        assert n['act'].BaseType.GetField('m_ready',f).GetValue(task)
        # A cheaper route through a closed line cannot hide an open alternative.
        walk=n['new'](n['sg']);n['put'](walk,'m_length',n['UInt32'](1024))
        n['connect'](walk,a);n['connect'](c,b,walk)
        assert list(n['execute']([a],[c]))==[a,walk,c]
        n['connect'](c,b)
        # The snapshot remains stable within the five-minute bucket.
        def prepare(hour,minute):
            n['put'](state,'m_simulationTime',n['DateTime'](2026,9,21,hour,minute,0))
            task=n['new'](n['act']);n['put'](task,'m_startSegments',n['entries']([a]));n['put'](task,'m_endSegments',n['entries']([c]))
            return bool(h.GetMethod('Prepare',f).Invoke(None,[task,n['Int32'](180),n['Int32'](60)]))
        assert prepare(7,0)
        n['put'](line,'m_active',False)
        assert prepare(7,4)
        assert not prepare(7,5)
        # Disconnected endpoints on two active lines do not imply coverage.
        n['put'](line,'m_active',True);h.GetMethod('ResetWindowCache',f).Invoke(None,None)
        n['connect'](c)
        assert not prepare(7,5)
    finally:
        n['put'](state,'m_simulationTime',old);n['put'](state,'m_transportManager',old_manager)
        h.GetMethod('ResetWindowCache',f).Invoke(None,None)
    print('Prefilter: service windows, overnight return, cache and native early-exit cleanup passed')
