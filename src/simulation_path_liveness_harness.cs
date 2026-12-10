// Desktop CLR regression only; never included in the game runtime.
using System;
using System.Reflection;
using System.Runtime.Serialization;
using System.Threading;

public static class SimulationPathLivenessHarness
{
    private const int JoinMilliseconds=1000;
    private static readonly BindingFlags Flags=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance;
    private static Assembly game;
    private static Type segment;
    private static string suffix="";
    private static MethodInfo within;
    private static int checks;
    private delegate bool Probe();

    private static object New(Type type) { return FormatterServices.GetUninitializedObject(type); }
    private static FieldInfo Field(Type type,string name)
    {
        while(type!=null)
        {
            FieldInfo field=type.GetField(name,Flags);
            if(field!=null)return field;
            type=type.BaseType;
        }
        throw new InvalidOperationException("Missing field "+name);
    }
    private static void Set(object value,string field,object data) { Field(value.GetType(),field).SetValue(value,data); }
    private static object Group() { return New(game.GetType("LineData",true)); }
    private static void Check(bool value,string message)
    { checks++;if(!value)throw new InvalidOperationException(message); }
    private static bool Call(object node,int maxLines)
    { return (bool)within.Invoke(null,new object[]{node,maxLines}); }

    private static object[] Nodes(int count,bool roads)
    {
        Type type=roads ? game.GetType("RoadPathSegment",true) : segment;
        object[] nodes=new object[count];
        for(int i=0;i<count;i++) { nodes[i]=New(type);Set(nodes[i],"m_length",roads ? 100000U : 100U); }
        return nodes;
    }
    private static void Link(object[] nodes,int[] next)
    {
        for(int i=0;i<nodes.Length;i++)Set(nodes[i],"m_tempPathNext"+suffix,next[i]<0 ? null : nodes[next[i]]);
    }
    private static void End(object node) { Set(node,"m_end"+suffix,true);Set(node,"m_endOffset"+suffix,100); }
    private static void Bounded(string name,object candidate,int limit,bool? expected)
    {
        bool result=false;Exception error=null;
        Thread worker=new Thread(delegate()
        {
            try { result=Call(candidate,limit); }
            catch(Exception exception) { error=exception; }
        });
        worker.IsBackground=true;worker.Name="path-liveness-"+name;worker.Start();
        if(!worker.Join(JoinMilliseconds))
        {
            Console.WriteLine("WATCHDOG_TIMEOUT helper="+within.Name+" case="+name+" maxLines="+limit+" boundedJoinMs="+JoinMilliseconds);
            Console.Out.Flush();Environment.Exit(1);
        }
        if(error!=null)throw new InvalidOperationException(within.Name+" "+name+" threw",error);
        Check(!expected.HasValue || result==expected.Value,within.Name+" "+name+" expected="+expected+" actual="+result);
        Console.WriteLine("RETURN helper="+within.Name+" case="+name+" result="+result+" expected="+(expected.HasValue ? expected.ToString() : "bounded-only"));
    }
    private static void Cycle(string kind)
    {
        if(kind=="cycle2")
        {
            object[] nodes=Nodes(2,false);Link(nodes,new int[]{1,0});Bounded(kind,nodes[0],2,false);return;
        }
        if(kind=="cycle3")
        {
            object[] nodes=Nodes(3,true);Link(nodes,new int[]{1,2,0});Bounded(kind,nodes[0],2,false);return;
        }
        if(kind=="native-terminal-cycle3")
        {
            // Actual live shape: positive-length RoadPathSegments, all groups
            // null; A is start and end, with startOffset greater than endOffset.
            object[] nodes=Nodes(3,true);Link(nodes,new int[]{1,2,0});
            Set(nodes[0],"m_start"+suffix,true);Set(nodes[0],"m_end"+suffix,true);
            Set(nodes[0],"m_startOffset"+suffix,56630);Set(nodes[0],"m_endOffset"+suffix,52471);
            Bounded(kind,nodes[0],2,true);return;
        }
        throw new ArgumentException("Unknown cycle "+kind);
    }
    private static void Semantics()
    {
        Bounded("null-limited",null,2,false);
        Bounded("null-unlimited-bypass",null,0,true);
        object groupA=Group(),groupB=Group();
        object[] one=Nodes(1,false);Link(one,new int[]{0});
        Bounded("terminal-self-without-end-flag",one[0],1,true);
        End(one[0]);
        Bounded("terminal-self-groupless",one[0],1,true);
        Set(one[0],"m_groupObject",groupA);
        Bounded("terminal-self-one-line",one[0],1,true);
        Link(one,new int[]{-1});Bounded("null-ended-one-line",one[0],1,true);
        object[] noEnd=Nodes(2,false);Link(noEnd,new int[]{1,-1});
        Bounded("null-ended-chain-without-end-flags",noEnd[0],1,true);
        object[] three=Nodes(3,false);Link(three,new int[]{1,2,-1});End(three[2]);
        Set(three[0],"m_groupObject",groupA);Set(three[2],"m_groupObject",groupA);
        Bounded("same-line-through-null-group",three[0],1,true);
        Set(three[1],"m_groupObject",groupA);Bounded("adjacent-same-line-counted-once",three[0],1,true);
        Set(three[2],"m_groupObject",groupB);Bounded("two-lines-over-one",three[0],1,false);
        Bounded("two-lines-fit-two",three[0],2,true);
        Set(three[1],"m_groupObject",groupB);Set(three[2],"m_groupObject",groupA);
        Bounded("A-B-A-counts-three-not-two",three[0],2,false);
        Bounded("A-B-A-fits-three",three[0],3,true);
        object[] cycle=Nodes(3,true);Link(cycle,new int[]{1,2,0});
        Bounded("unlimited-cycle-bypass",cycle[0],0,true);
        End(cycle[1]);Bounded("later-end-terminates-otherwise-cyclic-graph",cycle[0],2,true);
        object[] terminalCycle=Nodes(3,true);Link(terminalCycle,new int[]{1,2,0});End(terminalCycle[0]);
        Set(terminalCycle[0],"m_start"+suffix,true);Set(terminalCycle[0],"m_startOffset"+suffix,56630);
        Set(terminalCycle[0],"m_endOffset"+suffix,52471);
        Set(terminalCycle[0],"m_groupObject",groupA);Set(terminalCycle[1],"m_groupObject",groupB);
        Bounded("terminal-A-B-null-A-counts-three-over-two",terminalCycle[0],2,false);
        Bounded("terminal-A-B-null-A-fits-three",terminalCycle[0],3,true);
        object[] beforeCycle=Nodes(4,true);Link(beforeCycle,new int[]{1,2,3,2});End(beforeCycle[0]);End(beforeCycle[1]);
        Bounded("next-end-terminates-before-unrelated-bad-cycle",beforeCycle[0],2,true);
        object[] longPath=Nodes(100001,false);
        FieldInfo link=Field(segment,"m_tempPathNext"+suffix);
        for(int i=0;i<longPath.Length;i++)link.SetValue(longPath[i],i+1==longPath.Length ? longPath[i] : longPath[i+1]);
        End(longPath[longPath.Length-1]);
        Bounded("100001-node-legal-terminal-chain",longPath[0],1,true);
    }
    private static void Run(string method,string mode)
    {
        suffix=method.EndsWith("P0",StringComparison.Ordinal) ? "P0" : method.EndsWith("P1",StringComparison.Ordinal) ? "P1" : "";
        within=game.GetType("PathManager+PathFindAction",true).GetMethod(method,Flags);
        Check(within!=null,"Missing generated helper "+method);
        if(mode=="all" || mode=="semantics")Semantics();
        if(mode=="all") { Cycle("cycle2");Cycle("cycle3");Cycle("native-terminal-cycle3"); }
        else if(mode!="semantics")Cycle(mode);
    }
    public static int Main(string[] args)
    {
        try
        {
            AppDomain.CurrentDomain.AssemblyResolve+=delegate(object sender,ResolveEventArgs request)
            {
                string name=new AssemblyName(request.Name).Name;
                if(name=="Assembly-CSharp")return game;
                string path=System.IO.Path.Combine(args[1],name+".dll");
                return System.IO.File.Exists(path) ? Assembly.LoadFrom(path) : null;
            };
            Assembly.LoadFrom(System.IO.Path.Combine(args[1],"UnityEngine.dll"));
            game=Assembly.LoadFile(System.IO.Path.GetFullPath(args[0]));segment=game.GetType("PathManager+Segment",true);
            if(args[2]=="all")
                foreach(string method in new string[]{"CIM2_PathWithinMaxLines","CIM2_PathWithinMaxLinesP0","CIM2_PathWithinMaxLinesP1"})Run(method,args[3]);
            else Run(args[2],args[3]);
            Console.WriteLine("PASS path liveness CLR checks="+checks);return 0;
        }
        catch(Exception error) { Console.WriteLine("FAIL "+error);return 1; }
    }
}
