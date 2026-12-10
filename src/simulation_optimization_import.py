"""Import one reviewed helper and its nested types against native contracts."""
def merge_helper(module, template, helper_name):
    from System import Array, SByte, Int32, Int64, Single, Double
    from Mono.Cecil import (TypeDefinition,MethodDefinition,FieldDefinition,ParameterDefinition,
        TypeReference,MethodReference,FieldReference,ArrayType,ByReferenceType,GenericInstanceType,GenericParameter,InterfaceImplementation,RequiredModifierType,OptionalModifierType,CustomAttribute,
        MethodAttributes,FieldAttributes)
    from Mono.Cecil.Cil import Instruction,OpCodes,VariableDefinition,ExceptionHandler
    def walk(ts):
        for t in ts:
            yield t
            yield from walk(t.NestedTypes)
    types={str(t.FullName):t for t in walk(module.Types)}
    if helper_name in types:raise RuntimeError('修复组件重复。'+helper_name)
    source=next(t for t in template.MainModule.Types if str(t.FullName)==helper_name)
    mapping={};access=[]
    def declare(t,parent=None):
        n=TypeDefinition(t.Namespace,t.Name,t.Attributes,module.TypeSystem.Object)
        (module.Types if parent is None else parent.NestedTypes).Add(n)
        mapping[t]=n;types[str(t.FullName)]=n
        for child in t.NestedTypes:declare(child,n)
    declare(source)
    scopes={str(x.Name):x for x in module.AssemblyReferences}
    def typ(t):
        if isinstance(t,RequiredModifierType):return RequiredModifierType(typ(t.ModifierType),typ(t.ElementType))
        if isinstance(t,OptionalModifierType):return OptionalModifierType(typ(t.ModifierType),typ(t.ElementType))
        if isinstance(t,GenericInstanceType):
            result=GenericInstanceType(typ(t.ElementType))
            for arg in t.GenericArguments:result.GenericArguments.Add(typ(arg))
            return result
        if isinstance(t,GenericParameter):return t
        if isinstance(t,ArrayType):return ArrayType(typ(t.ElementType),t.Rank)
        if isinstance(t,ByReferenceType):return ByReferenceType(typ(t.ElementType))
        if str(t.FullName) in types:return types[str(t.FullName)]
        primitive=getattr(module.TypeSystem,str(t.MetadataType),None)
        if primitive is not None:return primitive
        scope=str(getattr(t.Scope,'Name',''))
        if scope=='mscorlib' or scope in scopes:
            result=TypeReference(t.Namespace,t.Name,module,module.TypeSystem.CoreLibrary if scope=='mscorlib' else scopes[scope],t.IsValueType)
            if t.DeclaringType is not None:result.DeclaringType=typ(t.DeclaringType)
            return result
        return module.ImportReference(t)
    for t in walk([source]):
        nt=mapping[t];nt.BaseType=typ(t.BaseType)
        for interface in t.Interfaces:nt.Interfaces.Add(InterfaceImplementation(typ(interface.InterfaceType)))
        for f in t.Fields:
            nf=FieldDefinition(f.Name,f.Attributes,typ(f.FieldType));nt.Fields.Add(nf);mapping[f]=nf
            for attribute in f.CustomAttributes:
                if str(attribute.AttributeType.FullName)!='System.ThreadStaticAttribute':raise RuntimeError('Unsupported simulation field attribute')
                nf.CustomAttributes.Add(CustomAttribute(module.ImportReference(attribute.Constructor)))
            if f.HasConstant:
                nf.Constant=Int64(f.Constant) if str(f.FieldType.FullName)=='System.Int64' else (f.Constant if isinstance(f.Constant,str) else Int32(f.Constant))
        for m in t.Methods:
            nm=MethodDefinition(m.Name,m.Attributes,typ(m.ReturnType));nt.Methods.Add(nm);mapping[m]=nm
            for p in m.Parameters:
                np=ParameterDefinition(p.Name,p.Attributes,typ(p.ParameterType));nm.Parameters.Add(np);mapping[p]=np
    def accessible(member,field=False):
        if member.IsPublic or member.IsAssembly:return
        access.append(('F' if field else 'M',str(member.FullName),int(member.Attributes)))
        mask=FieldAttributes.FieldAccessMask if field else MethodAttributes.MemberAccessMask
        flag=FieldAttributes.Assembly if field else MethodAttributes.Assembly
        member.Attributes=(member.Attributes & ~mask)|flag
    def operand(o):
        if o is None:return None
        if o in mapping:return mapping[o]
        if isinstance(o,TypeReference):return typ(o)
        if isinstance(o,FieldReference):
            owner=types.get(str(o.DeclaringType.FullName))
            if owner is not None:
                while owner is not None:
                    f=next((f for f in owner.Fields if str(f.Name)==str(o.Name)),None)
                    if f is not None:
                        if str(f.FieldType.FullName)!=str(o.FieldType.FullName):raise RuntimeError('游戏字段校验失败。'+str(o.FullName))
                        accessible(f,True);return f
                    owner=owner.BaseType.Resolve() if owner.BaseType else None
                raise RuntimeError('游戏字段校验失败。'+str(o.FullName))
            return FieldReference(o.Name,typ(o.FieldType),typ(o.DeclaringType))
        if isinstance(o,MethodReference):
            owner=types.get(str(o.DeclaringType.FullName))
            if owner is not None:
                m=next((m for m in owner.Methods if str(m.Name)==str(o.Name) and
                    [str(p.ParameterType.FullName) for p in m.Parameters]==[str(p.ParameterType.FullName) for p in o.Parameters]),None)
                if m is None:raise RuntimeError('游戏方法校验失败。'+str(o.FullName))
                accessible(m);return m
            r=MethodReference(o.Name,typ(o.ReturnType),typ(o.DeclaringType));r.HasThis=o.HasThis
            r.ExplicitThis=o.ExplicitThis;r.CallingConvention=o.CallingConvention
            for p in o.Parameters:r.Parameters.Add(ParameterDefinition(typ(p.ParameterType)))
            return r
        if isinstance(o,Array[Instruction]):return Array[Instruction]([mapping[x] for x in o])
        return o
    for t in walk([source]):
        for src in t.Methods:
            if not src.HasBody:continue
            dst=mapping[src];dst.Body.InitLocals=src.Body.InitLocals;dst.Body.MaxStackSize=src.Body.MaxStackSize
            for v in src.Body.Variables:
                nv=VariableDefinition(typ(v.VariableType));dst.Body.Variables.Add(nv);mapping[v]=nv
            for ins in src.Body.Instructions:
                ni=Instruction.Create(OpCodes.Nop);ni.OpCode=ins.OpCode;dst.Body.Instructions.Add(ni);mapping[ins]=ni
            for ins in src.Body.Instructions:
                value=operand(ins.Operand)
                box={'InlineI':Int32,'InlineI8':Int64,'ShortInlineI':SByte,'InlineR':Double,'ShortInlineR':Single}.get(str(ins.OpCode.OperandType))
                mapping[ins].Operand=box(value) if box else value
            for e in src.Body.ExceptionHandlers:
                ne=ExceptionHandler(e.HandlerType)
                for n in ('TryStart','TryEnd','HandlerStart','HandlerEnd','FilterStart'):setattr(ne,n,mapping.get(getattr(e,n)))
                if e.CatchType is not None:ne.CatchType=typ(e.CatchType)
                dst.Body.ExceptionHandlers.Add(ne)
    helper=types[helper_name]
    return helper
