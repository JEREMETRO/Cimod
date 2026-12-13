using System;
using System.Collections;
using UnityEngine;

// Fill has already applied visibility, widget order, transforms and HUD UVs.
// Split its completed quad stream; the native panel still owns every drawcall.
public sealed class CIM2ObjectDisplayV1 : MonoBehaviour
{
    public const int MaxVertices = 64996;
    private static ArrayList panels = new ArrayList();
    private static ArrayList ordered = new ArrayList();
    private UIPanel panel;
    private Camera sortCamera;
    private ArrayList groups = new ArrayList();
    private Hashtable orders = new Hashtable();
    private ArrayList deadOrders = new ArrayList();

    private sealed class Chunk
    {
        public UIDrawCall draw;
        public BetterList<Vector3> verts, norms;
        public BetterList<Vector4> tans;
        public BetterList<Vector2> uvs;
        public BetterList<Color> cols;
    }
    private sealed class Group
    {
        public UIDrawCall head;
        public ArrayList chunks = new ArrayList();
        public Vector3 center;
    }
    private sealed class Order
    {
        public Renderer renderer;
        public int original, assigned;
        public bool written;
        // Owned by this renderer's lifetime record; never pool destroyed heads.
        public SortUnit unit;
    }
    private sealed class SortUnit
    {
        public CIM2ObjectDisplayV1 state;
        public UIDrawCall head;
        public Group group;
        public int order, queue, sequence;
        public float distance;
    }

