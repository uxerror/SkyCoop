using System;
using System.Collections.Generic;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;
using static Mono.Cecil.Cil.OpCodes;

class GroundLampBinding
{
    static int Main(string[] a) {
        using var client=ModuleDefinition.ReadModule(a[0]);
        using var rig=ModuleDefinition.ReadModule(a[1]);
        var bridge=rig.GetType("GroundBridge");
        using var helpers=ModuleDefinition.ReadModule(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(a[0]),"Carcass.Client.dll"));
        MethodDefinition Method(ModuleDefinition m,string type,string name) =>
            m.GetType(type).Methods.Single(d=>d.Name==name);
        MethodReference Map(MethodReference r) => rig.GetType(r.DeclaringType.FullName) is TypeDefinition t
            ? t.Methods.Single(d=>d.FullName==r.FullName) : rig.ImportReference(r);
        TypeReference Type(TypeReference t) => rig.GetType(t.FullName) ?? rig.ImportReference(t);
        void Copy(MethodDefinition source,MethodDefinition target,Instruction first,Instruction end,
                  int[] locals=null,Action<ILProcessor> setup=null) {
            target.Body=new MethodBody(target){InitLocals=true};
            var il=target.Body.GetILProcessor();
            foreach(var v in source.Body.Variables)
                target.Body.Variables.Add(new VariableDefinition(locals==null || locals.Contains(v.Index)
                    ? Type(v.VariableType) : rig.TypeSystem.Object));
            setup?.Invoke(il);
            var copied=new Dictionary<Instruction,Instruction>();
            for(var i=first;i!=end;i=i.Next) {
                var j=il.Create(Nop); j.OpCode=i.OpCode;
                j.Operand=i.Operand switch {
                    VariableDefinition v=>target.Body.Variables[v.Index],
                    ParameterDefinition p=>target.Parameters[p.Index],
                    MethodReference r=>Map(r),
                    FieldReference f=>rig.GetType(f.DeclaringType.FullName) is TypeDefinition t
                        ? t.Fields.Single(v=>v.FullName==f.FullName) : rig.ImportReference(f),
                    _=>i.Operand
                };
                il.Append(j); copied.Add(i,j);
            }
            if(end!=null){var ret=il.Create(Ret);il.Append(ret);copied.Add(end,ret);}
            foreach(var j in copied.Values) if(j.Operand is Instruction dest) j.Operand=copied[dest];
        }
        void Codec(string type,string name) {
            var source=Method(client,type,name);
            Copy(source,Method(rig,type,name),source.Body.Instructions[0],null);
        }
        Codec("SkyCoop.ClientSend","SendGear");
        Codec("SkyCoop.ClientHandle","ClientSendGear");
        Codec("SkyCoop.ClientHandle","ClientPickUpGear");
        // Execute the selected build's integration points on both sides of the
        // native calls. The original build has no extra instructions here.
        void Hook(string type,string method,string name,string stub,int count,ModuleDefinition assembly=null) {
            var owner=(assembly??client).GetType(type);
            var source=owner?.Methods.SingleOrDefault(d=>d.Name==method);
            var calls=source?.Body.Instructions.Where(i=>i.Operand is MethodReference r &&
                r.Name==name && r.DeclaringType.FullName=="Carcass.ClientSide.Harvest").ToArray() ?? Array.Empty<Instruction>();
            var d=bridge.Methods.Single(x=>x.Name==stub);
            d.Body=new MethodBody(d);
            var il=d.Body.GetILProcessor();
            if(calls.Length!=0) {
                if(calls.Length!=count) throw new Exception("incomplete hook "+name);
                foreach(var p in d.Parameters) il.Emit(Ldarg,p);
                il.Emit(Call,Map((MethodReference)calls[0].Operand));
            }
            il.Emit(Ret);
        }
        const string gears="SkyCoopClient.GearsSync";
        // The serialized item, normalized condition, style, cooking fields and
        // finish time go through the actual SendDropItem tail and SendGear codec.
        var drop=Method(client,gears,"SendDropItem");
        var tail=drop.Body.Instructions.Single(i=>i.Operand is MethodReference r && r.Name=="Serialize").Previous.Previous;
        var end=drop.Body.Instructions.Single(i=>i.Operand is MethodReference r && r.Name=="SendGear").Next.Next.Next;
        var deposit=Method(rig,"GroundBridge","Deposit");
        Copy(drop,deposit,tail,end,Enumerable.Range(3,14).Where(i=>i!=14).Append(51).ToArray(),il=>{
            void Save(int n)=>il.Emit(Stloc,deposit.Body.Variables[n]);
            il.Emit(Ldstr,""); Save(3); il.Emit(Ldc_I4_M1); Save(4); il.Emit(Ldstr,""); Save(10);
            foreach(var pair in new[]{(1,8),(2,9),(3,5),(4,6),(5,7),(6,11)}) {
                il.Emit(Ldarg,deposit.Parameters[pair.Item1]); Save(pair.Item2);
            }
        });
        bool revised=helpers.GetType("Carcass.ClientSide.LampSwitchOff")!=null;
        Hook("Carcass.ClientSide.LampPlacementUnequip","Prefix",revised?"BeginLampStow":"BeginLampPreview","Preview",1,helpers);
        Hook("Carcass.ClientSide.LampPlacementUnequip","Finalizer","EndLampStow","Stowed",1,helpers);
        Hook("Carcass.ClientSide.LampStartPlacement","Prefix","BeginLampPreview","StartPreview",1,helpers);
        Hook("Carcass.ClientSide.LampSwitchOff","Prefix","LampSwitchedOff","SwitchOff",1,helpers);
        if (helpers.GetType("Carcass.ClientSide.LampPause")!=null)
            Hook("Carcass.ClientSide.LampPause","Prefix","LampPaused","Pause",1,helpers);
        else Hook("Carcass.ClientSide.LampSwitchOff","Prefix","LampSwitchedOff","Pause",1,helpers);
        var cancel=helpers.GetType("Carcass.ClientSide.LampPlacementCancel");
        Hook("Carcass.ClientSide.LampPlacementCancel",cancel?.Methods.Any(m=>m.Name=="Prefix")==true?"Prefix":"Postfix",
            "EndLampPreview","Cancel",1,helpers);
        Hook("Carcass.ClientSide.LampPlacementCancel","Prefix","EndLampPreview","CancelPrefix",1,helpers);
        bool placementCapture=helpers.GetType("Carcass.ClientSide.Harvest").Methods.Any(m=>m.Name=="CaptureGroundPlacement");
        Hook(gears+"/PlayerManager_PlaceMeshInWorld","Prefix",placementCapture?"CaptureGroundPlacement":"CaptureGroundDrop","Place",1);
        Hook("Carcass.ClientSide.LampPlacementExit","Postfix","EndLampPreview","Exit",1,helpers);
        Hook(gears+"/GearItem_Drop","Prefix","CaptureGroundDrop","Capture",1);
        Hook(gears,"HandleGearDropped","GroundFactoryResult","Factory",1);
        Hook(gears,"HandleGearDropped","ApplyGroundLamp","Visual",2);
        var pickup=Method(client,gears,"ProcessGearPickUpQueue");
        var native=pickup.Body.Instructions.Single(i=>i.Operand is MethodReference r && r.Name=="Deserialize");
        var args=native.Previous;
        while(args.OpCode!=Ldc_I4_1) args=args.Previous;
        var restore=Method(rig,"GroundBridge","Restore");
        var confirm=pickup.Body.Instructions.SingleOrDefault(i=>i.Operand is MethodReference r && r.Name=="ConfirmGroundPickup");
        Copy(pickup,restore,args.Previous.Previous,(confirm??native).Next,confirm==null ? new[]{7,8} : new[]{7,8,pickup.Body.Variables.Count-1},il=>{
            il.Emit(Ldarg_1);il.Emit(Stloc,restore.Body.Variables[8]);
            il.Emit(Ldarg_2);il.Emit(Stloc,restore.Body.Variables[7]);
        });
        var time=Method(client,"SkyCoop.ClientHandle","ServerUpdateInGameTime");
        var sleep=time.Body.Instructions.Single(i=>i.Operand is MethodReference r && r.Name=="SetEveryoneIsSleeping");
        Copy(time,Method(rig,"GroundBridge","TimePacket"),time.Body.Instructions[0],sleep.Previous,
            Enumerable.Range(0,8).ToArray());
        Hook(gears,"HandleGearRemove","RemoveGroundLamp","Remove",1);
        rig.Write(a[2]);
        LanternBinding.MemoryTransport(a[3],a[1],a[4]);
        return 0;
    }
}
