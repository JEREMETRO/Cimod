// Recording contracts exercise the real runtime source. They are not a Unity
// renderer, shader, clipping, frame timing, or native-game acceptance result.
using System;
using System.Collections.Generic;
using System.Reflection;

namespace UnityEngine
{
    public enum HideFlags { None=0, HideAndDontSave=61 }
    public class Object
    {
        internal bool dead;
        public string name="";
        public HideFlags hideFlags;
        public static bool operator ==(Object a,Object b)
        {
            bool an=System.Object.ReferenceEquals(a,null) || a.dead;
            bool bn=System.Object.ReferenceEquals(b,null) || b.dead;
            return an || bn ? an && bn : System.Object.ReferenceEquals(a,b);
        }
        public static bool operator !=(Object a,Object b) { return !(a==b); }
        public static implicit operator bool(Object value) { return value!=null; }
        public override bool Equals(object value) { return System.Object.ReferenceEquals(this,value); }
        public override int GetHashCode() { return base.GetHashCode(); }
        internal static void Message(object value,string name)
        {
            MethodInfo method=value.GetType().GetMethod(name,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic);
            if(method!=null)method.Invoke(value,null);
        }
        public static void DestroyImmediate(Object value)
        {
            if(value==null)return;
            GameObject game=value as GameObject;
            if(game!=null)
            {
                if(game.activeInHierarchy)game.SetActive(false);
                foreach(Component component in game.components.ToArray())DestroyImmediate(component);
                value.dead=true;
                return;
            }
            Component item=value as Component;
            if(item!=null)
            {
                MonoBehaviour behaviour=item as MonoBehaviour;
                if(behaviour!=null && behaviour.enabled && item.gameObject.activeInHierarchy)Message(item,"OnDisable");
                Message(item,"OnDestroy");
            }
            value.dead=true;
        }
    }
    public class Component : Object
    {
        public GameObject gameObject;
        public Transform transform { get { return gameObject.transform; } }
        public Component GetComponent(Type type) { return gameObject.GetComponent(type); }
    }
    public class MonoBehaviour : Component
    {
        private bool active=true;
        public bool enabled
        {
            get { return active; }
            set
            {
                if(active==value)return;
                active=value;
                if(gameObject!=null && gameObject.activeInHierarchy)Object.Message(this,value ? "OnEnable" : "OnDisable");
            }
        }
    }
    public class GameObject : Object
    {
        internal readonly List<Component> components=new List<Component>();
        private bool active=true;
        public int layer;
        public Transform transform;
        public GameObject(string label)
        {
            name=label;transform=new Transform();transform.gameObject=this;components.Add(transform);
        }
        public bool activeSelf { get { return active; } }
        public bool activeInHierarchy { get { return !dead && active && (transform.parent==null || transform.parent.gameObject.activeInHierarchy); } }
        public Component GetComponent(Type type)
        {
            foreach(Component item in components)if(item!=null && type.IsAssignableFrom(item.GetType()))return item;
            return null;
        }
        public Component AddComponent(Type type)
        {
            Component value=(Component)Activator.CreateInstance(type);
            value.gameObject=this;components.Add(value);return value;
        }
        public void SetActive(bool value)
        {
            if(active==value)return;
            bool was=activeInHierarchy;active=value;
            foreach(Component component in components.ToArray())
            {
                MonoBehaviour behaviour=component as MonoBehaviour;
                if(behaviour!=null && behaviour.enabled && was!=activeInHierarchy)
                    Object.Message(behaviour,activeInHierarchy ? "OnEnable" : "OnDisable");
            }
        }
    }
    public class Transform : Component
    {
        public Transform parent;
        public Matrix4x4 localToWorldMatrix;
        public Vector3 localPosition;
        public Vector3 position
        {
            get { return parent==null ? localPosition : parent.position+localPosition; }
            set { localPosition=parent==null ? value : value-parent.position; }
        }
        public Vector3 TransformPoint(Vector3 point) { return point+position; }
    }
    public struct Vector2
    {
        public float x,y;
        public Vector2(float x,float y) { this.x=x;this.y=y; }
    }
    public struct Vector3
    {
        public float x,y,z;
        public Vector3(float x,float y,float z) { this.x=x;this.y=y;this.z=z; }
        public static Vector3 operator +(Vector3 a,Vector3 b) { return new Vector3(a.x+b.x,a.y+b.y,a.z+b.z); }
        public static Vector3 operator -(Vector3 a,Vector3 b) { return new Vector3(a.x-b.x,a.y-b.y,a.z-b.z); }
        public static Vector3 operator *(Vector3 a,float b) { return new Vector3(a.x*b,a.y*b,a.z*b); }
        public static float Distance(Vector3 a,Vector3 b)
        { Vector3 d=a-b;return (float)Math.Sqrt((double)d.x*d.x+(double)d.y*d.y+(double)d.z*d.z); }
    }
    public struct Vector4
    {
        public float x,y,z,w;
        public Vector4(float x,float y,float z,float w) { this.x=x;this.y=y;this.z=z;this.w=w; }
    }
    public struct Rect
    {
        public float x, y, width, height;
    }
    public struct Matrix4x4
    {
        public float this[int index] { get { return 0; } }
    }
    public struct Color
    {
        public float r,g,b,a;
        public Color(float r,float g,float b,float a) { this.r=r;this.g=g;this.b=b;this.a=a; }
    }
    public struct Bounds
    {
        public Vector3 center,size;
        public Bounds(Vector3 center,Vector3 size) { this.center=center;this.size=size; }
        public Vector3 min { get { return center-size*0.5f; } }
        public Vector3 max { get { return center+size*0.5f; } }
        public void SetMinMax(Vector3 a,Vector3 b) { center=(a+b)*0.5f;size=b-a; }
        public void Encapsulate(Vector3 point)
        {
            Vector3 a=min,b=max;
            SetMinMax(new Vector3(Math.Min(a.x,point.x),Math.Min(a.y,point.y),Math.Min(a.z,point.z)),
                      new Vector3(Math.Max(b.x,point.x),Math.Max(b.y,point.y),Math.Max(b.z,point.z)));
        }
        public void Encapsulate(Bounds value) { Encapsulate(value.min);Encapsulate(value.max); }
    }
    public class Material : Object { public int renderQueue=3000; }
    public class Mesh : Object { public Bounds bounds; }
    public class MeshFilter : Component { public Mesh sharedMesh; }
    public class Renderer : Component
    {
        public bool enabled=true;
        private int order;
        public static int orderWrites;
        public int sortingOrder { get { return order; } set { order=value;orderWrites++; } }
        public Bounds bounds
        {
            get
            {
                MeshFilter filter=GetComponent(typeof(MeshFilter)) as MeshFilter;
                Bounds value=filter==null || filter.sharedMesh==null ? new Bounds() : filter.sharedMesh.bounds;
                value.center=value.center+transform.position;return value;
            }
        }
    }
    public class MeshRenderer : Renderer { }
    public class Camera : MonoBehaviour
    {
        public int cullingMask=-1;
        public bool orthographic=true;
        public Vector3 WorldToScreenPoint(Vector3 point) { return point-transform.position; }
    }
}

