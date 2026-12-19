using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Il2Cpp;
using Il2CppTLD.IntBackedUnit;
using LiteNetLib;
using LiteNetLib.Utils;
using SkyCoop;
using UnityEngine;

namespace Carcass.ClientSide
{
    public static partial class Harvest
    {
        static readonly string[] Tools={"GEAR_Knife","GEAR_KnifeImprovised","GEAR_CougarClawKnife","GEAR_Hatchet","GEAR_HatchetImprovised"};
        static readonly Dictionary<string,BodyView> Views=new();
        static readonly Dictionary<string,float> Retry=new();
        static bool ready;
        static ClientSession session;
        static string focus, opened, notice;
        static int row;
        static int[] take;
        // A sent finish may already have debited the host. Its reply and inventory
        // recipient outlive the card, including a timeout followed by a new selection.
        sealed class Work
        {
            public readonly ClientSession State;
            public readonly PlayerManager Player;
            public readonly GearItem Blade;
            public readonly GearItem[] Loot;
            public readonly Message Request;
            public Work(string scene,Body body,int[] amounts,PlayerManager player,GearItem blade,GearItem[] loot)
            {
                State=new ClientSession(scene);
                State.Bodies.Add(body.Id,body);
                Request=State.Start(body,amounts);
                Player=player;
                Blade=blade;
                Loot=loot;
            }
            public void Grant(string prefab,int[] amounts) => Reward(this,amounts);
        }
        static Work work;
        static readonly Dictionary<Guid,Work> submitted=new();
        static Message Pending => work?.State.Pending;
        static PlayerManager owner;
        static Vector3 origin;
        const float Reach=2.9f, MovementTolerance=0.15f;
        static int transitionFrame=-1, returnFrame=-1, tracesLeft=80;
        static string nextFrameTrace;
        static float due, deadline, noticeEnd;
        static float Now => Time.realtimeSinceStartup;
        static void Say(string msg) { notice=msg; noticeEnd=Now+4; }
        static void Log(Exception e) => SkyCoop.Logger.Log(ConsoleColor.Red,"Carcass: "+e);
        public static void Install()
        {
            try {
                new HarmonyLib.Harmony("skycoop.carcass.v1").PatchAll(typeof(Harvest).Assembly);
                ready=true;
            } catch(Exception e) { Log(e); }
        }
        static void Send(Message m)
        {
            if (m!=null && ModMain.Client?.m_HostEndPoint?.ConnectionState==ConnectionState.Connected)
                ModMain.Client.SendToHost(m.Packet(Message.Request));
        }
        static void Trace(string step,PlayerManager pm,Message request=null)
        {
            if(tracesLeft==0) return;
            tracesLeft--;
            try {
                var context=InputManager.m_CurrentContext;
                var gear=pm ? pm.m_Gear : null;
                request??=work?.Request;
                SkyCoop.Logger.Log(ConsoleColor.Gray,$"Carcass input {step} frame={Time.frameCount} body={request?.Id??opened??focus} action={request?.Action} "+
                    $"mode={(pm?pm.GetControlMode().ToString():"-")} controller={pm && pm.IsCharacterControllerEnabled()} "+
                    $"inspect={pm && pm.IsInspectModeActive()} gear={(gear?gear.name:"-")} context={(context?context.name:"-")} "+
                    $"overlay={InterfaceManager.IsOverlayActiveImmediate()} cached={InterfaceManager.IsOverlayActiveCached()} "+
                    $"paused={GameManager.m_IsPaused} suspended={GameManager.s_IsGameplaySuspended} chat={SkyCoopClient.CanvasUI.m_ChatIsOpen} console={uConsole.m_On} "+
                    $"G={Press(KeyCode.G)} Esc={Press(KeyCode.Escape)} Enter={Press(KeyCode.Return)}");
            } catch(Exception e) { Log(e); }
        }
        static void Close(string reason)
        {
            if(opened!=null) {
                Trace("close/"+reason,owner);
                transitionFrame=Time.frameCount;
                nextFrameTrace="after-close";
            }
            var cancel=work!=null && !work.State.Finishing ? work.State.Cancel() : null;
            opened=null; focus=null; take=null; owner=null; work=null;
            Send(cancel);
        }
        static void ClearViews()
        {
            foreach(var view in Views.Values) view.Dispose();
            Views.Clear();
            Retry.Clear();
        }
        public static void Reset()
        {
            try { Close("reset"); ClearViews(); } catch(Exception e) { Log(e); }
            submitted.Clear();
            session=null; notice=null;
            try { ReleaseMenu(); } catch(Exception e) { Log(e); }
        }
        public static void Enter(string scene)
        {
            Reset();
            if (ready && !string.IsNullOrEmpty(scene) && scene!="Empty" && !scene.StartsWith("Menu")) session=new ClientSession(scene);
        }
        public static bool Receive(int type, NetDataReader reader)
        {
            if(type!=Message.Response) return false;
            try {
                var m=Message.Read(reader);
                if(session==null || m==null || session.Scene!=m.Scene) return true;
                if (m.Op is "reset" or "body" or "remove") {
                    if (m.Op=="reset") { Close("snapshot"); ClearViews(); }
                    session.Receive(m,Send,null);
                    if (m.Op=="remove" && m.Id!=null) {
                        if (opened==m.Id) Close("removed");
                        if (Views.Remove(m.Id,out var v)) v.Dispose();
                        Retry.Remove(m.Id);
                    }
                    return true;
                }
                // Use the existing protocol validator even for late replies. A
                // stale "started" for a cancelled request releases its own lease.
                var job=submitted.GetValueOrDefault(m.Action) ?? work;
                if(job==null) { session.Receive(m,Send,null); return true; }
                var state=job.State;
                var before=state.Pending;
                bool matching=before!=null && m.Action==before.Action && m.Id==before.Id;
                bool awaitingStart=matching && before.Token==Guid.Empty;
                try { state.Receive(m,Send,job.Grant); }
                finally {
                    if(matching && state.Pending==null) {
                        submitted.Remove(m.Action);
                        if(work==job) Close(m.Op);
                    }
                }
                if(awaitingStart && before.Token!=Guid.Empty) {
                    due=Now+before.Seconds+0.15f; deadline=due+12;
                    Trace("started",owner);
                }
                if(matching && m.Op=="denied") Say("Разделка недоступна. Проверьте остаток и расстояние.");
            } catch(Exception e) { Log(e); }
            return true;
        }
        static void Reward(Work job,int[] amounts)
        {
            // Permissions, distance, tool and prefabs were checked before sending
            // finish. A later pause or inspect must not discard a consumed grant.
            if (!job.Player || job.Player!=GameManager.GetPlayerManagerComponent())
                throw new InvalidOperationException("Получатель добычи больше недоступен.");
            Trace("grant",job.Player,job.Request);
            var blade=job.Blade;
            if (amounts[0]>0) GiveMeat(job.Player,job.Loot[0],amounts[0]);
            for(int i=1;i<amounts.Length;i++)
                for(int n=0;n<amounts[i];n++)
                    if (!Give(job.Player,job.Loot[i],PlayerManager.InventoryInstantiateFlags.EnableNotificationFlag))
                        throw new InvalidOperationException("Не удалось добавить "+Labels[i]);
            if (blade && blade.m_InPlayerInventory && !blade.IsWornOut()) {
                var tool=blade.m_BodyHarvestItem;
                if (tool && tool.m_HPDecreasePerHourUse>0)
                    blade.Degrade(tool.m_HPDecreasePerHourUse*Species.Seconds(amounts)/60f);
                else blade.DegradeOnUse();
            }
            GameManager.GetHungerComponent()?.RemoveReserveCalories(Species.Seconds(amounts)*1.5f);
            Say("Добыча добавлена в рюкзак.");
        }
        static GearItem Give(PlayerManager player,GearItem prefab,PlayerManager.InventoryInstantiateFlags flags)
        {
            bool previous=SkyCoopClient.GearsSync.s_NoSyncFlag;
            try {
                SkyCoopClient.GearsSync.s_NoSyncFlag=true;
                return player.InstantiateItemInPlayerInventory(prefab,1,1f,flags);
            } finally { SkyCoopClient.GearsSync.s_NoSyncFlag=previous; }
        }
        static float CaloriesPerKg(GearItem meat)
        {
            if (!meat || !meat.m_FoodItem) return 0;
            if (meat.m_FoodWeight && meat.m_FoodWeight.m_CaloriesPerKG>0)
                return meat.m_FoodWeight.m_CaloriesPerKG;
            float kilos=meat.WeightKG / ItemWeight.FromKilograms(1);
            return kilos>0 ? meat.m_FoodItem.m_CaloriesTotal/kilos : 0;
        }
        static void GiveMeat(PlayerManager player,GearItem prefab,int units)
        {
            float density=CaloriesPerKg(prefab);
            if (!(density>0) || !float.IsFinite(density)) throw new InvalidOperationException("Нет калорийности мяса");
            while(units>0) {
                int portion=Math.Min(units,Species.MeatUnitsPerKg);
                float kg=(float)portion/Species.MeatUnitsPerKg;
                var meat=Give(player,prefab,PlayerManager.InventoryInstantiateFlags.DoNotStack);
                if (!meat || !meat.m_FoodItem) throw new InvalidOperationException("Не удалось добавить мясо");
                meat.WeightKG=ItemWeight.FromKilograms(kg);
                meat.m_FoodItem.m_CaloriesTotal=density*kg;
                meat.m_FoodItem.m_CaloriesRemaining=density*kg;
                units-=portion;
            }
        }
        static bool Playable() => ready && session!=null && ModMain.Client?.m_IsReady==true &&
            ModMain.Client.m_HostEndPoint?.ConnectionState==ConnectionState.Connected &&
            session.Scene==ModMain.GetCurrentSceneName() && !SkyCoopClient.Minimalizer.s_LoadingFlag;
        static bool Eligible(PlayerManager pm) => pm && pm.GetControlMode()==PlayerControlMode.Normal &&
            !GameManager.s_IsGameplaySuspended && !GameManager.m_IsPaused && !SkyCoopClient.CanvasUI.m_ChatIsOpen &&
            !uConsole.m_On && !InterfaceManager.IsOverlayActiveImmediate() && !pm.IsInspectModeActive() &&
            pm.IsCharacterControllerEnabled() && GameManager.GetConditionComponent() && !GameManager.GetConditionComponent().IsConsideredDead();
        static GearItem FindBlade()
        {
            var inventory=GameManager.GetInventoryComponent();
            if(inventory) foreach(string name in Tools) {
                var item=inventory.GetHighestConditionGearThatMatchesName(name);
                if(item && !item.IsWornOut()) return item;
            }
            return null;
        }
        public static Comps.NetworkPlayer.Actions Activity(Comps.NetworkPlayer.Actions original)
        {
            var job=Pending;
            return original==Comps.NetworkPlayer.Actions.None && job!=null && job.Token!=Guid.Empty
                ? Comps.NetworkPlayer.Actions.Harvesting : original;
        }
        static bool Press(KeyCode key) => Input.GetKeyDown(key);
        static bool Hit(BodyView view,Ray ray,float best,out float hit) =>
            view.Bounds.IntersectRay(ray,out hit) && hit<best &&
            !Physics.Raycast(ray,Mathf.Max(0,hit-0.1f),Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore);
        static bool StillInFocus(Body body)
        {
            var camera=GameManager.GetMainCamera();
            var player=GameManager.GetPlayerTransform();
            return camera && player && Vector3.Distance(player.position,BodyView.Position(body))<=Reach &&
                Views.TryGetValue(body.Id,out var view) && Hit(view,new Ray(camera.transform.position,camera.transform.forward),4f,out _);
        }
        public static void Update()
        {
            try { Frame(); } catch(Exception e) { Log(e); Close("error"); }
        }
        static void Frame()
        {
            focus=null;
            if (!Playable()) {
                if (opened!=null) Close("unavailable");
                if (session!=null && ModMain.Client?.m_HostEndPoint?.ConnectionState!=ConnectionState.Connected) Reset();
                return;
            }
            var pm=GameManager.GetPlayerManagerComponent();
            if(nextFrameTrace!=null && Time.frameCount!=transitionFrame) {
                Trace(nextFrameTrace,pm);
                nextFrameTrace=null;
            }
            var transform=GameManager.GetPlayerTransform();
            var camera=GameManager.GetMainCamera();
            if (!pm || !transform || !camera) { if(opened!=null) Close("no-player-or-camera"); return; }
            Vector3 position=transform.position;
            var ray=new Ray(camera.transform.position,camera.transform.forward);
            float best=4f;
            foreach(var b in session.Bodies.Values) {
                float distance=Vector3.Distance(position,BodyView.Position(b));
                if(distance>80f) {
                    if(Views.Remove(b.Id,out var far)) far.Dispose();
                    continue;
                }
                if(!Views.TryGetValue(b.Id,out var view)) {
                    if(Retry.TryGetValue(b.Id,out var next) && Now<next) continue;
                    try { Views[b.Id]=view=BodyView.Create(b); Retry.Remove(b.Id); }
                    catch(Exception e) { Log(e); Retry[b.Id]=Now+15f; continue; }
                }
                if(distance<=Reach && Hit(view,ray,best,out var hit)) {
                    focus=b.Id; best=hit;
                }
            }
            if(opened==null) {
                if (focus==null) return;
                if (!Eligible(pm) || transitionFrame==Time.frameCount) {
                    if(Press(KeyCode.G) && transitionFrame!=Time.frameCount) Trace("blocked/G",pm);
                    focus=null; return;
                }
                if (!Press(KeyCode.G)) return;
                notice=null; opened=focus; owner=pm; row=Array.FindIndex(session.Bodies[focus].Left,n=>n>0); take=new int[Species.Slots];
                origin=position;
                transitionFrame=Time.frameCount;
                Trace("open/G",pm);
                nextFrameTrace="after-open";
                return;
            }
            if(!session.Bodies.TryGetValue(opened,out var body)) { Close("removed"); return; }
            if(pm!=owner || !Eligible(pm)) { Close("control"); return; }
            if(Vector3.Distance(position,BodyView.Position(body))>Reach) { Close("range"); return; }
            if(Vector3.Distance(position,origin)>MovementTolerance) { Close("movement"); return; }
            if(transitionFrame==Time.frameCount) return;
            if(Press(KeyCode.Backspace)) { Close("Backspace"); return; }
            if(Press(KeyCode.G)) { Close("G"); return; }
            // CanvasUI.Update runs later in this very frame and reads main Return.
            if(Press(KeyCode.Return)) returnFrame=Time.frameCount;
            if(work!=null) {
                if (Now>deadline) { Close("timeout"); return; }
                if(work.State.Finishing) return;
                if (Species.NeedsBlade(take) && (!work.Blade || !work.Blade.m_InPlayerInventory || work.Blade.IsWornOut())) { Close("tool"); return; }
                if (Pending.Token!=Guid.Empty && Now>=due) {
                    var finish=work.State.Finish();
                    submitted.Add(finish.Action,work);
                    Trace("finish",pm);
                    Send(finish);
                }
                return;
            }
            UpdateSelection(body);
            if(!Press(KeyCode.Return) && !Press(KeyCode.KeypadEnter)) return;
            if(!Species.Fits(take,body.Left)) { Say("Проверьте выбранное количество."); return; }
            var blade=Species.NeedsBlade(take)?FindBlade():null;
            if(Species.NeedsBlade(take) && !blade) { Say("Нужен исправный нож или топор."); return; }
            var loot=BodyView.ResolveLoot(body,take);
            float density=loot!=null && take[0]>0 ? CaloriesPerKg(loot[0]) : 1;
            if(loot==null || !(density>0) || !float.IsFinite(density)) { Say("Игра не нашла предмет для выбранной части."); return; }
            deadline=Now+10;
            work=new Work(session.Scene,body,take,pm,blade,loot);
            Trace("start",pm);
            Send(work.Request);
        }