    public static void Register(UIPanel value)
    {
        State(value);
    }
    private static CIM2ObjectDisplayV1 State(UIPanel value)
    {
        CIM2ObjectDisplayV1 state = value.GetComponent(typeof(CIM2ObjectDisplayV1)) as CIM2ObjectDisplayV1;
        if (state == null)
        {
            state = value.gameObject.AddComponent(typeof(CIM2ObjectDisplayV1)) as CIM2ObjectDisplayV1;
        }
        if (state.panel == null) { state.panel = value; panels.Add(new WeakReference(state)); }
        return state;
    }
    private Group Find(UIDrawCall head)
    {
        for (int i = groups.Count - 1; i >= 0; --i)
        {
            Group group = (Group)groups[i];
            if (group.head == null) { RemoveExtra(this, group, 0); groups.RemoveAt(i); continue; }
            if (group.head == head) return group;
        }
        return null;
    }
    private static void RemoveExtra(CIM2ObjectDisplayV1 state, Group group, int keep)
    {
        while (group.chunks.Count > keep)
        {
            Chunk chunk = (Chunk)group.chunks[group.chunks.Count - 1];
            group.chunks.RemoveAt(group.chunks.Count - 1);
            if (chunk.draw != null && chunk.draw != group.head)
            {
                state.panel.drawCalls.Remove(chunk.draw);
                UnityEngine.Object.DestroyImmediate(chunk.draw.gameObject);
            }
        }
    }
    public static void Retire(UIPanel value, Material material)
    {
        CIM2ObjectDisplayV1 state = value.GetComponent(typeof(CIM2ObjectDisplayV1)) as CIM2ObjectDisplayV1;
        if (state == null) return;
        for (int i = state.groups.Count - 1; i >= 0; --i)
        {
            Group group = (Group)state.groups[i];
            if (group.head == null || group.head.material == material)
            {
                RemoveExtra(state, group, 1);
                state.groups.RemoveAt(i);
            }
        }
    }
    private static bool Valid3(BetterList<Vector3> value, int count)
    {
        return value == null || (value.size == count && value.buffer != null && value.buffer.Length >= count);
    }
    private static bool Exact(BetterList<Vector3> v, BetterList<Vector3> n, BetterList<Vector4> t,
                              BetterList<Vector2> u, BetterList<Color> c)
    {
        int capacity = v.buffer.Length;
        return capacity < 65000 && u.buffer.Length == capacity && c.buffer.Length == capacity &&
               (n == null || n.buffer.Length == capacity) && (t == null || t.buffer.Length == capacity);
    }
    private static void Copy(Chunk chunk, BetterList<Vector3> v, BetterList<Vector3> n,
                             BetterList<Vector4> t, BetterList<Vector2> u, BetterList<Color> c,
                             int offset, int count)
    {
        if (chunk.verts == null || chunk.verts.size != count)
        {
            chunk.verts = new BetterList<Vector3>(); chunk.verts.buffer = new Vector3[count]; chunk.verts.size = count;
            chunk.uvs = new BetterList<Vector2>(); chunk.uvs.buffer = new Vector2[count]; chunk.uvs.size = count;
            chunk.cols = new BetterList<Color>(); chunk.cols.buffer = new Color[count]; chunk.cols.size = count;
            chunk.norms = null; chunk.tans = null;
        }
        if (n != null && chunk.norms == null)
        { chunk.norms = new BetterList<Vector3>(); chunk.norms.buffer = new Vector3[count]; chunk.norms.size = count; }
        if (t != null && chunk.tans == null)
        { chunk.tans = new BetterList<Vector4>(); chunk.tans.buffer = new Vector4[count]; chunk.tans.size = count; }
        Array.Copy(v.buffer, offset, chunk.verts.buffer, 0, count);
        Array.Copy(u.buffer, offset, chunk.uvs.buffer, 0, count);
        Array.Copy(c.buffer, offset, chunk.cols.buffer, 0, count);
        if (n != null) Array.Copy(n.buffer, offset, chunk.norms.buffer, 0, count);
        if (t != null) Array.Copy(t.buffer, offset, chunk.tans.buffer, 0, count);
    }
    public static void Submit(UIDrawCall head, BetterList<Vector3> verts, BetterList<Vector3> norms,
                               BetterList<Vector4> tans, BetterList<Vector2> uvs, BetterList<Color> cols,
                               UIPanel value)
    {
        CIM2ObjectDisplayV1 state = State(value);
        Group group = state.Find(head);
        int count = verts.size;
        bool valid = count > 0 && count % 4 == 0 && Valid3(verts, count) && Valid3(norms, count) &&
                     uvs != null && cols != null && uvs.size == count && cols.size == count &&
                     uvs.buffer != null && cols.buffer != null && uvs.buffer.Length >= count && cols.buffer.Length >= count &&
                     (tans == null || (tans.size == count && tans.buffer != null && tans.buffer.Length >= count));
        if (!valid || (count < 65000 && Exact(verts, norms, tans, uvs, cols)))
        {
            if (group != null) { RemoveExtra(state, group, 1); state.groups.Remove(group); }
            head.Set(verts, norms, tans, uvs, cols);
            return;
        }
        if (group == null) { group = new Group(); group.head = head; state.groups.Add(group); }
        int needed = 1 + (count - 1) / MaxVertices;
        RemoveExtra(state, group, needed);
        Vector3 min = verts.buffer[0], max = min;
        for (int i = 1; i < count; ++i)
        {
            Vector3 point = verts.buffer[i];
            min.x = Math.Min(min.x, point.x); min.y = Math.Min(min.y, point.y); min.z = Math.Min(min.z, point.z);
            max.x = Math.Max(max.x, point.x); max.y = Math.Max(max.y, point.y); max.z = Math.Max(max.z, point.z);
        }
        group.center = (min + max) * 0.5f;
        Bounds aggregateBounds = new Bounds(group.center, max - min);
        for (int index = 0, offset = 0; index < needed; ++index)
        {
            if (index == group.chunks.Count)
            {
                Chunk created = new Chunk();
                if (index == 0) created.draw = head;
                else
                {
                    GameObject obj = new GameObject("_UIDrawCall [" + head.material.name + "]");
                    obj.hideFlags = (HideFlags)13; obj.layer = value.gameObject.layer;
                    created.draw = obj.AddComponent(typeof(UIDrawCall)) as UIDrawCall;
                    created.draw.material = head.material;
                    value.drawCalls.Add(created.draw);
                }
                group.chunks.Add(created);
            }
            Chunk chunk = (Chunk)group.chunks[index];
            int length = Math.Min(MaxVertices, count - offset);
            Copy(chunk, verts, norms, tans, uvs, cols, offset, length);
            chunk.draw.depthPass = head.depthPass;
            chunk.draw.Set(chunk.verts, norms == null ? null : chunk.norms,
                           tans == null ? null : chunk.tans, chunk.uvs, chunk.cols);
            // HUD shaders expand anchors in screen space. Preserve the source
            // mesh's culling extent rather than introducing per-slice culling.
            MeshFilter filter = chunk.draw.GetComponent(typeof(MeshFilter)) as MeshFilter;
            if (filter != null && filter.sharedMesh != null) filter.sharedMesh.bounds = aggregateBounds;
            offset += length;
        }
        if (needed > 1)
        {
            Camera target = NGUITools.FindCameraForLayer(value.gameObject.layer);
            if (target != null)
            {
                CIM2ObjectDisplayV1 sorter = target.GetComponent(typeof(CIM2ObjectDisplayV1)) as CIM2ObjectDisplayV1;
                if (sorter == null) sorter = target.gameObject.AddComponent(typeof(CIM2ObjectDisplayV1)) as CIM2ObjectDisplayV1;
                sorter.sortCamera = target;
            }
        }
    }
    private Order Track(Renderer renderer)
    {
        Order record = orders[renderer] as Order;
        if (record == null)
        { record = new Order(); record.renderer = renderer; record.original = renderer.sortingOrder; orders[renderer] = record; }
        else if (record.written && renderer.sortingOrder != record.assigned)
            record.original = renderer.sortingOrder;
        return record;
    }
    private static int Compare(SortUnit a, SortUnit b)
    {
        int result = a.queue.CompareTo(b.queue);
        if (result == 0) result = a.order.CompareTo(b.order);
        if (result == 0) result = b.distance.CompareTo(a.distance);
        if (result == 0) result = a.sequence.CompareTo(b.sequence);
        return result;
    }
    // One final owner runs after panel/HiDPI LateUpdate. A source batch keeps
    // its aggregate distance; chunks expand consecutively within that unit.
    public static void Sort(Camera target)
    {
        ordered.Clear(); bool split = false;
        for (int p = panels.Count - 1; p >= 0; --p)
        {
            CIM2ObjectDisplayV1 state = ((WeakReference)panels[p]).Target as CIM2ObjectDisplayV1;
            if (state == null || state.panel == null) { panels.RemoveAt(p); continue; }
            state.Find(null);
            state.deadOrders.Clear();
            foreach (DictionaryEntry entry in state.orders)
                if (((Order)entry.Value).renderer == null) state.deadOrders.Add(entry.Key);
            for (int i = 0; i < state.deadOrders.Count; ++i) state.orders.Remove(state.deadOrders[i]);
            state.deadOrders.Clear();
            UIPanel value = state.panel;
            if (!value.enabled || !value.gameObject.activeInHierarchy || (target.cullingMask & (1 << value.gameObject.layer)) == 0) continue;
            for (int d = 0; d < value.drawCalls.Count; ++d)
            {
                UIDrawCall draw = value.drawCalls[d];
                if (draw == null || draw.material == null) continue;
                bool extra = false;
                for (int g = 0; g < state.groups.Count && !extra; ++g)
                {
                    Group candidate = (Group)state.groups[g];
                    for (int c = 1; c < candidate.chunks.Count; ++c)
                        if (((Chunk)candidate.chunks[c]).draw == draw) { extra = true; break; }
                }
                if (extra) continue;
                Renderer renderer = draw.GetComponent(typeof(Renderer)) as Renderer;
                if (renderer == null || !renderer.enabled || !draw.gameObject.activeInHierarchy) continue;
                Group group = state.Find(draw);
                Vector3 center = group == null ? renderer.bounds.center : draw.transform.TransformPoint(group.center);
                Order sourceOrder = state.Track(renderer);
                SortUnit unit = sourceOrder.unit;
                if (unit == null) { unit = new SortUnit(); sourceOrder.unit = unit; }
                unit.state = state; unit.head = draw; unit.group = group;
                unit.queue = draw.material.renderQueue; unit.order = sourceOrder.original;
                unit.distance = target.orthographic ? target.WorldToScreenPoint(center).z : Vector3.Distance(target.transform.position, center);
                unit.sequence = ordered.Count; ordered.Add(unit);
                if (group != null && group.chunks.Count > 1) split = true;
            }
        }
        for (int i = 1; i < ordered.Count; ++i)
        {
            SortUnit unit = (SortUnit)ordered[i]; int j = i;
            while (j > 0 && Compare((SortUnit)ordered[j - 1], unit) > 0) { ordered[j] = ordered[j - 1]; --j; }
            ordered[j] = unit;
        }
        int next = -32768;
        for (int i = 0; i < ordered.Count; ++i)
        {
            SortUnit unit = (SortUnit)ordered[i];
            int count = unit.group == null ? 1 : unit.group.chunks.Count;
            for (int c = 0; c < count; ++c)
            {
                UIDrawCall draw = unit.group == null ? unit.head : ((Chunk)unit.group.chunks[c]).draw;
                if (draw == null) continue;
                Renderer renderer = draw.GetComponent(typeof(Renderer)) as Renderer;
                if (renderer == null) continue;
                Order record = unit.state.Track(renderer);
                if (split)
                {
                    record.assigned = Math.Min(32767, next++);
                    if (renderer.sortingOrder != record.assigned) renderer.sortingOrder = record.assigned;
                    record.written = true;
                }
                else if (record.written)
                {
                    if (renderer.sortingOrder != record.original) renderer.sortingOrder = record.original;
                    record.written = false;
                }
            }
            // Reuse only the record, not retired geometry or scene references.
            // A still-live disabled head may never enter the next scan again.
            unit.state = null; unit.head = null; unit.group = null;
        }
        ordered.Clear();
    }
    private void OnPreCull() { if (sortCamera != null) Sort(sortCamera); }
}
