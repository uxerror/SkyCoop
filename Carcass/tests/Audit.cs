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
            "AnimalEntity::Update","AnimalEntity::CanDespawn","AnimalEntity::Damage","ScenesDataManager::SendAllGears","Server::Update","Server::ExecutePacketEvent",
            "ServerHandle::ClientSendGear","ServerHandle::ClientPickUpGear","ServerSend::SendGearVisual","Timeline::UpdateEverySecond","ServerHandle::ClientHoldingGear","PlayersDataManager::PlayerChangeGear","PlayerData::SetGameplayState",
            "PlayersDataManager::PlayerChangeScene","PlayersDataManager::OnPlayerDisconnect");
        Compare(game+"/Mods/SkyCoopClient.dll",client,"PlayerManager_FindInteractiveObject::Postfix","BaseAiHook::Update","SpawnRegion_Stun::Prefix","BodyHarvest_Awake::Postfix","Client::ExecutePacketEvent","ModMain::OnUpdate",
            "ModMain::OnInitializeMelon","ModMain::OnApplicationQuit","PlayersManager::GetCurrentAction","Minimalizer::OnStartedLoading","Client::Dispose","ClientSend::SendNewScene",
            "GearItem_Drop::Prefix","GearItem_Drop::Postfix","PlayerManager_PlaceMeshInWorld::Prefix","PlayerManager_PlaceMeshInWorld::Postfix",
            "GearsSync::SendDropItem","GearsSync::HandleGearDropped","GearsSync::HandleGearRemove","GearsSync::ProcessGearPickUpQueue","ClientHandle::ServerUpdateInGameTime","ClientHandle::ClientSendGear",
            "NetworkPlayer::LoadEquipment","NetworkPlayer::SetGear","NetworkPlayer::SetVisibile","NetworkPlayer::LateUpdate","PlayersManager::UpdateLocalPlayer");
        Dispatch(server,"SkyCoopServer.Server",4); Dispatch(client,"SkyCoop.Client",2);
        Check(view.GetType("Carcass.ClientSide.BitmapCard")==null && !Methods(view).Values.Any(m=>
            m.Body.Instructions.Any(i=>i.Operand is string text && text.Contains("Shift+G"))),"harvest fallback still present");
        Wired(client,"ModMain","OnUpdate","Harvest::Update","LiteNetManager::PollEvents","Server::Update");
        Wired(client,"ModMain","OnInitializeMelon","Harvest::Install");
        Wired(client,"ClientSend","SendNewScene","Harvest::Enter");
        Wired(client,"Minimalizer","OnStartedLoading","Harvest::Reset");
        Wired(client,"Client","Dispose","Harvest::Reset");
        Wired(client,"ModMain","OnApplicationQuit","Harvest::Shutdown");
        Wired(client,"PlayersManager","GetCurrentAction","Harvest::Activity");
        Wired(view,"Harvest","Install","Harmony::PatchAll");
        Wired(view,"Harvest","Shutdown","Harvest::Reset");
        Wired(view,"Harvest","Update","Harvest::Frame");
        Wired(view,"GroundInteract","Prefix","Harvest::RequestRabbit","Harvest::StillInFocus","Harvest::OpenGroundPanel");
        Wired(view,"Harvest","Frame","BodyView::Create","ClientSession::Finish","Harvest::Send");
        Wired(view,"Harvest","StartWork","Work::.ctor","BodyView::ResolveLoot","Harvest::Send");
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
        Check(!Methods(view).Values.SelectMany(Calls).Any(r=>r.Name is "AddGear" or "SendDropItem"),"extra spawn path");
        var prefabClones=Methods(view).Values.Where(d=>Calls(d).Any(r=>r.Name=="Instantiate")).ToArray();
        Check(prefabClones.Length==1 && prefabClones[0].Name=="InstantiateHarvest","unexpected prefab clone");
        Wired(view,"Harvest","NetworkStone","Harvest::Send");
        Wired(view,"Harvest","KeepNativeHarvest","Object::get_name");
        Wired(view,"Harvest","TakeInHands","AnimalsManager::SpawnAnimal","BaseAi::SetAiMode","WildlifeItem::PickupWildlifeItem");
        Wired(view,"Harvest","FinishHand","Harvest::CleanHand","Harvest::Choice","Harvest::Send");
        Wired(view,"Harvest","CleanHand","WildlifeItem::OnReleased","AnimalsManager::HandleRemove");
        Wired(view,"Harvest","RabbitMessage","Harvest::ConsumeRabbit","Harvest::Give","Harvest::RabbitBody",
            "GearItem::set_m_BodyHarvest","BodyHarvest::RefreshInternalReferences","BodyHarvest::InitializeResourcesAndConditions");
        Wired(view,"Harvest","RabbitBody","GearItem::get_m_BodyHarvest","Component::GetComponent");
        Wired(view,"InventoryRabbitHarvest","Prefix","Panel_Inventory::GetCurrentlySelectedItem","InventoryGridDataItem::get_m_GearItem");
        Wired(view,"Harvest","BlockLocalCarcass","Harvest::Retired","ManagedAnimal::WildHook");
        Wired(view,"GroundInteract","Prefix","Harvest::Eligible");
        Wired(client,"PlayerManager_FindInteractiveObject","Postfix","Harvest::FindGround");
        Wired(view,"Harvest","FindGround","RaycastHit::get_collider","Dictionary`2::TryGetValue");
        Wired(view,"Harvest","Frame","Harvest::InteractionReleased");
        Wired(view,"Harvest","RabbitFrame","Harvest::InteractionReleased");
        Wired(view,"Harvest","InteractionReleased","InputSystemRewired::GetButton","InputSystemRewired::GetButtonUnpressed");
        Check(!Methods(view).Values.SelectMany(Calls).Any(r=>r.DeclaringType.Name=="Input" && r.Name.StartsWith("GetMouseButton")),
            "raw mouse polling");
        Wired(client,"GearItem_Drop","Postfix","GearsSync::SendDropItem");
        Wired(client,"GearsSync","HandleGearDropped","AssetManager::CreateLocalizedBogusGear");
        Wired(view,"BodyView","InstantiateHarvest","Object::Instantiate");
        var mode=Calls(M(view,"Harvest","TakeInHands")).Single(m=>m.Name=="SetAiMode").Parameters[0].ParameterType.Resolve();
        Check(new[]{("Flee",4),("Stunned",20),("Dead",2)}.All(v=>(int)mode.Fields.Single(f=>f.Name==v.Item1).Constant==v.Item2),"AI wire mode");
        Wired(view,"HandKill","Prefix","Harvest::FinishHand");
        Wired(view,"HandRelease","Prefix","Harvest::FinishHand");
        foreach(var item in new[]{("NotifyDeath","BaseAi","EnterDead"),("NoLocalDeadUpdate","BaseAi","ProcessDead"),
            ("NoCarcassPickup","BaseAi","SpawnCarcassPickup"),("NoCarcassSite","BaseAi","MaybeSpawnCarcassSiteIfFarEnough"),
            ("NoPortableInteraction","WildlifeItemInteraction","PerformInteraction"),("NoWildlifePickup","WildlifeItem","PickupWildlifeItem"),
            ("NoPortableCarcass","WildlifeItem","SpawnCarcass"),("NoLocalHarvest","BodyHarvest","InteractWithBodyHarvest")}) {
            var method=M(view,item.Item1,"Prefix");
            var attr=method.DeclaringType.CustomAttributes.Single(a=>a.AttributeType.Name=="HarmonyPatch");
            var type=(TypeReference)attr.ConstructorArguments[0].Value;
            Check(type.Name==item.Item2 && (string)attr.ConstructorArguments[1].Value==item.Item3 &&
                type.Resolve().Methods.Count(d=>d.Name==item.Item3)==1 && Calls(method).Any(r=>r.Name is "Hook" or "BlockLocalCarcass"),"Harmony target "+item);
        }
        Wired(view,"NotifyDeath","Prefix","ClientSend::SendAnimalSync");
        GroundAudit(view,client,server);
        NativeAudit(view,client);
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

    static void GroundAudit(ModuleDefinition view,ModuleDefinition client,ModuleDefinition server)
    {
        foreach(var mod in new[]{client,server})
            foreach(var m in Methods(mod).Values.Where(d=>Calls(d).Any(r=>r.DeclaringType.Namespace.StartsWith("Carcass")))) {
                foreach(var i in m.Body.Instructions.Where(i=>i.OpCode.OperandType is OperandType.InlineBrTarget or OperandType.ShortInlineBrTarget))
                    Check(i.Operand is Instruction dest && m.Body.Instructions.Contains(dest),"broken branch in "+m.FullName);
                foreach(var targets in m.Body.Instructions.Select(i=>i.Operand).OfType<Instruction[]>())
                    Check(targets.All(m.Body.Instructions.Contains),"broken switch in "+m.FullName);
                foreach(var r in Calls(m).Where(r=>r.DeclaringType.Namespace.StartsWith("Carcass")))
                    Check(r.Resolve()?.FullName==r.FullName,"unresolved injected signature "+r);
            }
        var place=M(client,"PlayerManager_PlaceMeshInWorld","Prefix");
        var drop=M(client,"GearItem_Drop","Prefix");
        var capture=Calls(place).Single(r=>r.Name=="CaptureGroundPlacement");
        Check(capture.Parameters.Single().ParameterType.FullName=="Il2Cpp.GearItem" &&
            Calls(drop).Any(r=>r.Name=="CaptureGroundDrop" && r.Parameters.Single().ParameterType.FullName=="Il2Cpp.GearItem"),"placement capture signatures");
        var sender=Calls(M(client,"GearsSync","SendDropItem")).Select(r=>r.Name).ToList();
        int save=sender.IndexOf("Serialize"), prepare=sender.IndexOf("PrepareGroundDrop");
        Check(save>=0 && prepare==save+1 && sender[prepare+1]=="SerializeObject" && sender.IndexOf("SendGear")>prepare,
            "ground admission must run on the stock serialized proxy before send");
        var placePost=Calls(M(client,"PlayerManager_PlaceMeshInWorld","Postfix")).Select(r=>r.Name).ToList();
        Check(placePost.IndexOf("SendDropItem")>=0 && placePost.Last()=="EndGroundDrop","placement cleanup before send");
        Wired(view,"LampPlacementCancel","Prefix","Harvest::EndLampPreview","Harvest::EndGroundDrop");
        var pause=M(view,"LampPause","Prefix").DeclaringType.CustomAttributes.Single(a=>a.AttributeType.Name=="HarmonyPatch");
        Check(((TypeReference)pause.ConstructorArguments[0].Value).Name=="KeroseneLampItem" &&
            (string)pause.ConstructorArguments[1].Value=="PauseLight","placement pause hook");
        var replay=M(client,"GearsSync","HandleGearDropped").Body.Instructions;
        foreach(var finish in replay.Where(i=>i.OpCode==OpCodes.Stfld && i.Operand is FieldReference f && f.Name=="m_FinishProcessAt")) {
            Check(finish.Next.OpCode==OpCodes.Ldloc_0 && finish.Next.Next.OpCode==OpCodes.Ldarg_0 &&
                finish.Next.Next.Next.Operand is MethodReference hook && hook.Name=="ApplyGroundLamp","new/existing bogus instance");
        }
        Wired(client,"ClientSend","SendGear","ClientSend::SendToHost");
        Wired(client,"ClientHandle","ClientSendGear","Packet::GetGearVisual","Harvest::ReadGroundScene","GearsSync::HandleGearDropped");
        Wired(view,"Harvest","Reset","Harvest::ResetGroundLamps");
        Wired(view,"Harvest","PrepareGroundDrop","KeroseneLampItem::GetModifiedFuelBurnLitersPerHour",
            "KeroseneLampItemSaveDataProxy::get_m_CurrentFuelLitersProxy");
        Wired(view,"Harvest","SettleGroundLamp","Harvest::PickupHours","Harvest::LampOf","GearItemSaveDataProxy::set_m_KeroseneLampItemSerialized");
        Wired(view,"Harvest","PickupHours","KeroseneLampItem::Serialize","TimeOfDay::GetHoursPlayedNotPaused");
        var add=Calls(M(view,"GroundLampScene","Apply")).OfType<GenericInstanceMethod>()
            .Where(r=>r.Name=="AddComponent").ToList();
        Check(add.Count==1 && add[0].GenericArguments[0].FullName=="UnityEngine.Light","ground component set");
        var manager=place.Parameters[0].ParameterType.Resolve();
        foreach(var (guard,target) in new[]{("LampPlacementUnequip","UnequipItemInHandsForPlacement"),
            ("LampDropFromHands","DropLitItemInHand"),("LampPlacementCancel","CancelPlaceMesh"),("LampPlacementExit","ExitMeshPlacement")}) {
            var a=view.GetTypes().Single(t=>t.Name==guard).CustomAttributes.Single(a=>a.AttributeType.Name=="HarmonyPatch");
            Check(((TypeReference)a.ConstructorArguments[0].Value).FullName==manager.FullName &&
                (string)a.ConstructorArguments[1].Value==target && manager.Methods.Single(m=>m.Name==target).HasThis,
                "ground Harmony target "+guard);
        }
        var starts=manager.Methods.Where(m=>m.Name=="StartPlaceMesh").ToList();
        Check(starts.Count==2 && starts.All(m=>m.IsPublic && m.HasThis && m.ReturnType.FullName=="System.Boolean" &&
            m.Parameters[0].ParameterType.FullName=="UnityEngine.GameObject"),"StartPlaceMesh overloads");
        Wired(server,"ServerHandle","ClientPickUpGear","Rules::CurrentGearSender","Rules::SendGroundPickup","ScenesDataManager::RemoveGear");
        var outcome=M(server,"ServerHandle","ClientPickUpGear").Body.Instructions.Single(i=>
            i.Operand is MethodReference r && r.Name=="SendGroundPickup").Next;
        Check(outcome.OpCode==OpCodes.Switch && outcome.Operand is Instruction[] arms && arms.Length==2 &&
            arms[0].OpCode==OpCodes.Ldstr && arms[1].Previous.Operand is MethodReference send &&
            send.Name=="SendPickUpGear" && outcome.Next.OpCode==OpCodes.Ret,"stock, granted and refused pickup continuations");
        Wired(server,"Timeline","UpdateEverySecond","Rules::AdvanceGroundClock");
        Wired(server,"ScenesDataManager","SendAllGears","Rules::SendScopedVisual");
        Console.WriteLine("GREEN ground IL signatures, both replay branches, clock/serializer hooks, point-light-only component set");
    }

    static void CheckPrefix(ModuleDefinition mod,string type,string method,string hook,bool result)
    {
        var il=M(mod,type,method).Body.Instructions;
        int ret=result?4:3;
        Check(il[0].OpCode==OpCodes.Ldarg_0 && il[1].Operand is MethodReference call && call.Name==hook &&
            il[2].OpCode==OpCodes.Brfalse && il[2].Operand==il[ret+1] &&
            (!result || il[3].OpCode==OpCodes.Ldc_I4_0) && il[ret].OpCode==OpCodes.Ret,"stock branch "+type);
    }

    static void NativeAudit(ModuleDefinition view,ModuleDefinition client)
    {
        var enable=Calls(M(view,"Harvest","OpenNative")).Single(r=>r.Name=="Enable").Resolve();
        var panel=enable.DeclaringType;
        Check(panel.FullName=="Il2Cpp.Panel_BodyHarvest" && enable.Parameters.Select(p=>p.ParameterType.FullName)
            .SequenceEqual(new[]{"System.Boolean","Il2Cpp.BodyHarvest","System.Boolean","Il2Cpp.ComingFromScreenCategory"}),"wrong native entry");
        Wired(view,"Harvest","OpenNative","GameObject::SetActive","BodyView::InstantiateHarvest","BodyHarvest::RefreshInternalReferences","BodyHarvest::InitializeResourcesAndConditions","Panel_BodyHarvest::CanEnable",
            "BodyHarvest::set_m_MeatAvailableKG","BodyHarvest::set_m_HideAvailableUnits","BodyHarvest::set_m_GutAvailableUnits");
        Wired(view,"Harvest","ConfirmNative","Panel_BodyHarvest_MenuItem::get_HarvestAmount","Panel_BodyHarvest_MenuItem::get_HarvestUnits",
            "Panel_BodyHarvest::GetSelectedTool","Species::Fits","Harvest::StartWork");
        Wired(view,"Harvest","CloseNative","Harvest::Bound","Panel_BodyHarvest::ExitBodyHarvestPanel","Object::Destroy");
        foreach(var name in new[]{"NativeConfirm","NativeEnable","NoArrowCollection","NoBodySuccess","InventoryRabbitHarvest"}) {
            var prefix=M(view,name,"Prefix");
            var attr=prefix.DeclaringType.CustomAttributes.Single(a=>a.AttributeType.Name=="HarmonyPatch");
            var target=((TypeReference)attr.ConstructorArguments[0].Value).Resolve();
            string method=(string)attr.ConstructorArguments[1].Value;
            var signature=attr.ConstructorArguments.Count==3 ?
                ((CustomAttributeArgument[])attr.ConstructorArguments[2].Value).Select(a=>((TypeReference)a.Value).FullName).ToArray():null;
            var actual=target.Methods.Single(d=>d.Name==method && (signature==null || d.Parameters.Select(p=>p.ParameterType.FullName).SequenceEqual(signature)));
            foreach(var p in prefix.Parameters) {
                var type=p.Name=="__instance" ? (!actual.IsStatic?target:null) : actual.Parameters[int.Parse(p.Name.Substring(2))].ParameterType;
                Check(type?.FullName==p.ParameterType.FullName,"prefix argument "+prefix);
            }
        }
        var protectedNames=new HashSet<string>();
        foreach(var guard in new[]{"NativeCancel","NativeQuarter","NoNativeEffects"}) {
            var factory=M(view,guard,"TargetMethods");
            Check(factory.DeclaringType.CustomAttributes.Any(a=>a.AttributeType.Name=="HarmonyPatch") &&
                M(view,guard,"Prefix").Parameters.Single().ParameterType.FullName==panel.FullName,"panel patch "+guard);
            foreach(var i in factory.Body.Instructions.Where(i=>i.OpCode==OpCodes.Ldstr)) {
                string name=(string)i.Operand;
                var d=panel.Methods.Single(m=>m.Name==name);
                Check(d.IsPublic && !d.IsStatic && d.ReturnType.FullName=="System.Void" && protectedNames.Add(name),"unpatchable "+d);
            }
        }
        Check(new[]{"OnBack","OnCancel","OnQuarter","StartQuarter","StartHarvest","HarvestSuccessful","QuarterSuccessful","ApplyWearToTool",
            "TransferMeatFromCarcassToInventory","TransferHideFromCarcassToInventory","TransferGutFromCarcassToInventory",
            "TransferGearFromCarcassToInventoryByWeight","SpawnQuarters","SpawnHideAndGutsAfterQuarter","MaybeGiveBonusItemsOnHarvest",
            "InterruptQuarter","InterruptHarvest","AccelerateTimeOfDay"}.All(protectedNames.Contains),"unguarded local path");
        Wired(view,"NativeConfirm","Prefix","Harvest::Guarded","Harvest::ConfirmNative");
        Wired(view,"NoNativeEffects","Prefix","Harvest::Guarded");
        var sites=M(view,"NoBodySites","TargetMethods").Body.Instructions.Where(i=>i.OpCode==OpCodes.Ldstr);
        var bodyType=enable.Parameters[1].ParameterType.Resolve();
        foreach(var i in sites) Check(bodyType.Methods.Single(d=>d.Name==(string)i.Operand) is {IsStatic:false,IsPublic:true},"body site "+i);
        Wired(view,"NoBodySites","Prefix","Harvest::IsProxy","ManagedAnimal::Hook");
        Wired(view,"NativeCancel","Prefix","Harvest::Bound","Harvest::Close");
        Wired(client,"BodyHarvest_Awake","Postfix","Behaviour::set_enabled");
        CheckPrefix(client,"SpawnRegion_Stun","Prefix","NetworkStone",true);
        CheckPrefix(client,"BodyHarvest_Awake","Postfix","KeepNativeHarvest",false);
        CheckPrefix(client,"BaseAiHook","Update","HeldPresentation",false);
        Wired(client,"SpawnRegion_Stun","Prefix","BaseAi::set_m_CurrentHP");
        Wired(client,"BaseAiHook","Update","BaseAi::get_m_CurrentHP","ClientSend::SendAnimalSync");
        Check(!client.GetTypes().SelectMany(t=>t.CustomAttributes).Any(a=>a.AttributeType.Name=="HarmonyPatch" &&
            a.ConstructorArguments.FirstOrDefault().Value is TypeReference target && target.FullName==panel.FullName),"stock panel conflict");
        Console.WriteLine($"IL GREEN: native Enable overload, selection and tool getters, scoped confirm/cancel, {protectedNames.Count} instance callbacks and separate static CollectArrows guard");
    }
}
