"""Real CLR request lifecycle regressions, no Python routing replica."""
def verify(n):
    h,f=n['helper'],n['flags']
    enroll=h.GetMethod('Enroll',f)
    assert enroll is not None, 'Layer-3 requests need a resumable lifecycle'
    def field(obj,name):
        return obj.GetType().GetField(name,f).GetValue(obj)
    a=n['new'](n['act']);ctx=n['new'](n['layer'])
    n['put'](ctx,'m_priorityBuffer',n['arr'](n['sg'],[None]*1024))
    from System import Object
    n['put'](ctx,'m_queueLock',Object())
    origin=n['transport'](n['line'](127,list(range(0,1440,10)),[0,0]),0)
    destination=n['new'](n['sg'])
    closed=n['transport'](n['line'](2,[22*60+9],[0,10]),0)
    opened=n['transport'](n['line'](2,[22*60+20],[0,10]),0)
    n['connect'](closed,origin);n['connect'](opened,origin)
    n['put'](opened,'m_length',n['UInt32'](1048576))
    n['connect'](destination,closed,opened)
    n['put'](a,'m_startSegments',n['entries']([origin]));n['put'](a,'m_endSegments',n['entries']([destination]))
    from System import UInt64
    n['put'](a,'m_randomSeed',UInt64(20260926))
    enroll.Invoke(None,[n['Int32'](3),a,n['Int32'](1),n['Int32'](180),n['Int32'](60)])
    job=field(a,'CIM2_TransitJob');assert job is not None
    last=0
    for step in range(50):
        # Remove our single test continuation exactly as native Layer does.
        n['put'](ctx,'m_queueFirst',None);n['put'](ctx,'m_queueLast',None);n['put'](a,'m_next',None)
        n['act'].GetMethod('Execute',f).Invoke(a,[ctx])
        calls=int(field(job,'Searches'));assert calls-last<=1,'A batch ran multiple native searches'
        if calls==1:
            assert int(field(job,'Seed'))==int(field(a,'m_randomSeed')), 'Retries must freeze the post-initial-search seed used by legacy Finish'
        last=calls
        ready=n['act'].BaseType.GetField('m_ready',f).GetValue(a)
        if ready:break
        assert field(a,'m_startSegments') is not None,'Pending request input was cleared'
        assert field(a,'m_result') is None,'Unvalidated candidate published'
        assert field(ctx,'m_queueFirst')==a,'Continuation was not queued'
        for node in (origin,closed,opened,destination):
            assert field(node,'m_tempBufferNext') is None and field(node,'m_tempPathNext') is None
    else:raise AssertionError('Request never completed')
    assert list(field(a,'m_result'))==[origin,opened,destination]
    assert last>1,'Fixture must exercise an actual rejected route and continuation'
    assert field(a,'m_startSegments') is None and field(a,'m_endSegments') is None
    print('Async request: one native call/batch, safe queue continuation, cleanup and valid alternative passed')

    # Consume the final allowed call on a rejected candidate: no continuation
    # may escape the configured total budget, even though a valid route exists.
    limit=int(h.GetMethod('SearchLimit',f).Invoke(None,None))
    limited=n['new'](n['act'])
    n['put'](limited,'m_startSegments',n['entries']([origin]));n['put'](limited,'m_endSegments',n['entries']([destination]))
    n['put'](limited,'m_randomSeed',UInt64(20260926))
    enroll.Invoke(None,[n['Int32'](3),limited,n['Int32'](1),n['Int32'](180),n['Int32'](60)])
    limited_job=field(limited,'CIM2_TransitJob')
    n['put'](limited_job,'Searches',n['Int32'](limit-1))
    n['act'].GetMethod('Execute',f).Invoke(limited,[ctx])
    assert int(field(limited_job,'Searches'))==limit
    assert int(field(limited_job,'Completed'))==1 and str(field(limited_job,'Outcome'))=='budget'
    assert field(limited,'m_result') is None
    print('Configured native-search budget terminates at the exact final call')

    # A completed route is still provisional until the citizen consumes it.
    # A new generation must resume in the old budget, not deliver stale data.
    recipient=n['new'](n['a'].GetType('CitizenData'))
    n['put'](recipient,'m_pathFindAction',a)
    h.GetMethod('Bind',f).Invoke(None,[recipient])
    h.GetMethod('ChangedGraph',f).Invoke(None,None)
    created_before=int(field(job,'Created'));calls_before=int(field(job,'Searches'))
    assert not h.GetMethod('Poll',f).Invoke(None,[recipient])
    assert not n['act'].BaseType.GetField('m_ready',f).GetValue(a)
    assert field(a,'m_result') is None and field(ctx,'m_queueFirst')==a
    assert int(field(job,'Created'))==created_before and int(field(job,'Searches'))==calls_before
    # Repeated polls must not enqueue the same pending action twice.
    assert not h.GetMethod('Poll',f).Invoke(None,[recipient])
    assert field(a,'m_next') is None
    h.GetMethod('Cancel',f).Invoke(None,[a])
    n['put'](ctx,'m_queueFirst',None);n['put'](ctx,'m_queueLast',None)
    n['act'].GetMethod('Execute',f).Invoke(a,[ctx])
    assert field(ctx,'m_queueFirst') is None and field(a,'m_result') is None
    print('Delivery generation refresh retains age/budget and enqueues once; cancellation clears late result')

    poll=h.GetMethod('Poll',f)
    assert poll is not None, 'Citizen transit consumption must not block'
    owner=n['new'](n['a'].GetType('CitizenData'))
    wait=n['new'](n['act'])
    n['put'](wait,'m_startSegments',n['entries']([opened]));n['put'](wait,'m_endSegments',n['entries']([opened]))
    enroll.Invoke(None,[n['Int32'](3),wait,n['Int32'](1),n['Int32'](180),n['Int32'](60)])
    n['put'](owner,'m_pathFindAction',wait)
    assert not poll.Invoke(None,[owner]),'Pending citizen must yield'
    assert owner.GetType().GetField('m_pathFindAction',f).GetValue(owner)==wait
    # Native publication sets m_ready while still holding the action monitor.
    # A consumer must acquire publication visibility without ever waiting for it.
    import threading
    from System.Threading import Monitor
    entered=threading.Event();release=threading.Event()
    n['put'](wait,'m_ready',True)
    def hold_publication():
        Monitor.Enter(wait)
        try:entered.set();release.wait(3)
        finally:Monitor.Exit(wait)
    publisher=threading.Thread(target=hold_publication);publisher.start()
    try:
        assert entered.wait(2)
        assert not poll.Invoke(None,[owner]), 'Citizen must yield while native publication still owns the action monitor'
    finally:release.set();publisher.join(3)
    n['put'](wait,'m_ready',False)
    h.GetMethod('Cancel',f).Invoke(None,[wait])
    assert poll.Invoke(None,[owner]),'Cancelled citizen must be released'
    replacement=owner.GetType().GetField('m_pathFindAction',f).GetValue(owner)
    assert replacement!=wait and n['act'].BaseType.GetField('m_ready',f).GetValue(replacement)
    assert field(replacement,'m_result') is None
    print('Citizen pending/cancel: nonblocking yield and detached empty-result completion passed')

    begin_save=h.GetMethod('BeginTransitSave',f)
    if begin_save is not None:
        world=n['state']
        save_layer=n['new'](n['layer'])
        n['put'](save_layer,'m_queueLock',Object())
        sentinel=n['new'](n['act'].BaseType)
        n['put'](save_layer,'m_queueFirst',sentinel)
        n['put'](save_layer,'m_queueLast',sentinel)
        native_next=n['act'].BaseType.GetField('m_next',f)
        ready=n['act'].BaseType.GetField('m_ready',f)
        projection=h.GetMethod('TransitSaveProjection',f)

        def save_request(seed):
            action=n['new'](n['act'])
            owner=n['new'](n['a'].GetType('CitizenData'))
            n['put'](owner,'m_gameState',world)
            n['put'](owner,'m_pathFindAction',action)
            n['put'](action,'m_startSegments',n['entries']([origin]))
            n['put'](action,'m_endSegments',n['entries']([destination]))
            n['put'](action,'m_randomSeed',UInt64(seed))
            enroll.Invoke(None,[n['Int32'](3),action,n['Int32'](1),n['Int32'](180),n['Int32'](60)])
            h.GetMethod('Bind',f).Invoke(None,[owner])
            request=field(action,'CIM2_TransitJob')
            n['put'](request,'Layer',save_layer)
            return owner,action,request

        first,one,first_job=save_request(111)
        second,two,_=save_request(222)
        _,retry,retry_job=save_request(333)
        sleeping,walk,walk_job=save_request(444)
        stale,dropped,_=save_request(555)
        completed,completed_action,_=save_request(666)
        n['put'](walk_job,'WaitingForWalk',True)
        n['put'](completed_action,'m_ready',True)
        h.GetMethod('Cancel',f).Invoke(None,[dropped])
        baseline_age=int(field(first_job,'Created'))
        assert int(projection.Invoke(None,[first]))==0
        begin_save.Invoke(None,[world])
        try:
            h.GetMethod('Requeue',f).Invoke(None,[retry_job])
            for action in (one,two):
                n['act'].GetMethod('Execute',f).Invoke(action,[save_layer])
                assert not ready.GetValue(action)
            assert field(save_layer,'m_queueFirst')==sentinel and native_next.GetValue(sentinel) is None
            assert int(projection.Invoke(None,[first]))==1 and int(projection.Invoke(None,[sleeping]))==1
            assert int(projection.Invoke(None,[stale]))==2 and int(projection.Invoke(None,[completed]))==0
        finally:
            h.GetMethod('EndTransitSave',f).Invoke(None,[world])
        assert field(save_layer,'m_queueFirst')==sentinel and field(save_layer,'m_queueLast')==retry
        assert native_next.GetValue(sentinel)==one and native_next.GetValue(one)==two
        assert native_next.GetValue(two)==retry and native_next.GetValue(retry) is None
        assert not ready.GetValue(one) and not ready.GetValue(two)
        assert int(field(first_job,'Created'))==baseline_age and int(field(first_job,'Seed'))==111
        assert int(field(first_job,'Searches'))==0 and bool(field(walk_job,'WaitingForWalk'))
        assert int(projection.Invoke(None,[first]))==0
        for action in (one,two,retry,completed_action,dropped):
            h.GetMethod('Cancel',f).Invoke(None,[action])
            n['put'](action,'m_next',None)
            n['act'].GetMethod('Execute',f).Invoke(action,[save_layer])
        h.GetMethod('Cancel',f).Invoke(None,[walk])
        print('Transit save: FIFO before continuation, original seed and age, and native retry projection passed')


    # Enter the native core with a cancellation already visible, modeling a
    # cancellation between TryBatch's entry check and queue expansion.
    chain=[n['new'](n['sg']) for _ in range(300)]
    for i in range(1,len(chain)):n['connect'](chain[i],chain[i-1])
    endpoint=n['transport'](n['line'](127,list(range(0,1440,10)),[0,0]),0)
    n['connect'](endpoint,chain[-1])
    cancel=n['new'](n['act']);n['put'](cancel,'m_startSegments',n['entries']([chain[0]]));n['put'](cancel,'m_endSegments',n['entries']([endpoint]))
    enroll.Invoke(None,[n['Int32'](3),cancel,n['Int32'](1),n['Int32'](180),n['Int32'](60)])
    h.GetMethod('Cancel',f).Invoke(None,[cancel])
    h.GetMethod('RunNative',f).Invoke(None,[cancel,ctx,None])
    assert field(cancel,'m_result') is None,'Cancelled native search must exit through cleanup before publishing a route'
    assert int(field(field(cancel,'CIM2_TransitJob'),'NativeNodes'))==256
    for node in chain+[endpoint]:
        assert field(node,'m_tempBufferNext') is None and field(node,'m_tempPathNext') is None
    print('Native cancellation checkpoint exits at 256 expansions and clears shared graph state')

    counter=h.GetField('PatternBuilds',f)
    assert counter is not None,'Timetable expansion/sort must be cached'
    expansions=h.GetField('DepartureListBuilds',f)
    assert expansions is not None,'Boarding queries need allocation-free access to cached sorted departures'
    cacheline=n['line'](127,list(range(0,1440,10)),[0,0,20])
    before=int(counter.GetValue(None))
    allocated_before=int(expansions.GetValue(None))
    for delta in (0,1,5,60,1440):assert n['board'](cacheline,1,n['now'].Ticks+delta*n['MIN'])
    assert int(counter.GetValue(None))-before==1,'Unchanged timetable was sorted repeatedly'
    assert int(expansions.GetValue(None))==allocated_before,'Boarding queries rebuilt dated departure arrays'
    print('Sorted weekly timetable pattern reused across distinct arrival times')

    longchain=[n['new'](n['sg']) for _ in range(600)]
    for i in range(1,len(longchain)):n['connect'](longchain[i],longchain[i-1])
    target=n['transport'](cacheline,1);n['connect'](target,longchain[-1])
    sliced=n['new'](n['act']);n['put'](sliced,'m_startSegments',n['entries']([longchain[0]]));n['put'](sliced,'m_endSegments',n['entries']([target]))
    enroll.Invoke(None,[n['Int32'](3),sliced,n['Int32'](1),n['Int32'](180),n['Int32'](60)])
    n['put'](ctx,'m_queueFirst',None);n['put'](ctx,'m_queueLast',None)
    n['act'].GetMethod('Execute',f).Invoke(sliced,[ctx])
    assert int(field(field(sliced,'CIM2_TransitJob'),'Searches'))==0,'Reachability must yield after 512 nodes before native search'
    n['put'](ctx,'m_queueFirst',None);n['put'](ctx,'m_queueLast',None);n['put'](sliced,'m_next',None)
    n['act'].GetMethod('Execute',f).Invoke(sliced,[ctx])
    assert n['act'].BaseType.GetField('m_ready',f).GetValue(sliced)
    assert list(field(sliced,'m_result'))==longchain+[target]
    print('Reachability yields at 512 private nodes, resumes, and preserves the native route')

    update=h.GetMethod('SetOffset',f)
    assert update is not None,'Native offset changes must invalidate cached request judgments'
    stop=n['lt'].GetField('m_stops',f).GetValue(cacheline)[1]
    oldgen=h.GetField('DataGeneration',f).GetValue(None)
    update.Invoke(None,[stop,n['Int64'](n['MIN'])])
    assert int(h.GetField('DataGeneration',f).GetValue(None))==int(oldgen)+1
    update.Invoke(None,[stop,n['Int64'](n['MIN'])])
    assert int(h.GetField('DataGeneration',f).GetValue(None))==int(oldgen)+1,'Identical offsets must not invalidate every tick'
    print('Changed offsets invalidate once; routine identical values do not churn snapshots')

    update_type=n['a'].GetType('PathManager+UpdateSegmentAction')
    native_update=n['new'](update_type);segment=n['new'](n['sg'])
    n['put'](native_update,'m_segment',segment)
    for key,value in (('m_length',100),('m_quality',20),('m_cost',30)):
        n['put'](segment,key,n['UInt32'](value));n['put'](native_update,key,n['UInt32'](value))
    generation=int(h.GetField('DataGeneration',f).GetValue(None))
    update_type.GetMethod('Execute',f).Invoke(native_update,[ctx])
    assert int(h.GetField('DataGeneration',f).GetValue(None))==generation, 'Identical queued segment updates must not reset every pending request'
    n['put'](native_update,'m_length',n['UInt32'](101))
    update_type.GetMethod('Execute',f).Invoke(native_update,[ctx])
    assert int(h.GetField('DataGeneration',f).GetValue(None))==generation+1
    assert int(field(segment,'m_length'))==101
    print('Queued segment updates invalidate on real changes only')

    # Snapshot refresh keeps lifetime and total work counters, even while a
    # private reachability traversal spans a global five-minute boundary.
    refreshing=n['new'](n['act']);n['put'](refreshing,'m_startSegments',n['entries']([longchain[0]]));n['put'](refreshing,'m_endSegments',n['entries']([target]))
    enroll.Invoke(None,[n['Int32'](3),refreshing,n['Int32'](1),n['Int32'](180),n['Int32'](60)])
    rjob=field(refreshing,'CIM2_TransitJob');created=int(field(rjob,'Created'))
    n['put'](ctx,'m_queueFirst',None);n['put'](ctx,'m_queueLast',None)
    n['act'].GetMethod('Execute',f).Invoke(refreshing,[ctx])
    bucket=int(field(rjob,'Bucket'));n['put'](rjob,'Searches',n['Int32'](17))
    try:
        n['put'](n['state'],'m_simulationTime',n['DateTime'](2026,9,21,22,5,0))
        n['put'](ctx,'m_queueFirst',None);n['put'](ctx,'m_queueLast',None);n['put'](refreshing,'m_next',None)
        n['act'].GetMethod('Execute',f).Invoke(refreshing,[ctx])
        assert int(field(rjob,'Bucket'))==bucket+1 and int(field(rjob,'Searches'))==17
        assert int(field(rjob,'Created'))==created
        h.GetMethod('BeginDrain',f).Invoke(None,None)
        try:
            assert h.GetField('Patterns',f).GetValue(None).Count==0, 'Save/load/shutdown drain must release cached line references'
            assert h.GetField('Cached',f).GetValue(None) is None, 'Drained world must not remain in the static snapshot cache'
            n['put'](ctx,'m_queueFirst',None);n['put'](ctx,'m_queueLast',None);n['put'](refreshing,'m_next',None)
            n['act'].GetMethod('Execute',f).Invoke(refreshing,[ctx])
            assert n['act'].BaseType.GetField('m_ready',f).GetValue(refreshing)
            assert field(refreshing,'m_result') is None and field(ctx,'m_queueFirst') is None
        finally:h.GetMethod('EndDrain',f).Invoke(None,None)
    finally:n['put'](n['state'],'m_simulationTime',n['now'])
    print('Five-minute refresh preserves total budget/age; save drain cancels continuation and publishes once')

    # Multiple absolute clock boundaries including midnight cannot refresh the
    # request's original lifetime or work budget.
    try:
        born=n['DateTime'](2026,9,21,23,54,0)
        n['put'](n['state'],'m_simulationTime',born)
        crossing=n['new'](n['act'])
        n['put'](crossing,'m_startSegments',n['entries']([longchain[0]]));n['put'](crossing,'m_endSegments',n['entries']([target]))
        enroll.Invoke(None,[n['Int32'](3),crossing,n['Int32'](1),n['Int32'](180),n['Int32'](60)])
        crossing_job=field(crossing,'CIM2_TransitJob');n['put'](crossing_job,'Searches',n['Int32'](17))
        for minute in (0,1,6):
            clock=born.AddMinutes(minute);n['put'](n['state'],'m_simulationTime',clock)
            n['put'](ctx,'m_queueFirst',None);n['put'](ctx,'m_queueLast',None);n['put'](crossing,'m_next',None)
            n['act'].GetMethod('Execute',f).Invoke(crossing,[ctx])
            assert int(field(crossing_job,'Bucket'))==clock.Ticks//(5*n['MIN'])
            assert int(field(crossing_job,'Created'))==born.Ticks and int(field(crossing_job,'Searches'))==17
            assert not field(crossing,'m_ready')
        lifetime=int(h.GetField('LifetimeMinutes',f).GetRawConstantValue())
        n['put'](n['state'],'m_simulationTime',born.AddMinutes(lifetime+1))
        n['put'](ctx,'m_queueFirst',None);n['put'](ctx,'m_queueLast',None);n['put'](crossing,'m_next',None)
        n['act'].GetMethod('Execute',f).Invoke(crossing,[ctx])
        assert field(crossing,'m_ready') and field(crossing_job,'Outcome')=='timeout'
        assert field(ctx,'m_queueFirst') is None
    finally:n['put'](n['state'],'m_simulationTime',n['now'])
    print('23:54 -> 23:55 -> 00:00 refreshes retain age/budget; expiry is timeout, not disconnection')

    raw=h.GetMethod('RawDepartures',f);cached=h.GetMethod('Departures',f)
    for day in (1,6,7,8,20,21,27):
        for minute in (0,1,1439):
            t=n['DateTime'](2026,9,day,minute//60,minute%60,0).Ticks
            for off in (0,17*n['MIN'],1500*n['MIN']):
                args=[cacheline,n['Int64'](t),n['Int64'](off)]
                assert list(raw.Invoke(None,args))==list(cached.Invoke(None,args))
    print('Cached departure lists equal original expansion across weekday/week and offset boundaries')

    import random
    rng=random.Random(20260927)
    fast=h.GetMethod('NextBoard',f);expanded=h.GetMethod('ExpandedNextBoard',f)
    for case in range(1000):
        minutes=[rng.randrange(-5,3000) for _ in range(rng.randrange(0,20))]
        offset=rng.randrange(0,2000)
        sample=n['line'](rng.choice([0,1,2,31,64,127]),minutes,[0,offset])
        tick=n['DateTime'](2026,9,rng.randrange(1,28),rng.randrange(24),rng.randrange(60),0).Ticks+rng.randrange(2)
        if case%10==0:tick=rng.choice([0,n['DateTime'].MaxValue.Ticks])
        args=[sample,n['Int32'](1),n['Int64'](tick),n['Int32'](rng.choice([1,60,180,1440])),n['Int32'](rng.choice([0,10,60,360,1440]))]
        assert fast.Invoke(None,args)==expanded.Invoke(None,args),(case,minutes,offset,tick)
    print('1000 allocation-free boarding queries match expanded reference, including DateTime limits')

    # Exhaust all three-node directed graphs and their edge-ban subsets.
    # Pruning must agree with the installed native core, not just with a mirror.
    nodes=[n['new'](n['sg']) for _ in range(3)]
    edges=[(i,j) for i in range(3) for j in range(3) if i!=j]
    exclusion=n['a'].GetType('CIM2ArrivalMargin+Exclusion')
    for ids in ([],[31,0],[0,31],[4095,1,9,100,2],list(range(255,-1,-1))):
        bans=None
        for value in ids:
            item=n['new'](exclusion);n['put'](item,'Id',n['Int32'](value));n['put'](item,'Parent',bans);bans=item
        assert str(h.GetMethod('Key',f).Invoke(None,[bans]))==''.join(str(x)+',' for x in sorted(ids))
    start_reach=h.GetMethod('StartReach',f);reach_slice=h.GetMethod('ReachSlice',f);native=h.GetMethod('RunNative',f)
    cases=0
    for graph in range(64):
        for j in range(3):n['connect'](nodes[j],*[nodes[i] for k,(i,d) in enumerate(edges) if d==j and graph&(1<<k)])
        banned=graph
        while True:
            bans=None
            for k,(i,j) in enumerate(edges):
                if banned&(1<<k):
                    b=n['new'](exclusion);n['put'](b,'From',nodes[i]);n['put'](b,'To',nodes[j]);n['put'](b,'Parent',bans);bans=b
            trial=n['new'](n['act']);n['put'](trial,'m_startSegments',n['entries']([nodes[0]]));n['put'](trial,'m_endSegments',n['entries']([nodes[2]]))
            reach=start_reach.Invoke(None,[trial,bans]);connected=int(reach_slice.Invoke(None,[trial,reach]))==1
            native.Invoke(None,[trial,ctx,bans]);assert connected==(field(trial,'m_result') is not None),(graph,banned)
            cases+=1
            if banned==0:break
            banned=(banned-1)&graph
    assert cases==729
    print('729 exhaustive directed-graph/ban cases agree with native search')
