using System;
using System.IO;
using System.Text;
using System.Collections.Generic;
using Mono.Cecil;

internal static class HiDpiNativeIntegrity {
    static IEnumerable<TypeDefinition> Walk(IEnumerable<TypeDefinition> types) {
        foreach(TypeDefinition t in types) { yield return t; foreach(TypeDefinition n in Walk(t.NestedTypes)) yield return n; }
    }
    static string Method(MethodDefinition m) {
        StringBuilder b=new StringBuilder();
        b.Append(m.FullName).Append('|').Append((int)m.Attributes).Append('|').Append((int)m.ImplAttributes);
        if(m.HasBody) {
            b.Append('|').Append(m.Body.InitLocals);
            foreach(var v in m.Body.Variables)b.Append('|').Append(v.VariableType.FullName);
            foreach(var i in m.Body.Instructions)b.Append('\n').Append(i.ToString());
            foreach(var e in m.Body.ExceptionHandlers)b.Append('|').Append(e.HandlerType).Append(':').Append(e.TryStart).Append(':').Append(e.TryEnd).Append(':').Append(e.HandlerStart).Append(':').Append(e.HandlerEnd).Append(':').Append(e.FilterStart).Append(':').Append(e.CatchType);
        }
        return b.ToString();
    }
    public static int Main(string[] args) {
        try {
            HashSet<string> allowed=new HashSet<string>(File.ReadAllLines(args[2]));
            using(AssemblyDefinition before=AssemblyDefinition.ReadAssembly(args[0]))
            using(AssemblyDefinition after=AssemblyDefinition.ReadAssembly(args[1])) {
                Dictionary<string,TypeDefinition> types=new Dictionary<string,TypeDefinition>();
                foreach(TypeDefinition t in Walk(after.MainModule.Types))types.Add(t.FullName,t);
                int checkedMethods=0,checkedFields=0,ownChanges=0;
                foreach(TypeDefinition t in Walk(before.MainModule.Types)) {
                    TypeDefinition found;
                    if(!types.TryGetValue(t.FullName,out found) || t.Attributes!=found.Attributes)throw new Exception("Native type changed: "+t.FullName);
                    Dictionary<string,FieldDefinition> fields=new Dictionary<string,FieldDefinition>();
                    foreach(var f in found.Fields)fields.Add(f.FullName,f);
                    if(fields.Count!=t.Fields.Count)throw new Exception("Native fields added: "+t.FullName);
                    foreach(var f in t.Fields) {
                        FieldDefinition next;
                        if(!fields.TryGetValue(f.FullName,out next) || f.Attributes!=next.Attributes)throw new Exception("Native field changed: "+f.FullName);
                        checkedFields++;
                    }
                    Dictionary<string,MethodDefinition> methods=new Dictionary<string,MethodDefinition>();
                    foreach(var m in found.Methods)methods.Add(m.FullName,m);
                    HashSet<string> originalMethods=new HashSet<string>();
                    foreach(var m in t.Methods) {
                        originalMethods.Add(m.FullName);
                        MethodDefinition next;
                        if(!methods.TryGetValue(m.FullName,out next))throw new Exception("Native method removed: "+m.FullName);
                        bool equal=Method(m)==Method(next);
                        if(allowed.Contains(m.FullName)) { if(!equal)ownChanges++; }
                        else { if(!equal)throw new Exception("Unrelated native IL/metadata changed: "+m.FullName); checkedMethods++; }
                    }
                    foreach(var m in found.Methods)if(!originalMethods.Contains(m.FullName)) {
                        if(!allowed.Contains(m.FullName))throw new Exception("Unrelated native method added: "+m.FullName);
                        ownChanges++;
                    }
                }
                if(ownChanges!=allowed.Count)throw new Exception("HiDPI target change set differs: "+ownChanges+"/"+allowed.Count);
                Console.WriteLine("PASS unchanged native methods="+checkedMethods+" fields="+checkedFields+" explicit HiDPI methods="+ownChanges);
            }
            return 0;
        } catch(Exception error) {Console.WriteLine(error.ToString());return 1;}
    }
}
