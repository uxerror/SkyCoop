using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Mono.Cecil;
using Mono.Cecil.Cil;
using static Mono.Cecil.Cil.OpCodes;

class Patcher
{
    const string Save = "23bbb4a929639382d2bf69126e8bf6913c4c165004d1514a555c4b625df75bb6";
    const string Client = "0fc4e856457a547af0116049c7c095b7f874b3058172ceabb1e9a87a97b573c6";
    readonly ModuleDefinition mod;
    readonly TypeDefinition hooks;
    Patcher(ModuleDefinition m,TypeDefinition h) { mod=m; hooks=h; }

    MethodReference Hook(string name)
    {
        var def=hooks.Methods.Single(x=>x.Name==name);
        TypeReference Map(TypeReference t) => mod.GetType(t.FullName) ?? mod.ImportReference(t);
        var r=new MethodReference(name,Map(def.ReturnType),mod.ImportReference(hooks));
        foreach (var p in def.Parameters) r.Parameters.Add(new ParameterDefinition(Map(p.ParameterType)));
        return r;
    }
    MethodDefinition Method(string type,string method) => mod.GetType(type).Methods.Single(d=>d.Name==method);
    static Instruction I(OpCode op) => Instruction.Create(op);
    Instruction CallHook(string name) => Instruction.Create(Call,Hook(name));
    static void Prefix(MethodDefinition d,params Instruction[] items)
    {
        var il=d.Body.GetILProcessor();
        var first=d.Body.Instructions[0];
        foreach(var i in items) il.InsertBefore(first,i);
    }
    static void AtReturn(MethodDefinition d,params Instruction[] items)
    {
        var ret=d.Body.Instructions.Single(i=>i.OpCode==Ret);
        if (ret.Next!=null) throw new InvalidDataException(d.FullName);
        ret.OpCode=Nop;
        var il=d.Body.GetILProcessor();
        foreach(var i in items) il.Append(i);
        il.Emit(Ret);
    }
    void Dispatch(MethodDefinition d,params OpCode[] args)
    {
        var items=args.Select(I).Append(CallHook("Receive"))
            .Append(Instruction.Create(Brfalse,d.Body.Instructions[0])).Append(I(Ret)).ToArray();
        Prefix(d,items);
    }
    void ServerPatch()
    {
        const string scene="SkyCoopServer.DataStr/SceneData", players="SkyCoopServer.PlayersDataManager";
        var d=Method("SkyCoopServer.DataStr/AnimalEntity","Death");
        d.Body=new MethodBody(d);
        foreach(var i in new[]{I(Ldarg_0),I(Ldarg_1),I(Ldarg_2),CallHook("Death"),I(Ret)}) d.Body.GetILProcessor().Append(i);
        foreach(string method in new[]{"Update","CanDespawn","Damage"}) {
            var animal=Method("SkyCoopServer.DataStr/AnimalEntity",method);
            var skip=new[]{I(Ldarg_0),CallHook("SuspendedRabbit"),Instruction.Create(Brfalse,animal.Body.Instructions[0])};
            Prefix(animal,skip.Concat(method=="CanDespawn"?new[]{I(Ldc_I4_0),I(Ret)}:new[]{I(Ret)}).ToArray());
        }
        Dispatch(Method("SkyCoopServer.Server","ExecutePacketEvent"),Ldarg_0,Ldarg_1,Ldarg_2,Ldarg_3);
        Prefix(Method("SkyCoopServer.Server","Update"),I(Ldarg_0),CallHook("Tick"));
        Prefix(Method("SkyCoopServer.ScenesDataManager","SendAllGears"),I(Ldarg_0),I(Ldarg_1),I(Ldarg_2),CallHook("Replay"));
        foreach(var name in new[]{"OnPlayerDisconnect","PlayerChangeScene"})
            Prefix(Method(players,name),I(Ldarg_0),Instruction.Create(Ldfld,mod.GetType(players).Fields.Single(f=>f.Name=="s_Server")),I(Ldarg_1),CallHook("Leave"));

        var data=mod.GetType(scene+"/SaveData");
        var field=new FieldDefinition("_carcassesV1",FieldAttributes.Private,mod.TypeSystem.String);
        data.Fields.Add(field);
        var prop=new PropertyDefinition("CarcassesV1",PropertyAttributes.None,mod.TypeSystem.String);
        data.Properties.Add(prop);
        var flags=MethodAttributes.Public|MethodAttributes.HideBySig|MethodAttributes.SpecialName;
        var get=new MethodDefinition("get_CarcassesV1",flags,mod.TypeSystem.String);
        data.Methods.Add(get);
        prop.GetMethod=get;
        var il=get.Body.GetILProcessor();
        il.Emit(Ldarg_0); il.Emit(Ldfld,field); il.Emit(Ret);
        var set=new MethodDefinition("set_CarcassesV1",flags,mod.TypeSystem.Void);
        set.Parameters.Add(new ParameterDefinition(mod.TypeSystem.String));
        data.Methods.Add(set);
        prop.SetMethod=set;
        il=set.Body.GetILProcessor();
        il.Emit(Ldarg_0); il.Emit(Ldarg_1); il.Emit(Stfld,field); il.Emit(Ret);
        AtReturn(Method(scene,"Save"),I(Dup),I(Ldarg_0),CallHook("Save"),Instruction.Create(Call,set));
        AtReturn(Method(scene,"Load"),I(Ldarg_0),I(Ldarg_1),Instruction.Create(Call,get),CallHook("Load"));
    }
    static void Friend(ModuleDefinition m)
    {
        var attr=new TypeReference("System.Runtime.CompilerServices","InternalsVisibleToAttribute",m,m.TypeSystem.CoreLibrary);
        var ctor=new MethodReference(".ctor",m.TypeSystem.Void,attr){HasThis=true};
        ctor.Parameters.Add(new ParameterDefinition(m.TypeSystem.String));
        var friend=new CustomAttribute(ctor);
        friend.ConstructorArguments.Add(new CustomAttributeArgument(m.TypeSystem.String,"Carcass.Client"));
        m.Assembly.CustomAttributes.Add(friend);
    }
    void ClientPatch()
    {
        AtReturn(Method("SkyCoopClient.GearsSync/PlayerManager_FindInteractiveObject","Postfix"),
            I(Ldarg_1),I(Ldarg_2),I(Ldarg_3),CallHook("FindGround"));
        var stun=Method("SkyCoopClient.AnimalsManager/SpawnRegion_Stun","Prefix");
        Prefix(stun,I(Ldarg_0),CallHook("NetworkStone"),Instruction.Create(Brfalse,stun.Body.Instructions[0]),I(Ldc_I4_0),I(Ret));
        var awake=Method("SkyCoopClient.Minimalizer/BodyHarvest_Awake","Postfix");
        Prefix(awake,I(Ldarg_0),CallHook("KeepNativeHarvest"),Instruction.Create(Brfalse,awake.Body.Instructions[0]),I(Ret));
        var update=Method("SkyCoop.Comps/BaseAiHook","Update");
        Prefix(update,I(Ldarg_0),CallHook("HeldPresentation"),Instruction.Create(Brfalse,update.Body.Instructions[0]),I(Ret));
        Dispatch(Method("SkyCoop.Client","ExecutePacketEvent"),Ldarg_0,Ldarg_1);
        AtReturn(Method("SkyCoop.PlayersManager","GetCurrentAction"),CallHook("Activity"));
        Prefix(Method("SkyCoop.ModMain","OnGUI"),CallHook("Draw"));
        Prefix(Method("SkyCoop.ModMain","OnUpdate"),CallHook("Update"));
        AtReturn(Method("SkyCoop.ModMain","OnInitializeMelon"),I(Ldarg_0),CallHook("Install"));
        Prefix(Method("SkyCoop.Client","Dispose"),CallHook("Reset"));
        Prefix(Method("SkyCoop.ModMain","OnApplicationQuit"),CallHook("Shutdown"));
        Prefix(Method("SkyCoopClient.Minimalizer","OnStartedLoading"),CallHook("Reset"));
        Prefix(Method("SkyCoop.ClientSend","SendNewScene"),I(Ldarg_0),CallHook("Enter"));
    }
    static int Main(string[] a)
    {
        try {
            bool reference=a.Length==3 && a[2]=="--reference";
            if(!reference && a.Length!=2) throw new ArgumentException("Patcher input new-output");
            byte[] raw=File.ReadAllBytes(a[0]);
            string hash=Convert.ToHexString(SHA256.HashData(raw)).ToLowerInvariant();
            if(hash!=Save && hash!=Client) throw new InvalidDataException("unknown or already patched input");
            bool client=hash==Client;
            using var resolver=new DefaultAssemblyResolver();
            string game=Environment.GetEnvironmentVariable("TLD_DIR");
            foreach(string sub in new[]{"Mods","UserLibs","MelonLoader/net6","MelonLoader/Il2CppAssemblies"})
                resolver.AddSearchDirectory(Path.Combine(game,sub));
            var side=client?"Client":"Server";

            using var mod=ModuleDefinition.ReadModule(new MemoryStream(raw),new ReaderParameters{AssemblyResolver=resolver});
            if (client) Friend(mod);
            if (!reference) {
                using var lib=ModuleDefinition.ReadModule(Path.Combine(AppContext.BaseDirectory,"Carcass."+side+".dll"));
                var patch=new Patcher(mod,lib.GetType("Carcass."+side+"Side."+(client?"Harvest":"Rules")));
                if(client) patch.ClientPatch(); else patch.ServerPatch();
            } else if (!client) throw new InvalidDataException("client reference required");
            using var buffer=new MemoryStream();
            mod.Write(buffer,new WriterParameters{Timestamp=0,DeterministicMvid=true});
            buffer.Position=0;
            using var output=new FileStream(a[1],FileMode.CreateNew,FileAccess.Write);
            buffer.CopyTo(output);
            return 0;
        } catch(Exception e) { Console.Error.WriteLine(e); return 1; }
    }
}
