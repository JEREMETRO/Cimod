using System;
using System.IO;
using System.Text;
using System.Security.Cryptography;
using CIM2.Bus;

public static class BusSaveCarrierHarness
{
    static readonly byte[] Signature = Encoding.ASCII.GetBytes("CIM2BUSSAVE00001");
    static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }
    static bool Equal(byte[] first, byte[] second)
    {
        if (first == null || second == null || first.Length != second.Length) return false;
        for (int i = 0; i < first.Length; i++) if (first[i] != second[i]) return false;
        return true;
    }
    static MemoryStream Make(byte[] bytes)
    {
        MemoryStream result = new MemoryStream();
        result.Write(bytes, 0, bytes.Length);
        return result;
    }
    static byte[] Expected(byte[] prefix, byte[] payload)
    {
        using (MemoryStream output = Make(prefix))
        using (SHA256 hash = SHA256.Create())
        {
            BinaryWriter writer = new BinaryWriter(output);
            writer.Write(payload);
            writer.Write((long)payload.Length);
            writer.Write(hash.ComputeHash(payload));
            writer.Write(Signature);
            return output.ToArray();
        }
    }
    sealed class ShortReads : MemoryStream
    {
        public ShortReads(byte[] contents) : base(contents) {}
        public override int Read(byte[] buffer, int offset, int count)
        {
            return base.Read(buffer,offset,Math.Min(count,3));
        }
    }
    sealed class NoSeek : MemoryStream
    {
        public override bool CanSeek { get { return false; } }
    }
    sealed class FailOnce : MemoryStream
    {
        public bool FailNextWrite;
        public override void Write(byte[] buffer, int offset, int count)
        {
            if (!FailNextWrite) { base.Write(buffer,offset,count); return; }
            FailNextWrite=false;
            if (count>0) base.Write(buffer,offset,1);
            throw new IOException("test partial write");
        }
    }
    static void CheckFailure(Stream stream, bool malformed, string message)
    {
        byte[] value;
        string error;
        Check(!SaveCarrier.TryRead(stream, out value, out error) && value == null, message);
        Check(malformed == !String.IsNullOrEmpty(error), "error kind: " + message);
    }
    static void Main(string[] args)
    {
        if (args.Length == 2)
        {
            using (FileStream input = File.OpenRead(args[0]))
            using (FileStream output = File.Create(args[1]))
            {
                byte[] buf = new byte[65536];
                int read;
                while ((read=input.Read(buf,0,buf.Length))>0) output.Write(buf,0,read);
                SaveCarrier.Write(output,Encoding.ASCII.GetBytes("test-city-carrier"));
            }
            return;
        }
        Check(Signature.Length == 16, "16-byte signature");
        byte[] prefix = Encoding.ASCII.GetBytes("native stream and third party data");
        byte[] first = Encoding.ASCII.GetBytes("weekday rule and buses");
        byte[] second = Encoding.ASCII.GetBytes("new");
        byte[] value;
        string error;
        using (MemoryStream main = Make(prefix))
        {
            main.Position = 5;
            CheckFailure(main,false,"old save");
            Check(main.Position == 5, "not-found restore");
            SaveCarrier.Write(main,first);
            Check(Equal(main.ToArray(),Expected(prefix,first)), "wire format and preserved suffix");
            SaveCarrier.Write(main,first);
            Check(Equal(main.ToArray(),Expected(prefix,first)), "idempotent rewrite");
            SaveCarrier.Write(main,second);
            Check(Equal(main.ToArray(),Expected(prefix,second)), "shorter overwrite");
            SaveCarrier.Write(main,new byte[0]);
            Check(Equal(main.ToArray(),Expected(prefix,new byte[0])), "empty payload");
            SaveCarrier.Write(main,first);
            Check(Equal(main.ToArray(),Expected(prefix,first)), "longer overwrite");
        }
        using (Stream slow = new ShortReads(Expected(prefix,first)))
        {
            slow.Position=slow.Length;
            Check(SaveCarrier.TryRead(slow,out value,out error) && error==null && Equal(first,value),"short reads");
            Check(slow.Position==slow.Length,"inflate read-ahead EOF restored");
        }
        byte[] wire=Expected(prefix,first);
        wire[prefix.Length] ^= 1;
        using (MemoryStream bad=Make(wire))
        {
            bad.Position=2;
            CheckFailure(bad,true,"checksum"); Check(bad.Position==2,"corrupt restore");
            bool threw=false;
            try { SaveCarrier.Write(bad,second); } catch (IOException) { threw=true; }
            Check(threw && Equal(wire,bad.ToArray()),"corrupt carrier is preserved");
        }
        foreach (long badLength in new long[] {-1, 1024, 64L * 1024 * 1024 + 1})
        {
            wire=Expected(prefix,first);
            Array.Copy(BitConverter.GetBytes(badLength),0,wire,wire.Length-56,8);
            using (MemoryStream invalid=Make(wire)) CheckFailure(invalid,true,"length " + badLength);
        }
        using (MemoryStream cut=Make(Signature)) CheckFailure(cut,true,"truncated footer fields");
        wire=Expected(prefix,first);
        using (MemoryStream cut=Make(wire))
        {
            cut.SetLength(wire.Length-1);
            CheckFailure(cut,true,"truncated final signature");
        }
        using (MemoryStream empty=new MemoryStream()) CheckFailure(empty,false,"empty legacy");
        using (NoSeek unsupported=new NoSeek()) CheckFailure(unsupported,true,"seek required");
        CheckFailure(null,true,"null stream");
        using (FailOnce interrupted=new FailOnce())
        {
            interrupted.Write(prefix,0,prefix.Length);
            SaveCarrier.Write(interrupted,first);
            interrupted.Position=3;
            interrupted.FailNextWrite=true;
            bool failed=false;
            try { SaveCarrier.Write(interrupted,second); } catch (IOException) {failed=true;}
            Check(failed && Equal(interrupted.ToArray(),Expected(prefix,first)) && interrupted.Position==3,
                  "failed replacement recovers previous footer and cursor");
            SaveCarrier.Write(interrupted,second);
            Check(Equal(interrupted.ToArray(),Expected(prefix,second)),"retry after interruption");
        }
        Console.WriteLine("PASS 16-byte magic, little-endian length, SHA256, append/replace, read-ahead, short reads, missing/corrupt/truncated/oversize");
    }
}
