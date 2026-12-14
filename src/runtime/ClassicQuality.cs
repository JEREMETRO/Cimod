using System;
using System.Threading;

namespace CIM2.Bus
{
    // The classic worker has one writer per action. Publication via the native
    // action monitor precedes either simulation-thread check of the completed job.
    public static class ClassicQuality
    {
        static readonly object Gate=new object();
        static readonly int[] Versions=new int[64], Keys=new int[64];
        static int next;
        public static void Begin(ref int[] reads)
        {
            // Retain earlier reads on retry: a superset can only cause a restart.
            if(reads==null)reads=new int[257];
        }
        public static int Key(ref int key)
        {
            int id=key;
            if(id==0)
            {
                int proposed=Interlocked.Increment(ref next);
                if(proposed<=0)return 0;
                int prior=Interlocked.CompareExchange(ref key,proposed,0);
                id=prior==0?proposed:prior;
            }
            return id;
        }
        public static void Read(ref int key,int[] reads)
        {
            if(reads==null)return;
            int id=Key(ref key);
            if(id==0){reads[256]=1;return;}
            reads[(id>>5)&255]|=1<<(id&31);
        }
        public static void Platform(object stop,int[] reads)
        {
            // Ordinary StopData.GetQuality reads only the prefab. A depot or an
            // unfamiliar provider may depend on live fleet changes.
            if(reads!=null && !(stop is StopData))reads[256]=1;
        }
        public static void Record(int before,int after,int key,uint length,uint newLength,uint cost,uint newCost)
        {
            if(before<0 || after<=0 || after!=before+1 || key<=0 || length!=newLength || cost!=newCost)return;
            int slot=after&63;
            lock(Gate){Keys[slot]=key;Versions[slot]=after;}
        }
        public static int Compare(int current,int previous,int complete,int[] reads)
        {
            // Only the single owner in TryBatch and the post-publication Poll
            // invoke Stale. Never advance the base generation. A later read of
            // an edited edge forces a reset even if an earlier slice continued.
            if(current==previous || (complete!=0 && complete!=1) || reads==null || reads[256]!=0 ||
                previous<0 || current<=previous || current-previous>64)return current;
            lock(Gate)
            {
                for(int v=current;v>previous;v--)
                {
                    if(Versions[v&63]!=v)return current;
                    int key=Keys[v&63];
                    if((reads[(key>>5)&255]&(1<<(key&31)))!=0)return current;
                }
            }
            return previous;
        }
    }
}
