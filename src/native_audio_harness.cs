using System;
using System.IO;
using System.Runtime.InteropServices;

// Execute the exact comparison block copied from a Player in an isolated process.
class NativeAudioHarness
{
    [DllImport("kernel32", SetLastError=true)] static extern IntPtr VirtualAlloc(IntPtr at, UIntPtr size, uint allocation, uint protection);
    [DllImport("kernel32", SetLastError=true)] static extern bool VirtualFree(IntPtr at, UIntPtr size, uint kind);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate ulong Compare(IntPtr input);
    static byte[] Hex(string value) { string s=value.Replace(" ", ""); byte[] b=new byte[s.Length/2]; for(int i=0;i<b.Length;i++)b[i]=Convert.ToByte(s.Substring(i*2,2),16);return b; }
    static int Offset(byte[] pe,int rva)
    {
        int header=BitConverter.ToInt32(pe,60),count=BitConverter.ToUInt16(pe,header+6),first=header+24+BitConverter.ToUInt16(pe,header+20);
        for(int i=0;i<count;i++){int q=first+i*40,start=BitConverter.ToInt32(pe,q+12),size=BitConverter.ToInt32(pe,q+16);if(start<=rva&&rva<start+size)return BitConverter.ToInt32(pe,q+20)+rva-start;}
        throw new Exception("RVA outside Player sections");
    }
    static int Main(string[] args)
    {
        byte[] pe=File.ReadAllBytes(args[0]);bool x64=IntPtr.Size==8;int rva=x64?0x797a0c:0x565857,length=x64?45:42;
        byte[] prefix=Hex(x64?
            "55 56 57 4154 4883ec60 488d6c2440 488b01 488945cf 448b5108 418bf2 4531e4 448a490c 488d7920":
            "55 53 56 57 81ec00030000 8b8c2414030000 8bec 83c560 8b01 8b5104 8b5908 895df8 8bfb c745e000000000 8a590c 885dff 8d7120");
        byte[] suffix=Hex(x64?"8bc6 418bd4 48c1e220 480bc2 4883c460 415c 5f 5e 5d c3":"8bc7 8b55e0 81c400030000 5f 5e 5b 5d c3");
        byte[] code=new byte[prefix.Length+length+suffix.Length];Array.Copy(prefix,code,prefix.Length);Array.Copy(pe,Offset(pe,rva),code,prefix.Length,length);Array.Copy(suffix,0,code,prefix.Length+length,suffix.Length);
        IntPtr memory=VirtualAlloc(IntPtr.Zero,(UIntPtr)code.Length,0x3000,0x40);if(memory==IntPtr.Zero)throw new Exception("VirtualAlloc "+Marshal.GetLastWin32Error());
        IntPtr input=Marshal.AllocHGlobal(1024);
        try
        {
            Marshal.Copy(code,0,memory,code.Length);Compare compare=(Compare)Marshal.GetDelegateForFunctionPointer(memory,typeof(Compare));
            ulong[] quotients={0,1,2048,2049,0xffffffffUL,0x100000000UL,0x100000001UL,0x1c00000000UL,0x7fffffffffffffffUL,1,1,0,1,1,2,0xffffffffUL,0x100000000UL,0x8000000000000000UL,0xffffffffffffffffUL};
            uint[] remaining={2048,2048,2048,2048,2048,2048,2048,2048,2048,2048,2048,0,0,1,1,0xffffffffU,0xffffffffU,2048,2048};
            for(int i=0;i<quotients.Length;i++)
            {
                Marshal.Copy(new byte[1024],0,input,1024);Marshal.WriteInt64(input,0,unchecked((long)quotients[i]));Marshal.WriteInt32(input,8,unchecked((int)remaining[i]));
                if(i==9||i==10)Marshal.WriteByte(input,12,1);
                Marshal.WriteIntPtr(input,32+(x64?0x1d0:0x13c),new IntPtr(input.ToInt64()+512));
                if(i==10)Marshal.WriteIntPtr(input,512+(x64?0xd0:0xa0),new IntPtr(1));
                ulong result=compare(input);Console.WriteLine(i+","+(uint)result+","+(uint)(result>>32));
            }
            return 0;
        }
        finally{Marshal.FreeHGlobal(input);VirtualFree(memory,UIntPtr.Zero,0x8000);}
    }
}