public class BetterList<T>
{
    public T[] buffer;
    public int size;
}

public class LineData
{
    public bool m_visible;
    public BetterList<UnityEngine.Vector3> m_mapPoints;
    public VehicleTypeObject m_type;
}

public class VehicleTypeObject
{
    public UnityEngine.Color m_defaultColor;
}

public class UIWidget
{
    public enum Pivot { Center }
    public Pivot pivot;
    public UnityEngine.Transform cachedTransform;
}

public class MapLinesWidget : UIWidget {}

public class UIDrawCall : UnityEngine.MonoBehaviour
{
    public UnityEngine.Material material;
    public bool depthPass;
    public int calls;
    public void Set(BetterList<UnityEngine.Vector3> vertices,BetterList<UnityEngine.Vector3> normals,
                    BetterList<UnityEngine.Vector4> tangents,BetterList<UnityEngine.Vector2> uvs,BetterList<UnityEngine.Color> colors)
    {
        calls++;ObjectDisplayHarness.Record(this,vertices,normals,tangents,uvs,colors);
        UnityEngine.MeshFilter filter=GetComponent(typeof(UnityEngine.MeshFilter)) as UnityEngine.MeshFilter;
        if(filter==null)filter=gameObject.AddComponent(typeof(UnityEngine.MeshFilter)) as UnityEngine.MeshFilter;
        if(GetComponent(typeof(UnityEngine.Renderer))==null)gameObject.AddComponent(typeof(UnityEngine.MeshRenderer));
        filter.sharedMesh=new UnityEngine.Mesh();
        if(vertices.size>0)
        {
            UnityEngine.Bounds bounds=new UnityEngine.Bounds(vertices.buffer[0],new UnityEngine.Vector3());
            for(int i=1;i<vertices.size;i++)bounds.Encapsulate(vertices.buffer[i]);
            filter.sharedMesh.bounds=bounds;
        }
    }
}

