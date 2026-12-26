"""Exact integer core transform for the native serial search kernel."""
from Mono.Cecil import MethodDefinition,MethodAttributes,ParameterDefinition
from Mono.Cecil.Cil import Instruction as I,OpCodes as O,MethodBody,VariableDefinition,ExceptionHandler,OperandType
from System import Array,Int32,Int64,SByte,Single,Double
def clone_method(t,old,name):
 new=MethodDefinition(name,MethodAttributes.Private|MethodAttributes.HideBySig,old.ReturnType)
 for p in old.Parameters:new.Parameters.Add(ParameterDefinition(p.Name,p.Attributes,p.ParameterType))
 new.Body=MethodBody(new);new.Body.InitLocals=old.Body.InitLocals;new.Body.MaxStackSize=old.Body.MaxStackSize
 for v in old.Body.Variables:new.Body.Variables.Add(VariableDefinition(v.VariableType))
 mapping={}
 for x in old.Body.Instructions:
  y=I.Create(O.Nop);y.OpCode=x.OpCode;y.Operand=x.Operand;mapping[x]=y;new.Body.Instructions.Add(y)
 for x,y in mapping.items():
  p=x.Operand
  if isinstance(p,I):y.Operand=mapping[p]
  elif isinstance(p,Array[I]):y.Operand=Array[I]([mapping[target] for target in p])
  elif isinstance(p,VariableDefinition):y.Operand=new.Body.Variables[p.Index]
  elif isinstance(p,ParameterDefinition):y.Operand=new.Parameters[p.Index]
  elif x.OpCode.OperandType==OperandType.InlineI:y.Operand=Int32(p)
  elif x.OpCode.OperandType==OperandType.ShortInlineI:y.Operand=SByte(p)
  elif x.OpCode.OperandType==OperandType.InlineI8:y.Operand=Int64(p)
  elif x.OpCode.OperandType==OperandType.ShortInlineR:y.Operand=Single(p)
  elif x.OpCode.OperandType==OperandType.InlineR:y.Operand=Double(p)
 for e in old.Body.ExceptionHandlers:
  q=ExceptionHandler(e.HandlerType);q.TryStart=mapping[e.TryStart];q.TryEnd=mapping[e.TryEnd];q.HandlerStart=mapping[e.HandlerStart];q.HandlerEnd=mapping[e.HandlerEnd] if e.HandlerEnd else None;q.CatchType=e.CatchType
  if e.FilterStart:q.FilterStart=mapping[e.FilterStart]
  new.Body.ExceptionHandlers.Add(q)
 t.Methods.Add(new);return new

def optimize(m,action,opt):
 # Request-constant fields: integer arithmetic and evaluation order are unchanged.
 il=opt.Body.GetILProcessor();entry=opt.Body.Instructions[0]
 for name in ['m_requiredMask','m_qualityPenalty','m_costPenalty','m_groupPenalty']:
  f=next(f for f in action.Fields if str(f.Name)==name);v=VariableDefinition(f.FieldType);opt.Body.Variables.Add(v)
  for x in list(opt.Body.Instructions):
   if str(x.OpCode)=='ldfld' and x.Operand==f:
    assert str(x.Previous.OpCode)=='ldarg.0';x.Previous.OpCode=O.Nop;x.OpCode=O.Ldloc;x.Operand=v
  for x in [I.Create(O.Ldarg_0),I.Create(O.Ldfld,f),I.Create(O.Stloc,v)]:il.InsertBefore(entry,x)
 # Hoist neighbor array per expanded segment. No mutable path scratch is cached.
 segarr=VariableDefinition(opt.Body.Variables[0].VariableType);opt.Body.Variables.Add(segarr)
 original=list(opt.Body.Instructions);connected=[x for x in original if str(x.OpCode)=='ldfld' and str(getattr(x.Operand,'Name',''))=='m_connectedFrom'];assert len(connected)==3
 first=connected[0];anchor=first.Previous
 hoist=I.Create(O.Ldloc,opt.Body.Variables[10])
 for x in list(opt.Body.Instructions):
  if x.Operand==anchor:x.Operand=hoist
 il.InsertBefore(anchor,hoist);il.InsertBefore(anchor,I.Create(O.Ldfld,first.Operand));il.InsertBefore(anchor,I.Create(O.Stloc,segarr))
 for x in connected:x.Previous.OpCode=O.Nop;x.OpCode=O.Ldloc;x.Operand=segarr
 # Inline the exact 39-byte integer random function; keep seed update after value calculation.
 random=next(x for x in opt.Body.Instructions if str(x.OpCode)=='call' and str(getattr(x.Operand,'Name',''))=='Random')
 assert str(random.Operand)=='System.Int32 FixedMath::Random(System.UInt64&,System.UInt32)'
 maxv=VariableDefinition(m.TypeSystem.UInt32);seedptr=VariableDefinition(m.TypeSystem.UInt64.MakeByReferenceType()) if False else None
 # Existing stack is [...,ref seed,max]. Store only those two operands.
 from Mono.Cecil import ByReferenceType
 ptr=VariableDefinition(ByReferenceType(m.TypeSystem.UInt64));rv=VariableDefinition(m.TypeSystem.Int32)
 for v in [maxv,ptr,rv]:opt.Body.Variables.Add(v)
 seq=[I.Create(O.Stloc,maxv),I.Create(O.Stloc,ptr),I.Create(O.Ldloc,ptr),I.Create(O.Ldind_I8),I.Create(O.Ldc_I4,Int32(32)),I.Create(O.Shr_Un),I.Create(O.Ldloc,maxv),I.Create(O.Conv_U8),I.Create(O.Mul),I.Create(O.Ldc_I4,Int32(32)),I.Create(O.Shr_Un),I.Create(O.Conv_I4),I.Create(O.Stloc,rv),I.Create(O.Ldloc,ptr),I.Create(O.Ldc_I8,Int64(6364136223846793005)),I.Create(O.Ldloc,ptr),I.Create(O.Ldind_I8),I.Create(O.Mul),I.Create(O.Ldc_I8,Int64(1442695040888963407)),I.Create(O.Add),I.Create(O.Stind_I8),I.Create(O.Ldloc,rv)]
 for x in seq:il.InsertBefore(random,x)
 random.OpCode=O.Nop;random.Operand=None
 opt.Body.MaxStackSize=max(16,opt.Body.MaxStackSize)
