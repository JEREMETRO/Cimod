using System;
using System.Collections.Generic;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace CIM2ModifierInspection
{
    // Modifier-only acceleration. Each call scans the supplied current module.
    // The Python validators still verify every returned candidate in detail.
    public static class ManagedScan
    {
        private static bool Matches(object value, string[] needles)
        {
            if(value==null)return false;
            string text=value.ToString();
            foreach(string needle in needles)
                if(text.IndexOf(needle,StringComparison.Ordinal)>=0)return true;
            return false;
        }

        private static IEnumerable<TypeDefinition> Types(IEnumerable<TypeDefinition> types)
        {
            foreach(TypeDefinition type in types)
            {
                yield return type;
                foreach(TypeDefinition child in Types(type.NestedTypes))yield return child;
            }
        }

        public static MethodDefinition[] Candidates(ModuleDefinition module,string[] needles)
        {
            List<MethodDefinition> result=new List<MethodDefinition>();
            foreach(TypeDefinition type in Types(module.Types))
                foreach(MethodDefinition method in type.Methods)
                    if(Contains(method,needles))result.Add(method);
            return result.ToArray();
        }

        private static bool Contains(MethodDefinition method,string[] needles)
        {
            if(Matches(method.ReturnType,needles))return true;
            foreach(ParameterDefinition parameter in method.Parameters)
                if(Matches(parameter.ParameterType,needles))return true;
            if(!method.HasBody)return false;
            foreach(VariableDefinition variable in method.Body.Variables)
                if(Matches(variable.VariableType,needles))return true;
            foreach(Mono.Cecil.Cil.ExceptionHandler handler in method.Body.ExceptionHandlers)
                if(Matches(handler.CatchType,needles))return true;
            foreach(Mono.Cecil.Cil.Instruction instruction in method.Body.Instructions)
                if(Matches(instruction.Operand,needles))return true;
            return false;
        }
    }
}