        [HarmonyPatch(typeof(SkyCoopClient.CanvasUI),nameof(SkyCoopClient.CanvasUI.ToggleChat))]
        static class HarvestReturn
        {
            static bool Prefix() => returnFrame!=Time.frameCount || SkyCoopClient.CanvasUI.m_ChatIsOpen;
        }
    }

    static class ManagedAnimal
    {
        internal static Comps.BaseAiHook Hook(Component c) => ModMain.IsMultiplayer() && c ? c.GetComponentInParent<Comps.BaseAiHook>() : null;
    }
    [HarmonyPatch(typeof(BaseAi),nameof(BaseAi.EnterDead))]
    static class NotifyDeath
    {
        static bool Prefix(BaseAi __instance)
        {
            var hook=ManagedAnimal.Hook(__instance);
            if (!hook) return true;
            __instance.m_CurrentHP=0;
            // Keep the network hook alive to retry its normal owner update until server removal.
            // Suppress the native transition that can create a second, local carcass.
            if (hook.m_IsActor || !__instance.m_Animator) return false;
            var t=__instance.m_NavMeshAgent ? __instance.m_NavMeshAgent.transform : __instance.transform;
            ClientSend.SendAnimalSync(hook.m_GUID,t.position,t.rotation,(int)AiMode.Dead,__instance.m_Animator,
                false,0,0,(int)__instance.m_PreviousMode,Vector3.zero,0,false);
            return false;
        }
    }
    [HarmonyPatch(typeof(BaseAi),nameof(BaseAi.ProcessDead))]
    static class NoLocalDeadUpdate { static bool Prefix(BaseAi __instance) => !ManagedAnimal.Hook(__instance); }
    [HarmonyPatch(typeof(WildlifeItemInteraction),nameof(WildlifeItemInteraction.PerformInteraction))]
    static class NoPortableInteraction { static bool Prefix(WildlifeItemInteraction __instance) => !ManagedAnimal.Hook(__instance); }
    [HarmonyPatch(typeof(BaseAi),nameof(BaseAi.SpawnCarcassPickup))]
    static class NoCarcassPickup { static bool Prefix(BaseAi __instance) => !ManagedAnimal.Hook(__instance); }
    [HarmonyPatch(typeof(BaseAi),nameof(BaseAi.MaybeSpawnCarcassSiteIfFarEnough))]
    static class NoCarcassSite { static bool Prefix(BaseAi __instance) => !ManagedAnimal.Hook(__instance); }
    [HarmonyPatch(typeof(WildlifeItem),nameof(WildlifeItem.PickupWildlifeItem))]
    static class NoWildlifePickup { static bool Prefix(WildlifeItem __instance) => !ManagedAnimal.Hook(__instance); }
    [HarmonyPatch(typeof(WildlifeItem),nameof(WildlifeItem.SpawnCarcass))]
    static class NoPortableCarcass { static bool Prefix(WildlifeItem __instance) => !ManagedAnimal.Hook(__instance); }
    [HarmonyPatch(typeof(BodyHarvest),nameof(BodyHarvest.InteractWithBodyHarvest))]
    static class NoLocalHarvest { static bool Prefix(BodyHarvest __instance) => !ManagedAnimal.Hook(__instance); }
}
