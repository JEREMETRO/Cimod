using System;
using UnityEngine;

class HiDpiGeometryHarness
{
    static bool Same(float a,float b)
    {return BitConverter.ToInt32(BitConverter.GetBytes(a),0)==BitConverter.ToInt32(BitConverter.GetBytes(b),0);}
    static void Main()
    {
        System.Random random=new System.Random(7029);
        BetterList<Vector3> source=new BetterList<Vector3>();
        for(int i=0;i<2048;i++)source.Add(new Vector3((float)(random.NextDouble()*1000-500),
            (float)(random.NextDouble()*1000-500),(float)(random.NextDouble()*1000-500)));
        int checks=0;
        foreach(int count in new int[]{0,1,4,7,128,2048})
        for(int trial=0;trial<20;trial++)
        {
            source.size=count;
            Matrix4x4 matrix=new Matrix4x4();
            for(int index=0;index<16;index++)matrix[index]=(float)(random.NextDouble()*20-10);
            BetterList<Vector3> expected=new BetterList<Vector3>(),actual=new BetterList<Vector3>();
            // Existing output is retained, just as the native loop appends after
            // its caller has cleared the destination; the helper owns no Clear.
            expected.Add(new Vector3(1,2,3));actual.Add(new Vector3(1,2,3));
            foreach(Vector3 point in source)expected.Add(matrix.MultiplyPoint3x4(point));
            CIM2HiDpiV1.GeometryApplyVertices(source,actual,matrix);
            if(expected.size!=actual.size)throw new Exception("Changed vertex count");
            for(int index=0;index<expected.size;index++)
            {
                Vector3 a=expected.buffer[index],b=actual.buffer[index];
                if(!Same(a.x,b.x)||!Same(a.y,b.y)||!Same(a.z,b.z))throw new Exception("Changed vertex bits");
                checks++;
            }
        }
        System.Console.WriteLine("PASS "+checks+" native Unity vertex comparisons: empty/partial/full buffers, append order and bit-identical transforms");
    }
}
