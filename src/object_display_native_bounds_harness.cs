using System;
using System.Reflection;
using UnityEngine;

class ObjectDisplayNativeBoundsHarness
{
    static bool Same(float a,float b)
    {return BitConverter.ToInt32(BitConverter.GetBytes(a),0)==BitConverter.ToInt32(BitConverter.GetBytes(b),0);}
    static void Main()
    {
        MethodInfo aggregate=typeof(CIM2ObjectDisplayV1).GetMethod("AggregateBounds",BindingFlags.Static|BindingFlags.NonPublic);
        System.Random random=new System.Random(29081);float[] values=new float[50];
        values[1]=BitConverter.ToSingle(BitConverter.GetBytes(unchecked((int)0x80000000)),0);
        values[2]=float.NaN;values[3]=float.PositiveInfinity;values[4]=float.NegativeInfinity;
        values[5]=BitConverter.ToSingle(BitConverter.GetBytes(0x7fc12345),0);
        for(int i=6;i<values.Length;i++)values[i]=BitConverter.ToSingle(BitConverter.GetBytes(random.Next()),0);
        for(int trial=0;trial<2000;trial++)
        {
            BetterList<Vector3> vertices=new BetterList<Vector3>();vertices.size=1+random.Next(32);vertices.buffer=new Vector3[vertices.size+7];
            for(int i=0;i<vertices.size;i++)vertices.buffer[i]=new Vector3(values[random.Next(50)],values[random.Next(50)],values[random.Next(50)]);
            Vector3 min=vertices.buffer[0],max=min;
            for(int i=1;i<vertices.size;i++)
            {
                Vector3 p=vertices.buffer[i];
                min.x=Math.Min(min.x,p.x);min.y=Math.Min(min.y,p.y);min.z=Math.Min(min.z,p.z);
                max.x=Math.Max(max.x,p.x);max.y=Math.Max(max.y,p.y);max.z=Math.Max(max.z,p.z);
            }
            Bounds expected=new Bounds((min+max)*0.5f,max-min),actual=(Bounds)aggregate.Invoke(null,new object[]{vertices});
            Vector3 a=expected.center,b=actual.center,c=expected.size,d=actual.size;
            if(!Same(a.x,b.x)||!Same(a.y,b.y)||!Same(a.z,b.z)||!Same(c.x,d.x)||!Same(c.y,d.y)||!Same(c.z,d.z))
                throw new Exception("Changed native Unity bounds bits at trial "+trial);
        }
        Console.WriteLine("PASS 2000 native Unity 4.3 bounds comparisons, including signed zero, NaN payloads and spare capacity");
    }
}
