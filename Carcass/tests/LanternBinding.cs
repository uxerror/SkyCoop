using System;
using System.Collections.Generic;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

// Run the selected DLL's actual gear polling branch and both packet codecs.
// Only scene/native dependencies are rebound to the headless rig.
static class LanternBinding
{
    // In the default (socket-free) run only, substitute the final transport
    // boundary in a disposable copy. The loopback run loads stock LiteNetLib.
    internal static void MemoryTransport(string path, string fixture, string destination)
    {
        using var net=ModuleDefinition.ReadModule(path);
        using var rig=ModuleDefinition.ReadModule(fixture);
        var transport=rig.GetType("LanternMemory");
        void Replace(MethodDefinition method,string target) {
            method.Body=new MethodBody(method);
            var il=method.Body.GetILProcessor();
            il.Emit(OpCodes.Ldarg_0);
            for (int i=0;i<method.Parameters.Count;i++) il.Emit(OpCodes.Ldarg,method.Parameters[i]);
            il.Emit(OpCodes.Call,net.ImportReference(transport.Methods.Single(d=>d.Name==target)));
            il.Emit(OpCodes.Ret);
        }
        Replace(net.GetType("LiteNetLib.NetManager").Methods.Single(d=>d.Name=="GetConnectedPeers"),"Peers");
        Replace(net.GetType("LiteNetLib.LiteNetPeer").Methods.Single(d=>d.Name=="Send" && d.Parameters.Count==2 &&
            d.Parameters[0].ParameterType.Name=="NetDataWriter"),"Send");
        net.Write(destination);
    }
    internal static void Bind(ModuleDefinition client, string fixture, string output)
    {
        using var rig=ModuleDefinition.ReadModule(fixture);
        TypeReference Type(TypeReference t) => rig.GetType(t.FullName) ?? rig.ImportReference(t);
        MethodDefinition Method(ModuleDefinition m,string type,string name) => m.GetType(type).Methods.Single(d=>d.Name==name);

        void Copy(MethodDefinition source, MethodDefinition target, Instruction first, Instruction end, bool sample=false)
        {
            target.Body=new MethodBody(target){InitLocals=true};
            var il=target.Body.GetILProcessor();
            var map=new Dictionary<Instruction,Instruction>();
            var vars=new Dictionary<VariableDefinition,VariableDefinition>();
            VariableDefinition Local(VariableDefinition v)
            {
                if (!vars.TryGetValue(v,out var local)) {
                    local=new VariableDefinition(Type(v.VariableType)); vars.Add(v,local);
                    target.Body.Variables.Add(local);
                }
                return local;
            }
            if (sample) {
                var held=source.Body.Instructions.Single(i=>i.Operand is MethodReference r && r.Name=="get_m_ItemInHands").Next;
                il.Emit(OpCodes.Ldarg_1); il.Emit(OpCodes.Stloc,Local((VariableDefinition)held.Operand));
                il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Stloc,Local((VariableDefinition)first.Next.Next.Operand));
            } else foreach(var v in source.Body.Variables) Local(v);
            for (var i=first;i!=end;i=i.Next) {
                var next=il.Create(OpCodes.Nop);
                next.OpCode=i.OpCode;
                next.Operand=i.Operand switch {
                    VariableDefinition v => Local(v),
                    MethodReference m => rig.GetType(m.DeclaringType.FullName) is TypeDefinition t ?
                        t.Methods.Single(d=>d.FullName==m.FullName) : rig.ImportReference(m),
                    FieldReference f => rig.GetType(f.DeclaringType.FullName).Fields.Single(d=>d.FullName==f.FullName),
                    _ => i.Operand
                };
                il.Append(next); map.Add(i,next);
            }
            if (end!=null) { var ret=il.Create(OpCodes.Ret); il.Append(ret); map.Add(end,ret); }
            foreach(var i in target.Body.Instructions) if(i.Operand is Instruction dest) i.Operand=map[dest];
        }
        foreach(var pair in new[]{("SkyCoop.ClientSend","SendHoldingGear"),("SkyCoop.ClientHandle","ClientHoldingGear")}) {
            var d=Method(client,pair.Item1,pair.Item2);
            Copy(d,Method(rig,pair.Item1,pair.Item2),d.Body.Instructions[0],null);
        }
        var poll=Method(client,"SkyCoop.PlayersManager","UpdateLocalPlayer");
        var first=poll.Body.Instructions.Single(i=>i.OpCode==OpCodes.Ldfld && i.Operand is FieldReference f && f.Name=="m_GearName").Previous;
        var end=poll.Body.Instructions.First(i=>i.OpCode==OpCodes.Ldfld && i.Operand is FieldReference f && f.Name=="m_LastSentCrouch").Previous;
        Copy(poll,Method(rig,"SkyCoop.PlayersManager","Sample"),first,end,true);
        rig.Write(output);
    }
}
