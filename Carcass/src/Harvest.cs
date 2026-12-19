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
    public static class Harvest
    {
        static readonly string[] Labels={"Мясо, кг","Шкура","Кишки","Пух","Коготь"};
        static readonly string[] Tools={"GEAR_Knife","GEAR_KnifeImprovised","GEAR_CougarClawKnife","GEAR_Hatchet","GEAR_HatchetImprovised"};
        static readonly Dictionary<string,BodyView> Views=new();
        static readonly Dictionary<string,float> Retry=new();
        static bool ready;
        static ClientSession session;
        static string focus, opened, notice;
        static int row;
        static int[] take;
        static GearItem blade;
        static GearItem[] loot;
        static PlayerManager owner;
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
        static void Close()
        {
            var cancel=session?.Cancel();
            opened=null; focus=null; take=null; blade=null; loot=null;
            try {
                if (owner && owner.GetControlMode()==PlayerControlMode.Locked) owner.SetControlMode(PlayerControlMode.Normal);
            } finally { owner=null; Send(cancel); }
        }
        static void ClearViews()
        {
            foreach(var view in Views.Values) view.Dispose();
            Views.Clear();
            Retry.Clear();
        }
        public static void Reset()
        {
            try { Close(); ClearViews(); } catch(Exception e) { Log(e); }
            session=null; notice=null;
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
                var before=session.Pending;
                if (m.Op=="reset") { Close(); ClearViews(); }
                session.Receive(m,Send,Reward);
                if (m.Op=="remove" && m.Id!=null) {
                    if (opened==m.Id) Close();
                    if (Views.Remove(m.Id,out var v)) v.Dispose();
                    Retry.Remove(m.Id);
                }
                if (before!=null && m.Action==before.Action) {
                    if (m.Op=="started" && before.Token==m.Token && m.Token!=Guid.Empty) {
                        due=Now+before.Seconds+0.15f; deadline=due+12;
                    }
                    if (m.Op=="denied") { Close(); Say("Разделка недоступна. Проверьте остаток и расстояние."); }
                }
            } catch(Exception e) { Log(e); Close(); }
            return true;
        }
        static void Reward(string prefab,int[] amounts)
        {
            // ClientSession has consumed the one matching token before entering game code.
            try {
                if (!owner || loot==null || opened==null || !Playable() || !Eligible(owner,true)) return;
                if (Species.NeedsBlade(amounts) && (!blade || !blade.m_InPlayerInventory || blade.IsWornOut())) return;
                if (amounts[0]>0) GiveMeat(loot[0],amounts[0]);
                for(int i=1;i<amounts.Length;i++)
                    for(int n=0;n<amounts[i];n++)
                        if (!Give(loot[i],PlayerManager.InventoryInstantiateFlags.EnableNotificationFlag))
                            throw new InvalidOperationException("Не удалось добавить "+Labels[i]);
                if (blade) {
                    var tool=blade.m_BodyHarvestItem;
                    if (tool && tool.m_HPDecreasePerHourUse>0)
                        blade.Degrade(tool.m_HPDecreasePerHourUse*Species.Seconds(amounts)/60f);
                    else blade.DegradeOnUse();
                }
                GameManager.GetHungerComponent()?.RemoveReserveCalories(Species.Seconds(amounts)*1.5f);
                Say("Добыча добавлена в рюкзак.");
            } finally { Close(); }
        }
        static GearItem Give(GearItem prefab,PlayerManager.InventoryInstantiateFlags flags)
        {
            bool previous=SkyCoopClient.GearsSync.s_NoSyncFlag;
            try {
                SkyCoopClient.GearsSync.s_NoSyncFlag=true;
                return owner.InstantiateItemInPlayerInventory(prefab,1,1f,flags);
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
        static void GiveMeat(GearItem prefab,int units)
        {
            float density=CaloriesPerKg(prefab);
            if (!(density>0) || !float.IsFinite(density)) throw new InvalidOperationException("Нет калорийности мяса");
            while(units>0) {
                int portion=Math.Min(units,Species.MeatUnitsPerKg);
                float kg=(float)portion/Species.MeatUnitsPerKg;
                var meat=Give(prefab,PlayerManager.InventoryInstantiateFlags.DoNotStack);
                if (!meat || !meat.m_FoodItem) throw new InvalidOperationException("Не удалось добавить мясо");
                meat.WeightKG=ItemWeight.FromKilograms(kg);
                meat.m_FoodItem.m_CaloriesTotal=density*kg;
                meat.m_FoodItem.m_CaloriesRemaining=density*kg;
                units-=portion;
            }
        }
        static string Amount(int slot,int n) => slot==0
            ? ((float)n/Species.MeatUnitsPerKg).ToString("0.##",System.Globalization.CultureInfo.GetCultureInfo("ru-RU"))
            : n.ToString();
        static bool Playable() => ready && session!=null && ModMain.Client?.m_IsReady==true &&
            ModMain.Client.m_HostEndPoint?.ConnectionState==ConnectionState.Connected &&
            session.Scene==ModMain.GetCurrentSceneName() && !SkyCoopClient.Minimalizer.s_LoadingFlag;
        static bool Eligible(PlayerManager pm,bool locked) => pm && !GameManager.s_IsGameplaySuspended && !GameManager.m_IsPaused &&
            !InterfaceManager.IsOverlayActiveImmediate() && GameManager.GetConditionComponent() &&
            !GameManager.GetConditionComponent().IsConsideredDead() &&
            pm.GetControlMode()==(locked?PlayerControlMode.Locked:PlayerControlMode.Normal);
        static GearItem FindBlade()
        {
            var inventory=GameManager.GetInventoryComponent();
            if(inventory) foreach(string name in Tools) {
                var item=inventory.GetHighestConditionGearThatMatchesName(name);
                if(item && !item.IsWornOut()) return item;
            }
            return null;
        }
        static string AnimalName(string prefab) => Species.Group(prefab) switch {
            "deer"=>prefab=="WILDLIFE_Doe"?"Лань":"Олень","wolf"=>"Волк","bear"=>"Медведь","moose"=>"Лось",
            "rabbit"=>"Заяц","bird"=>"Куропатка","cougar"=>"Пума",_=>"Туша"
        };
        public static Comps.NetworkPlayer.Actions Activity(Comps.NetworkPlayer.Actions original)
        {
            var job=session?.Pending;
            return original==Comps.NetworkPlayer.Actions.None && job!=null && job.Token!=Guid.Empty
                ? Comps.NetworkPlayer.Actions.Harvesting : original;
        }
        static bool Press(KeyCode key) => Input.GetKeyDown(key);
        public static void Update()
        {
            try { Frame(); } catch(Exception e) { Log(e); Close(); }
        }
        static void Frame()
        {
            if (!Playable()) {
                if (opened!=null) Close();
                if (session!=null && ModMain.Client?.m_HostEndPoint?.ConnectionState!=ConnectionState.Connected) Reset();
                return;
            }
            var pm=GameManager.GetPlayerManagerComponent();
            var transform=GameManager.GetPlayerTransform();
            var camera=GameManager.GetMainCamera();
            if (!pm || !transform || !camera) { if(opened!=null) Close(); return; }
            Vector3 position=transform.position;
            var ray=new Ray(camera.transform.position,camera.transform.forward);
            float best=4f;
            focus=null;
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
                if(distance<=2.9f && view.Bounds.IntersectRay(ray,out var hit) && hit<best &&
                    !Physics.Raycast(ray,Mathf.Max(0,hit-0.1f),Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore)) {
                    focus=b.Id; best=hit;
                }
            }
            if(opened==null) {
                if (focus==null) return;
                if (!Eligible(pm,false)) { focus=null; return; }
                if (!Press(KeyCode.G)) return;
                notice=null; opened=focus; owner=pm; row=Array.FindIndex(session.Bodies[focus].Left,n=>n>0); take=new int[Species.Slots];
                pm.SetControlMode(PlayerControlMode.Locked);
                return;
            }
            if(!session.Bodies.TryGetValue(opened,out var body) || !Eligible(pm,true) ||
                Vector3.Distance(position,BodyView.Position(body))>2.9f || (!session.Finishing && (Press(KeyCode.Backspace) || Press(KeyCode.Escape)))) {
                Close(); return;
            }
            if(session.Pending!=null) {
                if (Now>deadline || (Species.NeedsBlade(take) && (!blade || !blade.m_InPlayerInventory || blade.IsWornOut()))) { Close(); return; }
                if (session.Pending.Token!=Guid.Empty && Now>=due && !session.Finishing) Send(session.Finish());
                return;
            }
            for(int i=0;i<take.Length;i++) take[i]=Math.Min(take[i],body.Left[i]);
            if (body.Left[row]==0) row=Array.FindIndex(body.Left,n=>n>0);
            if(Press(KeyCode.UpArrow) || Press(KeyCode.DownArrow)) {
                int step=Input.GetKeyDown(KeyCode.UpArrow)?-1:1;
                do {row=(row+step+Species.Slots)%Species.Slots;} while(body.Left[row]==0);
            }
            int stepSize=row==0 && (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)) ? Species.MeatUnitsPerKg : 1;
            if(Press(KeyCode.Home)) take[row]=0;
            if(Press(KeyCode.End)) take[row]=body.Left[row];
            if(Press(KeyCode.LeftArrow)) take[row]=Math.Max(0,take[row]-stepSize);
            if(Press(KeyCode.RightArrow)) take[row]=Math.Min(body.Left[row],take[row]+stepSize);
            if(!Press(KeyCode.Return) && !Press(KeyCode.KeypadEnter)) return;
            if(!Species.Fits(take,body.Left)) { Say("Проверьте выбранное количество."); return; }
            blade=Species.NeedsBlade(take)?FindBlade():null;
            if(Species.NeedsBlade(take) && !blade) { Say("Нужен исправный нож или топор."); return; }
            loot=BodyView.ResolveLoot(body,take);
            float density=loot!=null && take[0]>0 ? CaloriesPerKg(loot[0]) : 1;
            if(loot==null || !(density>0) || !float.IsFinite(density)) { Say("Игра не нашла предмет для выбранной части."); return; }
            deadline=Now+10;
            Send(session.Start(body,take));
        }
        public static void Draw()
        {
            if(session==null) return;
            float w=Mathf.Min(Screen.width-20,480), x=(Screen.width-w)/2;
            if(opened!=null && session.Bodies.TryGetValue(opened,out var body)) {
                float y=(Screen.height-300)/2;
                GUI.Box(new Rect(x,y,w,300),"Разделка  ·  "+AnimalName(body.Prefab));
                string lines="";
                for(int i=0;i<Species.Slots;i++) {
                    if(Species.Stock(body.Prefab)[i]==0) continue;
                    lines+=(i==row?"▶  ":"     ")+Labels[i]+"     "+Amount(i,take[i])+" из "+Amount(i,body.Left[i])+"\n";
                }
                string action=session.Pending==null
                    ? "↑ ↓  Выбрать часть     ← →  Количество\nShift  Шаг 1 кг     Home / End  Ничего / Всё\nEnter  Начать     Backspace  Закрыть"
                    : session.Pending.Token==Guid.Empty?"Запрос хосту…":session.Finishing?"Получение добычи…":
                    "Разделка…  "+Mathf.CeilToInt(Mathf.Max(0,due-Now))+" с     Backspace  Отменить";
                GUI.Label(new Rect(x+24,y+36,w-48,240),lines+"\n"+
                    (Species.NeedsBlade(take)?"Нужен нож или топор":"Руками")+"   ·   "+Species.Seconds(take)+" с\n\n"+action);
            } else if(focus!=null && session.Bodies.TryGetValue(focus,out var hover))
                GUI.Box(new Rect(x,Screen.height*0.68f,w,32),"G   Разделать   ·   "+AnimalName(hover.Prefab));
            if(notice!=null && Now<noticeEnd) GUI.Box(new Rect(x,Screen.height*0.82f,w,38),notice);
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
