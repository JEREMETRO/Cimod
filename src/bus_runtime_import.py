"""Import the bus module as one closed set of native CLR2 helper types."""
def merge_helpers(module, template, prefix="CIM2.Bus."):
    from System import Array, SByte, Int32, Int64, Single, Double
    from Mono.Cecil import (TypeDefinition,MethodDefinition,FieldDefinition,ParameterDefinition,
        TypeReference,MethodReference,FieldReference,ArrayType,ByReferenceType,GenericInstanceType,GenericParameter,GenericInstanceMethod,
        InterfaceImplementation,PropertyDefinition,CustomAttribute,
        MethodAttributes,FieldAttributes,ModuleReference,PInvokeInfo)
    from Mono.Cecil.Cil import Instruction,OpCodes,VariableDefinition,ExceptionHandler
    def walk(ts):
        for t in ts:
            yield t
            yield from walk(t.NestedTypes)
    types={str(t.FullName):t for t in walk(module.Types)}
    sources=[t for t in template.MainModule.Types if str(t.FullName).startswith(prefix)
             or str(t.Name).startswith('<PrivateImplementationDetails>')]
    if not sources:raise RuntimeError('Bus runtime template is empty')
    if any(str(t.FullName) in types for t in sources):raise RuntimeError('Bus runtime already exists')
    mapping={};access=[];external_types={}
    def declare(t,parent=None):
        n=TypeDefinition(t.Namespace,t.Name,t.Attributes,module.TypeSystem.Object)
        if t.HasLayoutInfo:
            n.PackingSize=t.PackingSize;n.ClassSize=t.ClassSize
        (module.Types if parent is None else parent.NestedTypes).Add(n)
        mapping[t]=n;types[str(t.FullName)]=n
        for child in t.NestedTypes:declare(child,n)
    for source in sources:declare(source)
    scopes={str(x.Name):x for x in module.AssemblyReferences}
    def typ(t):
        if t in mapping:return mapping[t]
        if isinstance(t,ArrayType):return ArrayType(typ(t.ElementType),t.Rank)
        if isinstance(t,ByReferenceType):return ByReferenceType(typ(t.ElementType))
        if isinstance(t,GenericInstanceType):
            result=GenericInstanceType(typ(t.ElementType))
            for argument in t.GenericArguments:result.GenericArguments.Add(typ(argument))
            return result
        if isinstance(t,GenericParameter):
            owner=types.get(str(t.Owner)) or external_types.get(str(t.Owner))
            if owner is not None:return owner.GenericParameters[t.Position]
            return module.ImportReference(t)
        if str(t.FullName) in types:return types[str(t.FullName)]
        primitive=getattr(module.TypeSystem,str(t.MetadataType),None)
        if primitive is not None:return primitive
        scope=str(getattr(t.Scope,'Name',''))
        if scope=='mscorlib' or scope in scopes:
            cached=external_types.get(str(t.FullName))
            if cached is not None:return cached
            result=TypeReference(t.Namespace,t.Name,module,module.TypeSystem.CoreLibrary if scope=='mscorlib' else scopes[scope],t.IsValueType)
            external_types[str(t.FullName)]=result
            if t.DeclaringType is not None:result.DeclaringType=typ(t.DeclaringType)
            for parameter in t.GenericParameters:result.GenericParameters.Add(GenericParameter(parameter.Name,result))
            return result
        return module.ImportReference(t)
    for t in walk(sources):
        nt=mapping[t];nt.BaseType=typ(t.BaseType)
        for implemented in t.Interfaces:nt.Interfaces.Add(InterfaceImplementation(typ(implemented.InterfaceType)))
        for f in t.Fields:
            nf=FieldDefinition(f.Name,f.Attributes,typ(f.FieldType));nt.Fields.Add(nf);mapping[f]=nf
            if f.InitialValue is not None and f.InitialValue.Length:nf.InitialValue=f.InitialValue
            for attribute in f.CustomAttributes:
                if str(attribute.AttributeType.FullName)=='System.ThreadStaticAttribute':
                    if attribute.ConstructorArguments.Count:raise RuntimeError('Unexpected thread-local field attribute')
                    nf.CustomAttributes.Add(CustomAttribute(module.ImportReference(attribute.Constructor)))
            if f.HasConstant:
                nf.Constant=Int64(f.Constant) if str(f.FieldType.FullName)=='System.Int64' else (f.Constant if isinstance(f.Constant,str) else Int32(f.Constant))
        for m in t.Methods:
            nm=MethodDefinition(m.Name,m.Attributes,typ(m.ReturnType));nt.Methods.Add(nm);mapping[m]=nm
            nm.ImplAttributes=m.ImplAttributes
            if m.HasPInvokeInfo:
                source_module=m.PInvokeInfo.Module
                native_module=next((x for x in module.ModuleReferences if str(x.Name)==str(source_module.Name)),None)
                if native_module is None:
                    native_module=ModuleReference(source_module.Name);module.ModuleReferences.Add(native_module)
                nm.PInvokeInfo=PInvokeInfo(m.PInvokeInfo.Attributes,m.PInvokeInfo.EntryPoint,native_module)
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
        if isinstance(o,GenericInstanceMethod):
            method=GenericInstanceMethod(operand(o.ElementMethod))
            for argument in o.GenericArguments:method.GenericArguments.Add(typ(argument))
            return method
        if isinstance(o,MethodReference):
            owner=types.get(str(o.DeclaringType.FullName))
            if owner is not None:
                m=next((m for m in owner.Methods if str(m.Name)==str(o.Name) and
                    [str(p.ParameterType.FullName) for p in m.Parameters]==[str(p.ParameterType.FullName) for p in o.Parameters]),None)
                if m is None:raise RuntimeError('游戏方法校验失败。'+str(o.FullName))
                accessible(m);return m
            declaring=typ(o.DeclaringType)
            r=MethodReference(o.Name,module.TypeSystem.Void,declaring);r.HasThis=o.HasThis
            for gp in o.GenericParameters:
                parameter=GenericParameter(gp.Name,r);r.GenericParameters.Add(parameter);mapping[gp]=parameter
            r.ReturnType=typ(o.ReturnType)
            r.ExplicitThis=o.ExplicitThis;r.CallingConvention=o.CallingConvention
            for p in o.Parameters:r.Parameters.Add(ParameterDefinition(typ(p.ParameterType)))
            return r
        if isinstance(o,Array[Instruction]):return Array[Instruction]([mapping[x] for x in o])
        return o
    for t in walk(sources):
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
    for source in sources:
        for t in walk([source]):
            for prop in t.Properties:
                p=PropertyDefinition(prop.Name,prop.Attributes,typ(prop.PropertyType))
                p.GetMethod=mapping.get(prop.GetMethod);p.SetMethod=mapping.get(prop.SetMethod)
                mapping[t].Properties.Add(p)
    helper=types.get(prefix+'Calendar') or mapping[sources[0]]
    for i,record in enumerate(access):
        f=FieldDefinition('CIM2_Access_'+str(i),FieldAttributes.Private|FieldAttributes.Static|FieldAttributes.Literal|FieldAttributes.HasDefault,module.TypeSystem.String)
        f.Constant='|'.join(map(str,record));helper.Fields.Add(f)
    return {str(t.FullName):mapping[t] for t in sources}