public class UIPanel : UnityEngine.MonoBehaviour
{
    public readonly List<UIDrawCall> drawCalls=new List<UIDrawCall>();
    public bool generateNormals;
    // Confirmed against original UIPanel.OnDisable IL: native ownership destroys
    // every drawcall GameObject in reverse order, then clears its list.
    private void OnDisable()
    {
        for(int i=drawCalls.Count-1;i>=0;i--)if(drawCalls[i]!=null)UnityEngine.Object.DestroyImmediate(drawCalls[i].gameObject);
        drawCalls.Clear();
    }
}
public static class NGUITools
{
    public static UnityEngine.Camera camera;
    public static UnityEngine.Camera FindCameraForLayer(int layer) { return camera; }
}

internal static class ObjectDisplayHarness
{
    private const int Limit=64996;
    private static int checks,next,total,pattern;
    private static bool active,needNormals,needTangents,exact;
    private static Streams direct;
    private static readonly List<UIDrawCall> emitted=new List<UIDrawCall>();
    private static void Check(string name,bool condition)
    {
        checks++;if(!condition)throw new InvalidOperationException(name);
    }
    private static float Z(int index,int count,int mode)
    { return mode==1 ? (index<count/2 ? 1 : 30) : mode==2 ? 20 : index%17; }
    private sealed class Streams
    {
        internal BetterList<UnityEngine.Vector3> v,n;
        internal BetterList<UnityEngine.Vector4> t;
        internal BetterList<UnityEngine.Vector2> u;
        internal BetterList<UnityEngine.Color> c;
        internal int mode;
        private static BetterList<T> List<T>(int count,int capacity)
        { BetterList<T> value=new BetterList<T>();value.buffer=new T[capacity];value.size=count;return value; }
        internal Streams(int count,bool normals,bool tangents,int mode,int spare)
        {
            this.mode=mode;int capacity=count+spare;
            v=List<UnityEngine.Vector3>(count,capacity);u=List<UnityEngine.Vector2>(count,capacity);c=List<UnityEngine.Color>(count,capacity);
            if(normals)n=List<UnityEngine.Vector3>(count,capacity);
            if(tangents)t=List<UnityEngine.Vector4>(count,capacity);
            for(int i=0;i<count;i++)
            {
                v.buffer[i]=new UnityEngine.Vector3(i+0.25f,i*0.5f,Z(i,count,mode));
                u.buffer[i]=new UnityEngine.Vector2(i+0.5f,-i);
                c.buffer[i]=new UnityEngine.Color(i+0.25f,1,0.5f,1);
                if(n!=null)n.buffer[i]=new UnityEngine.Vector3(i*0.25f,-2,3);
                if(t!=null)t.buffer[i]=new UnityEngine.Vector4(-i,0,1,(i%2==0 ? 1 : -1));
            }
        }
    }
    internal static void Record(UIDrawCall draw,BetterList<UnityEngine.Vector3> v,BetterList<UnityEngine.Vector3> n,
                                BetterList<UnityEngine.Vector4> t,BetterList<UnityEngine.Vector2> u,BetterList<UnityEngine.Color> c)
    {
        if(!active)return;
        Check("quad-aligned bounded vertex count",v!=null && v.size>=0 && v.size<=Limit && v.size%4==0);
        int count=v.size;
        Check("required stream sizes agree",u!=null && c!=null && u.size==count && c.size==count);
        Check("normals follow their source presence",needNormals ? n!=null && n.size==count : n==null);
        Check("tangents follow their source presence",needTangents ? t!=null && t.size==count : t==null);
        Check("vertex UV color buffers are exact when sliced",!exact || v.buffer.Length==count && u.buffer.Length==count && c.buffer.Length==count);
        Check("optional buffers are exact when sliced",!exact || (n==null || n.buffer.Length==count) && (t==null || t.buffer.Length==count));
        if(direct!=null)Check("small stream calls head.Set with original lists",System.Object.ReferenceEquals(v,direct.v) &&
            System.Object.ReferenceEquals(n,direct.n) && System.Object.ReferenceEquals(t,direct.t) &&
            System.Object.ReferenceEquals(u,direct.u) && System.Object.ReferenceEquals(c,direct.c));
        for(int j=0;j<count;j++)
        {
            int i=next+j;
            if(v.buffer[j].x!=i+0.25f || v.buffer[j].y!=i*0.5f || v.buffer[j].z!=Z(i,total,pattern) ||
                u.buffer[j].x!=i+0.5f || u.buffer[j].y!=-i || c.buffer[j].r!=i+0.25f ||
                c.buffer[j].g!=1 || c.buffer[j].b!=0.5f || c.buffer[j].a!=1 ||
                (n!=null && (n.buffer[j].x!=i*0.25f || n.buffer[j].y!=-2 || n.buffer[j].z!=3)) ||
                (t!=null && (t.buffer[j].x!=-i || t.buffer[j].y!=0 || t.buffer[j].z!=1 || t.buffer[j].w!=(i%2==0 ? 1 : -1))))
                throw new InvalidOperationException("stream lost, duplicated, reordered or changed vertex "+i);
        }
        next+=count;emitted.Add(draw);
    }
    private sealed class Fixture : IDisposable
    {
        internal UIPanel panel;
        internal UIDrawCall head;
        internal UnityEngine.Material material;
        internal Fixture(string name)
        {
            panel=new UnityEngine.GameObject(name).AddComponent(typeof(UIPanel)) as UIPanel;
            material=new UnityEngine.Material();material.name=name+" material";
            head=Head(material);
        }
        internal UIDrawCall Head(UnityEngine.Material mat)
        {
            UIDrawCall value=new UnityEngine.GameObject("head").AddComponent(typeof(UIDrawCall)) as UIDrawCall;
            value.material=mat;value.depthPass=true;panel.drawCalls.Add(value);return value;
        }
        public void Dispose() { UnityEngine.Object.DestroyImmediate(panel.gameObject); }
    }
    private static UIDrawCall[] Submit(Fixture fixture,UIDrawCall head,Streams streams,bool isExact,bool isDirect)
    {
        next=0;total=streams.v.size;pattern=streams.mode;needNormals=streams.n!=null;needTangents=streams.t!=null;
        exact=isExact;direct=isDirect ? streams : null;emitted.Clear();active=true;
        try { CIM2ObjectDisplayV1.Submit(head,streams.v,streams.n,streams.t,streams.u,streams.c,fixture.panel); }
        catch(Exception error) { throw new InvalidOperationException("Submit "+fixture.panel.gameObject.name+" vertices="+total+" direct="+isDirect,error); }
        finally { active=false;direct=null; }
        Check("all source vertices emitted exactly once",next==total);
        Check("expected number of chunks",emitted.Count==(total==0 ? 1 : (total+Limit-1)/Limit));
        Check("head remains first chunk",emitted[0]==head);
        Check("panel state registered automatically",fixture.panel.GetComponent(typeof(CIM2ObjectDisplayV1))!=null);
        foreach(UIDrawCall draw in emitted)
        {
            Check("draw remains natively panel-owned",fixture.panel.drawCalls.Contains(draw));
            Check("material identity retained",draw.material==head.material);
            Check("depth pass retained",draw.depthPass==head.depthPass);
        }
        UIDrawCall[] result=emitted.ToArray();emitted.Clear();return result;
    }
    private static UnityEngine.Renderer Renderer(UIDrawCall draw)
    { return draw.GetComponent(typeof(UnityEngine.Renderer)) as UnityEngine.Renderer; }
    private static void GeometryAndReuse()
    {
        using(Fixture fixture=new Fixture("small"))
        {
            Submit(fixture,fixture.head,new Streams(64,false,false,0,0),true,true);
            Submit(fixture,fixture.head,new Streams(64,true,true,0,8),false,true);
        }
        using(Fixture fixture=new Fixture("overflow"))
        {
            UIDrawCall[] first=Submit(fixture,fixture.head,new Streams(130000,true,true,0,0),true,false);
            Check("130000 vertices produce three draws",first.Length==3 && fixture.panel.drawCalls.Count==3);
            UIDrawCall[] shorter=Submit(fixture,fixture.head,new Streams(65000,false,false,0,0),true,false);
            Check("shrinking reuses surviving overflow draw",shorter.Length==2 && shorter[1]==first[1]);
            Check("surplus overflow draw destroyed and removed",first[2]==null && !fixture.panel.drawCalls.Contains(first[2]));
            UIDrawCall[] normals=Submit(fixture,fixture.head,new Streams(65000,true,false,0,0),true,false);
            Check("normals reenable without new draw",normals[1]==shorter[1]);
            UIDrawCall[] tangent=Submit(fixture,fixture.head,new Streams(65000,false,true,0,0),true,false);
            Check("tangents can change independently",tangent[1]==shorter[1]);
            Submit(fixture,fixture.head,new Streams(64,false,false,0,0),true,false);
            Check("small resubmission removes overflow",fixture.panel.drawCalls.Count==1 && shorter[1]==null && fixture.head!=null);
            Submit(fixture,fixture.head,new Streams(64,false,false,0,0),true,true);
        }
        using(Fixture fixture=new Fixture("large buffer"))
        {
            Submit(fixture,fixture.head,new Streams(64,true,true,0,70000),true,false);
            Check("large source capacity is normalized without overflow",fixture.panel.drawCalls.Count==1);
        }
        GC.Collect();GC.WaitForPendingFinalizers();
    }
    private static void MillionQuads()
    {
        using(Fixture fixture=new Fixture("million quads"))
        {
            UIDrawCall[] draws=Submit(fixture,fixture.head,new Streams(4000000,false,false,0,0),true,false);
            Check("one million quads retain all 4000000 vertices",draws.Length==62 && fixture.panel.drawCalls.Count==62);
        }
        GC.Collect();GC.WaitForPendingFinalizers();
    }
    private static void RetirementAndLifecycle()
    {
        using(Fixture fixture=new Fixture("retired live head"))
        {
            WeakReference retired=RetireWithLiveHead(fixture);
            GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();
            Check("disabled live head does not retain retired geometry",!retired.IsAlive);
            Check("retirement memory check keeps original head alive",fixture.head!=null);
        }
        using(Fixture fixture=new Fixture("retire"))
        {
            UIDrawCall[] one=Submit(fixture,fixture.head,new Streams(65000,false,false,0,0),true,false);
            UnityEngine.Material other=new UnityEngine.Material();other.name="other";
            UIDrawCall second=fixture.Head(other);
            UIDrawCall[] two=Submit(fixture,second,new Streams(65000,false,false,0,0),true,false);
            CIM2ObjectDisplayV1.Retire(fixture.panel,fixture.material);
            Check("retire leaves head for original Fill deletion",fixture.head!=null && fixture.panel.drawCalls.Contains(fixture.head));
            Check("retire destroys only matching overflow",one[1]==null && two[1]!=null && fixture.panel.drawCalls.Count==3);
            second.material=null;CIM2ObjectDisplayV1.Retire(fixture.panel,null);
            Check("null material can retire an emptied material group",two[1]==null && second!=null && fixture.panel.drawCalls.Count==2);
        }
        using(Fixture fixture=new Fixture("disabled component"))
        {
            UIDrawCall[] draws=Submit(fixture,fixture.head,new Streams(65000,false,false,0,0),true,false);
            CIM2ObjectDisplayV1 state=fixture.panel.GetComponent(typeof(CIM2ObjectDisplayV1)) as CIM2ObjectDisplayV1;
            state.enabled=false;CIM2ObjectDisplayV1.Sort(NGUITools.camera);
            Check("runtime component disable does not cancel native panel ownership",draws[1]!=null && fixture.panel.drawCalls.Count==2);
        }
        using(Fixture fixture=new Fixture("hidden panel"))
        {
            UIDrawCall[] draws=Submit(fixture,fixture.head,new Streams(65000,false,false,0,0),true,false);
            fixture.panel.gameObject.SetActive(false);CIM2ObjectDisplayV1.Sort(NGUITools.camera);
            Check("native hidden-panel cleanup removes all draws",fixture.panel.drawCalls.Count==0 && draws[0]==null && draws[1]==null);
        }
        using(Fixture fixture=new Fixture("disabled panel"))
        {
            UIDrawCall[] draws=Submit(fixture,fixture.head,new Streams(65000,false,false,0,0),true,false);
            fixture.panel.enabled=false;CIM2ObjectDisplayV1.Sort(NGUITools.camera);
            Check("native disabled-panel cleanup removes all draws",fixture.panel.drawCalls.Count==0 && draws[0]==null && draws[1]==null);
        }
        Fixture destroyed=new Fixture("destroyed panel");
        UIDrawCall[] dead=Submit(destroyed,destroyed.head,new Streams(65000,false,false,0,0),true,false);
        destroyed.Dispose();CIM2ObjectDisplayV1.Sort(NGUITools.camera);
        Check("destroyed panel and dead heads can be pruned safely",destroyed.panel==null && dead[0]==null && dead[1]==null);
    }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static WeakReference RetireWithLiveHead(Fixture fixture)
    {
        Submit(fixture,fixture.head,new Streams(65000,true,true,0,0),true,false);
        CIM2ObjectDisplayV1.Sort(NGUITools.camera);
        CIM2ObjectDisplayV1 state=fixture.panel.GetComponent(typeof(CIM2ObjectDisplayV1)) as CIM2ObjectDisplayV1;
        System.Collections.ArrayList groups=(System.Collections.ArrayList)typeof(CIM2ObjectDisplayV1).GetField("groups",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(state);
        WeakReference retired=new WeakReference(groups[0]);
        Renderer(fixture.head).enabled=false;
        Submit(fixture,fixture.head,new Streams(64,false,false,0,0),true,true);
        CIM2ObjectDisplayV1.Sort(NGUITools.camera);
        return retired;
    }
    private static void CheckConsecutive(string name,UIDrawCall[] draws)
    {
        int start=Renderer(draws[0]).sortingOrder;
        for(int i=0;i<draws.Length;i++)Check(name,Renderer(draws[i]).sortingOrder==start+i);
    }
    private static void Sorting()
    {
        using(Fixture near=new Fixture("aggregate near"))using(Fixture far=new Fixture("aggregate far"))
        {
            UIDrawCall[] a=Submit(near,near.head,new Streams(130000,false,false,1,0),true,false);
            UIDrawCall[] b=Submit(far,far.head,new Streams(130000,false,false,2,0),true,false);
            for(int c=1;c<a.Length;c++)
                Check("chunks preserve full source mesh culling bounds",Renderer(a[c]).bounds.center.z==Renderer(a[0]).bounds.center.z && Renderer(a[c]).bounds.size.z==Renderer(a[0]).bounds.size.z);
            CIM2ObjectDisplayV1.Sort(NGUITools.camera);
            CheckConsecutive("near group's chunks remain consecutive",a);
            CheckConsecutive("far group's chunks remain consecutive",b);
            Check("aggregate distance determines original source-group order",Renderer(b[b.Length-1]).sortingOrder<Renderer(a[0]).sortingOrder);
            Check("separate source groups retain separate aggregate bounds",Renderer(a[a.Length-1]).bounds.center.z<Renderer(b[0]).bounds.center.z);
            int first=Renderer(a[0]).sortingOrder;CIM2ObjectDisplayV1.Sort(NGUITools.camera);
            Check("repeated final sort does not drift",Renderer(a[0]).sortingOrder==first);
            UnityEngine.Renderer.orderWrites=0;
            MethodInfo allocationMethod=typeof(GC).GetMethod("GetAllocatedBytesForCurrentThread",BindingFlags.Public|BindingFlags.Static);
            Func<long> allocated=allocationMethod==null ? null : (Func<long>)Delegate.CreateDelegate(typeof(Func<long>),allocationMethod);
            long allocatedBefore=allocated==null ? 0 : allocated();
            for(int frame=0;frame<300;frame++)CIM2ObjectDisplayV1.Sort(NGUITools.camera);
            int stableWrites=UnityEngine.Renderer.orderWrites;
            long allocatedBytes=allocated==null ? -1 : allocated()-allocatedBefore;
            System.Console.WriteLine("stable sorting frames=300 draws=6 native-order-writes="+stableWrites);
            System.Console.WriteLine("steady-sort managed allocated bytes="+allocatedBytes+" (recording contracts, not native GPU)");
            Check("stable frames do not resubmit unchanged native sorting state",stableWrites==0);
            UnityEngine.Camera alternate=new UnityEngine.GameObject("alternate camera").AddComponent(typeof(UnityEngine.Camera)) as UnityEngine.Camera;
            UnityEngine.Vector3 sceneCenter=Renderer(a[0]).bounds.center;
            alternate.orthographic=false;alternate.transform.position=new UnityEngine.Vector3(sceneCenter.x,sceneCenter.y,50);
            CIM2ObjectDisplayV1.Sort(alternate);
            Check("reused records refresh distance for a second camera",Renderer(a[a.Length-1]).sortingOrder<Renderer(b[0]).sortingOrder);
            CIM2ObjectDisplayV1.Sort(NGUITools.camera);
            Check("second camera cannot contaminate original camera ordering",Renderer(b[b.Length-1]).sortingOrder<Renderer(a[0]).sortingOrder);
            near.material.renderQueue=2999;CIM2ObjectDisplayV1.Sort(NGUITools.camera);
            Check("material queue precedes distance",Renderer(a[a.Length-1]).sortingOrder<Renderer(b[0]).sortingOrder);
            near.material.renderQueue=3000;
            Renderer(near.head).sortingOrder=5;Renderer(far.head).sortingOrder=7;
            CIM2ObjectDisplayV1.Sort(NGUITools.camera);
            Check("original renderer order precedes distance",Renderer(a[a.Length-1]).sortingOrder<Renderer(b[0]).sortingOrder);
            UnityEngine.Component callback=NGUITools.camera.GetComponent(typeof(CIM2ObjectDisplayV1));
            Check("camera callback registered for split geometry",callback!=null);
            MethodInfo preCull=typeof(CIM2ObjectDisplayV1).GetMethod("OnPreCull",BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public);
            Check("camera callback is present",preCull!=null);
            preCull.Invoke(callback,null);CheckConsecutive("OnPreCull uses same final sorting",a);
            CIM2ObjectDisplayV1.Retire(near.panel,near.material);CIM2ObjectDisplayV1.Retire(far.panel,far.material);
            CIM2ObjectDisplayV1.Sort(NGUITools.camera);
            Check("sort restores original renderer order after overflow ends",Renderer(near.head).sortingOrder==5 && Renderer(far.head).sortingOrder==7);
        }
    }
    private static void BoundComparisons()
    {
        MethodInfo minimum=typeof(CIM2ObjectDisplayV1).GetMethod("MinBound",BindingFlags.Static|BindingFlags.NonPublic);
        MethodInfo maximum=typeof(CIM2ObjectDisplayV1).GetMethod("MaxBound",BindingFlags.Static|BindingFlags.NonPublic);
        float[] values=new float[50];values[1]=BitConverter.ToSingle(BitConverter.GetBytes(unchecked((int)0x80000000)),0);
        values[2]=float.NaN;values[3]=float.PositiveInfinity;values[4]=float.NegativeInfinity;
        values[5]=BitConverter.ToSingle(BitConverter.GetBytes(0x7fc12345),0);
        System.Random random=new System.Random(2908);for(int i=6;i<values.Length;i++)values[i]=BitConverter.ToSingle(BitConverter.GetBytes(random.Next()),0);
        bool equal=true;
        foreach(float left in values)foreach(float right in values)
        {
            float a=(float)minimum.Invoke(null,new object[]{left,right}),b=(float)maximum.Invoke(null,new object[]{left,right});
            equal&=BitConverter.ToInt32(BitConverter.GetBytes(a),0)==BitConverter.ToInt32(BitConverter.GetBytes(Math.Min(left,right)),0);
            equal&=BitConverter.ToInt32(BitConverter.GetBytes(b),0)==BitConverter.ToInt32(BitConverter.GetBytes(Math.Max(left,right)),0);
        }
        Check("5000 bounds min/max comparisons preserve bits, signed zero, infinity and NaN payloads",equal);
        MethodInfo aggregate=typeof(CIM2ObjectDisplayV1).GetMethod("AggregateBounds",BindingFlags.Static|BindingFlags.NonPublic);
        Check("aggregate bounds implementation available",aggregate!=null);
        bool aggregateEqual=true;
        for(int trial=0;trial<2000;trial++)
        {
            BetterList<UnityEngine.Vector3> vertices=new BetterList<UnityEngine.Vector3>();
            vertices.size=1+random.Next(32);vertices.buffer=new UnityEngine.Vector3[vertices.size+7];
            for(int i=0;i<vertices.size;i++)vertices.buffer[i]=new UnityEngine.Vector3(values[random.Next(values.Length)],values[random.Next(values.Length)],values[random.Next(values.Length)]);
            UnityEngine.Vector3 min=vertices.buffer[0],max=min;
            for(int i=1;i<vertices.size;i++)
            {
                UnityEngine.Vector3 p=vertices.buffer[i];
                min.x=Math.Min(min.x,p.x);min.y=Math.Min(min.y,p.y);min.z=Math.Min(min.z,p.z);
                max.x=Math.Max(max.x,p.x);max.y=Math.Max(max.y,p.y);max.z=Math.Max(max.z,p.z);
            }
            UnityEngine.Bounds expected=new UnityEngine.Bounds((min+max)*0.5f,max-min);
            UnityEngine.Bounds actual=(UnityEngine.Bounds)aggregate.Invoke(null,new object[]{vertices});
            float[] first={expected.center.x,expected.center.y,expected.center.z,expected.size.x,expected.size.y,expected.size.z};
            float[] second={actual.center.x,actual.center.y,actual.center.z,actual.size.x,actual.size.y,actual.size.z};
            for(int i=0;i<first.Length;i++)aggregateEqual&=BitConverter.ToInt32(BitConverter.GetBytes(first[i]),0)==BitConverter.ToInt32(BitConverter.GetBytes(second[i]),0);
        }
        Check("2000 aggregate bounds preserve exact center/extent bits and ignore spare capacity",aggregateEqual);
    }
    public static int Main(string[] args)
    {
        try
        {
            NGUITools.camera=new UnityEngine.GameObject("camera").AddComponent(typeof(UnityEngine.Camera)) as UnityEngine.Camera;
            string mode=args.Length==0 ? "all" : args[0];
            if(mode=="all" || mode=="geometry"){GeometryAndReuse();BoundComparisons();}
            if(mode=="all" || mode=="large")MillionQuads();
            if(mode=="all" || mode=="lifecycle")RetirementAndLifecycle();
            if(mode=="all" || mode=="sorting")Sorting();
            Check("known harness suite",mode=="all" || mode=="geometry" || mode=="large" || mode=="lifecycle" || mode=="sorting");
            System.Console.WriteLine("PASS object display recorded contracts suite="+mode+" checks="+checks+"; native rendering not exercised");
            return 0;
        }
        catch(Exception error) { System.Console.WriteLine("FAIL "+error);return 1; }
    }
}
