using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

class Audit
{
    static void Check(bool ok,string msg) { if(!ok) throw new Exception(msg); }
    static string Body(MethodDefinition d)
    {
        var b=d.Body;
        int Index(Instruction i)=>i==null?-1:b.Instructions.IndexOf(i);
        string Format(object operand)=>operand switch {
            null=>"", Instruction i=>Index(i).ToString(), Instruction[] a=>string.Join(",",a.Select(Index)),
            MemberReference r=>r.FullName, VariableDefinition v=>"v"+v.Index, ParameterDefinition p=>"p"+p.Index,
            IFormattable f=>f.ToString(null,CultureInfo.InvariantCulture),_=>operand.ToString()
        };
        return string.Join(";",b.Instructions.Select(i=>i.OpCode+" "+Format(i.Operand)))+"|"+
            string.Join(";",b.Variables.Select(v=>v.VariableType.FullName))+"|"+
            string.Join(";",b.ExceptionHandlers.Select(e=>$"{e.HandlerType}/{Index(e.TryStart)}/{Index(e.TryEnd)}/{Index(e.HandlerStart)}/{Index(e.HandlerEnd)}/{Index(e.FilterStart)}/{e.CatchType}"));
    }
    static Dictionary<string,MethodDefinition> Methods(ModuleDefinition m) =>
        m.GetTypes().SelectMany(t=>t.Methods).Where(d=>d.HasBody).ToDictionary(d=>d.FullName);
    static void Compare(string path,ModuleDefinition patched,params string[] changes)
    {
        using var original=ModuleDefinition.ReadModule(path);
        Check(original.Assembly.Name.FullName==patched.Assembly.Name.FullName && original.Architecture==patched.Architecture &&
            original.Attributes==patched.Attributes,"assembly identity or target");
        var resources=original.Resources.OfType<EmbeddedResource>().ToDictionary(r=>r.Name,r=>r.GetResourceData());
        var other=patched.Resources.OfType<EmbeddedResource>().ToDictionary(r=>r.Name,r=>r.GetResourceData());
        Check(resources.Keys.ToHashSet().SetEquals(other.Keys) && resources.All(kv=>kv.Value.SequenceEqual(other[kv.Key])),"embedded resources");
        var before=Methods(original);
        var after=Methods(patched);
        var actual=before.Where(kv=>Body(kv.Value)!=Body(after[kv.Key])).Select(kv=>
            kv.Value.DeclaringType.Name+"::"+kv.Value.Name).ToHashSet();
        Check(actual.SetEquals(changes),"unexpected changes "+string.Join(",",actual));
        var added=after.Keys.Except(before.Keys).Select(k=>after[k].Name).OrderBy(n=>n);
        Check(added.SequenceEqual(patched.Name.Contains("Server")?new[]{"get_CarcassesV1","set_CarcassesV1"}:Array.Empty<string>()),"extra methods");
        Console.WriteLine(patched.Name+": "+actual.Count+" changed, "+(before.Count-actual.Count)+" original method bodies identical");
    }
    static MethodDefinition M(ModuleDefinition m,string type,string method) =>
        m.GetTypes().Single(t=>t.FullName==type || t.Name==type).Methods.Single(d=>d.Name==method);
    static MethodReference[] Calls(MethodDefinition m)=>m.Body.Instructions.Select(i=>i.Operand).OfType<MethodReference>().ToArray();
    static void Wired(ModuleDefinition m,string type,string method,params string[] targets)
    {
        var calls=Calls(M(m,type,method));
        foreach(string target in targets) Check(calls.Any(r=>(r.DeclaringType.Name+"::"+r.Name)==target),type+"."+method+" missing "+target);
    }
    static void Dispatch(ModuleDefinition mod,string type,int arguments)
    {
        var code=M(mod,type,"ExecutePacketEvent").Body.Instructions;
        Check(code[arguments].Operand is MethodReference r && r.Name=="Receive" &&
            code[arguments+1].OpCode==OpCodes.Brfalse && code[arguments+2].OpCode==OpCodes.Ret &&
            code[arguments+1].Operand==code[arguments+3],"dispatcher/fallback "+type);
    }
    static void Main(string[] args)
    {
        var game=args[0]; var dist=args[1];
        using var resolver=new DefaultAssemblyResolver();
        foreach(string dir in new[]{dist+"/Mods",dist+"/UserLibs",game+"/UserLibs",game+"/MelonLoader/net6",
            game+"/MelonLoader/Il2CppAssemblies",Environment.GetEnvironmentVariable("NET6_REF")}) resolver.AddSearchDirectory(dir);
        ModuleDefinition Read(string path)=>ModuleDefinition.ReadModule(dist+"/"+path,new ReaderParameters{AssemblyResolver=resolver});
        using var client=Read("Mods/SkyCoopClient.dll");
        using var server=Read("Mods/SkyCoopServer.dll");
        using var view=Read("UserLibs/Carcass.Client.dll");
        using var shared=Read("UserLibs/Carcass.Shared.dll");
        using var rules=Read("UserLibs/Carcass.Server.dll");
        Compare(game+"/Mods/SkyCoopServer.dll",server,"SceneData::Save","SceneData::Load","AnimalEntity::Death",
            "ScenesDataManager::SendAllGears","Server::Update","Server::ExecutePacketEvent",
            "PlayersDataManager::PlayerChangeScene","PlayersDataManager::OnPlayerDisconnect");
        Compare(game+"/Mods/SkyCoopClient.dll",client,"Client::ExecutePacketEvent","ModMain::OnGUI","ModMain::OnUpdate",
            "ModMain::OnInitializeMelon","PlayersManager::GetCurrentAction","Minimalizer::OnStartedLoading","Client::Dispose","ClientSend::SendNewScene");
        Dispatch(server,"SkyCoopServer.Server",4); Dispatch(client,"SkyCoop.Client",2);
        Wired(client,"ModMain","OnGUI","Harvest::Draw");
        Wired(client,"ModMain","OnUpdate","Harvest::Update","LiteNetManager::PollEvents","Server::Update");
        Wired(client,"ModMain","OnInitializeMelon","Harvest::Install");
        Wired(client,"ClientSend","SendNewScene","Harvest::Enter");
        Wired(client,"Minimalizer","OnStartedLoading","Harvest::Reset");
        Wired(client,"Client","Dispose","Harvest::Reset");
        Wired(client,"PlayersManager","GetCurrentAction","Harvest::Activity");
        Wired(view,"Harvest","Install","Harmony::PatchAll");
        Wired(view,"Harvest","Update","Harvest::Frame");
        Wired(view,"Harvest","Frame","BodyView::Create","Work::.ctor","BodyView::ResolveLoot","ClientSession::Finish","Harvest::Send");
        Wired(view,"Work",".ctor","ClientSession::Start");
        Wired(view,"Harvest","Send","Client::SendToHost");
        Wired(view,"Harvest","Receive","ClientSession::Receive","Work::Grant","BodyView::Dispose");
        Wired(view,"Work","Grant","Harvest::Reward");
        Check(!Methods(view).Values.SelectMany(Calls).Any(r=>r.Name is "SetControlMode" or "set_m_ControlMode" or
            "ReturnToNormalControlMode" or "ExitInspectGearMode" or "PushContext" or "PopContext"),"harvest took native input ownership");
        var chatGuard=M(view,"HarvestReturn","Prefix").DeclaringType.CustomAttributes.Single(a=>a.AttributeType.Name=="HarmonyPatch");
        Check(((TypeReference)chatGuard.ConstructorArguments[0].Value).Resolve().FullName=="SkyCoopClient.CanvasUI" &&
            (string)chatGuard.ConstructorArguments[1].Value=="ToggleChat","chat guard target");
        Wired(client,"CanvasUI","Update","Input::GetKey","CanvasUI::ToggleChat");
        foreach(var type in new[]{"InputManager_ProcessInput","InputManager_GetPlayerMovement","InputManager_GetCameraMovementMouset"}) {
            var method=M(client,type,type.EndsWith("ProcessInput")?"Prefix":"Postfix");
            Check(method.Body.Instructions.Any(i=>i.OpCode==OpCodes.Ldsfld && i.Operand is FieldReference field &&
                field.FullName=="System.Boolean SkyCoopClient.CanvasUI::m_ChatIsOpen"),"chat input gate "+type);
            if(method.Name=="Postfix") Check(Calls(method).Any(r=>r.DeclaringType.Name=="Vector2" && r.Name=="get_zero"),"chat movement gate "+type);
        }
        var frameCalls=Calls(M(client,"ModMain","OnUpdate")).Select(r=>r.DeclaringType.Name+"::"+r.Name).ToList();
        Check(frameCalls.IndexOf("Harvest::Update")==0 && frameCalls.IndexOf("CanvasUI::Update")>0,"chat/harvest polling order");
        Wired(view,"Harvest","Reward","Harvest::Give","GearItem::DegradeOnUse","Hunger::RemoveReserveCalories");
        Wired(view,"Harvest","Give","PlayerManager::InstantiateItemInPlayerInventory");
        Wired(view,"Harvest","GiveMeat","Harvest::Give","GearItem::set_WeightKG","FoodItem::set_m_CaloriesRemaining","FoodItem::set_m_CaloriesTotal");
        Wired(view,"BodyView","Create","BodyView::CopyMeshes");
        Wired(view,"BodyView","CopyMeshes","SkinnedMeshRenderer::BakeMesh");
        Wired(view,"BodyView","Dispose","Object::Destroy");
        Wired(view,"BodyView","ResolveLoot","BodyView::Part");
        Wired(view,"BodyView","Part","BodyHarvest::get_m_MeatPrefab","BodyHarvest::get_m_HidePrefab","BodyHarvest::get_m_GutPrefab","BodyHarvest::get_m_BonusItemsOnHarvestHide");
        var components=Calls(M(view,"BodyView","CopyMeshes")).OfType<GenericInstanceMethod>()
            .Where(x=>x.Name=="AddComponent").Select(x=>x.GenericArguments.Single().Name).ToHashSet();
        Check(components.SetEquals(new[]{"MeshFilter","MeshRenderer"}),"render-only components");
        Check(!Methods(view).Values.SelectMany(Calls).Any(r=>r.Name is "Instantiate" or "AddGear" or "SendDropItem"),"extra spawn path");
        foreach(var item in new[]{("NotifyDeath","BaseAi","EnterDead"),("NoLocalDeadUpdate","BaseAi","ProcessDead"),
            ("NoCarcassPickup","BaseAi","SpawnCarcassPickup"),("NoCarcassSite","BaseAi","MaybeSpawnCarcassSiteIfFarEnough"),
            ("NoPortableInteraction","WildlifeItemInteraction","PerformInteraction"),("NoWildlifePickup","WildlifeItem","PickupWildlifeItem"),
            ("NoPortableCarcass","WildlifeItem","SpawnCarcass"),("NoLocalHarvest","BodyHarvest","InteractWithBodyHarvest")}) {
            var method=M(view,item.Item1,"Prefix");
            var attr=method.DeclaringType.CustomAttributes.Single(a=>a.AttributeType.Name=="HarmonyPatch");
            var type=(TypeReference)attr.ConstructorArguments[0].Value;
            Check(type.Name==item.Item2 && (string)attr.ConstructorArguments[1].Value==item.Item3 &&
                type.Resolve().Methods.Count(d=>d.Name==item.Item3)==1 && Calls(method).Any(r=>r.Name=="Hook"),"Harmony target "+item);
        }
        Wired(view,"NotifyDeath","Prefix","ClientSend::SendAnimalSync");
        Wired(server,"AnimalEntity","Damage","AnimalEntity::Death");
        Wired(server,"AnimalEntity","SetActive","AnimalEntity::Damage");
        Wired(server,"ServerHandle","ClientAnimalControlReply","AnimalEntity::Death");
        Wired(server,"ScenesDataManager","SendAllGears","Rules::Replay");
        Wired(server,"SceneData","Save","Rules::Save","SaveData::set_CarcassesV1");
        Wired(server,"SceneData","Load","Rules::Load","SaveData::get_CarcassesV1");
        var resolve=Methods(view).Values.Concat(Methods(rules).Values).Concat(Methods(shared).Values)
            .SelectMany(d=>d.Body.Instructions).Select(i=>i.Operand).OfType<MemberReference>()
            .Where(r=>r.DeclaringType!=null && (r.DeclaringType.Namespace.StartsWith("Il2Cpp") ||
                r.DeclaringType.Namespace.StartsWith("Unity") || r.DeclaringType.FullName.StartsWith("SkyCoop") ||
                r.DeclaringType.Namespace.StartsWith("LiteNet") || r.DeclaringType.Namespace.StartsWith("Carcass"))).ToList();
        foreach(var member in resolve) Check(member.Resolve()!=null,"unresolved interop "+member);
        Console.WriteLine("IL GREEN: host/client dispatch, render, removal, controls, grants, 8 native guards/hooks and "+resolve.Count+" resolved member references");
    }
}
