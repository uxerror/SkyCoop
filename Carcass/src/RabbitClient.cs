using System;
using System.Collections.Generic;
using HarmonyLib;
using Il2Cpp;
using LiteNetLib;
using SkyCoop;
using SkyCoopClient;
using UnityEngine;

namespace Carcass.ClientSide
{
    public static partial class Harvest
    {
        sealed class Carry
        {
            public Message Request;
            public Body Source;
            public BodyView View;
            public PlayerManager Player;
            public ClientSession Session;
            public SkyCoop.Client Connection;
            public object Peer;
            public GearItem Prefab;
            public GameObject Model;
            public WildlifeItem Item, HandItem;
            public bool Picking, Settling, Cleaning, AwaitRelease;
            public int PickupFrame;
            public float Deadline;
        }
        static readonly Dictionary<string,Message> stuns=new();
        static readonly HashSet<string> endedStuns=new();
        static Carry carry;
        // A submitted pickup or kill may already be on disk. Keep its recipient
        // until the host answers, independently of the visible hand and its timer.
        const int MaxPendingRabbits=8;
        static readonly List<Carry> pendingRabbits=new();
        static bool RabbitUnsettled(string id) => pendingRabbits.Exists(c=>c.Source.Id==id);
        // Separate stage budgets keep a noisy raycast from hiding a later grant.
        static readonly Dictionary<string,int> rabbitSamples=new();
        internal static void RabbitLog(string stage,string id,string detail)
        {
            int count=rabbitSamples.GetValueOrDefault(stage);
            if(count>=16) return;
            rabbitSamples[stage]=count+1;
            SkyCoop.Logger.Log(ConsoleColor.Gray,$"Carcass rabbit/{stage} scene={session?.Scene} body={id} frame={Time.frameCount} {detail}");
        }
        static readonly List<WildlifeItem> retiredHands=new();
        static bool Retired(WildlifeItem item) => item && retiredHands.Contains(item);
        internal static bool BlockLocalCarcass(WildlifeItem item) => !item || Retired(item) || IsHand(carry,item) || ManagedAnimal.WildHook(item);

        // Invoked at the start of the installed Stun prefix, before its actor veto/HP write.
        public static bool NetworkStone(BaseAi ai)
        {
            var hook=ManagedAnimal.Hook(ai);
            if(!hook || !ai.Rabbit) return false;
            if(Playable() && (carry==null || carry.Model!=ai.gameObject) && Guid.TryParseExact(hook.m_GUID,"D",out _))
                Send(new Message{Op="stone",Scene=session.Scene,Id=hook.m_GUID,Version=1,Action=Guid.NewGuid()});
            return true;
        }

        // The carried presentation has its own short-lived hook. It has no controller slot
        // or PDID in the server's live dictionary and must never send an animal update.
        public static bool HeldPresentation(Comps.BaseAiHook hook) =>
            carry!=null && carry.Model && hook && hook.gameObject==carry.Model;

        public static bool KeepNativeHarvest(BodyHarvest target)
        {
            if(IsProxy(target)) return true;
            if(!target) return false;
            var gear=target.GetComponentInParent<GearItem>();
            return gear && gear.name.Replace("(Clone)","").Trim()=="GEAR_RabbitCarcass" && !ManagedAnimal.Hook(gear);
        }

        // Only a component owned by this exact gear can back its inventory
        // actions. A serialized cache can be empty, stale or reference an asset.
        static BodyHarvest RabbitBody(GearItem gear,string stage,string id)
        {
            var cached=gear ? gear.m_BodyHarvest : null;
            var component=gear ? gear.GetComponent<BodyHarvest>() : null;
            if(gear && !component) {
                var child=gear.gameObject.GetComponentInChildren<BodyHarvest>(true);
                if(child && child.GetComponentInParent<GearItem>()==gear) component=child;
            }
            RabbitLog(stage,id,$"gear={(gear?gear.name:"-")} instance={(gear?gear.GetInstanceID():0)} cached={(bool)cached} component={(bool)component} same={component && component==cached}");
            return component;
        }
        static void InventorySample(string stage,GearItem gear)
        {
            if(session==null || !gear || !gear.m_InPlayerInventory || gear.name.Replace("(Clone)","").Trim()!="GEAR_RabbitCarcass") return;
            var target=RabbitBody(gear,stage,"inventory");
            if(target) RabbitLog(stage+"-state","inventory",$"instance={gear.GetInstanceID()} enabled={target.enabled} init={target.m_HasInitialized} resources={target.AreResourcesAvailable()}");
        }
        [HarmonyPatch(typeof(Panel_Inventory),nameof(Panel_Inventory.OnHarvest))]
        static class InventoryRabbitHarvest
        {
            static void Prefix(Panel_Inventory __instance)
            {
                if(session==null) return;
                try { InventorySample("inventory-action",__instance.GetCurrentlySelectedItem()?.m_GearItem); }
                catch(Exception e) { RabbitLog("inventory-trace-error","inventory",e.Message); }
            }
        }
        static void RabbitGround(PlayerManager player,Body b,string reason)
        {
            if(RabbitUnsettled(b.Id)) { Say("Ожидается ответ сервера о тушке зайца."); return; }
            OpenGroundPanel(player,b);
            RabbitLog("ground",b.Id,"panel v="+b.Version+" left="+string.Join(",",b.Left));
            Say(reason+" Разделайте тушку на земле.");
        }
        static void RequestRabbit(PlayerManager player,Body b,Message stun)
        {
            ForgetDetachedRabbits();
            // A live claim may turn into a kill. The single active hand keeps
            // this slot available until its player makes that choice.
            if(pendingRabbits.Count>=MaxPendingRabbits) {
                Say("Дождитесь ответов сервера на предыдущие запросы зайцев.");
                return;
            }
            GearItem prefab=null;
            BodyHarvest target=null;
            try {
                prefab=BodyView.RabbitGear();
                target=RabbitBody(prefab,"preflight",b.Id);
            } catch(Exception e) { RabbitLog("preflight-error",b.Id,e.Message); }
            if(!target) {
                if(stun==null) RabbitGround(player,b,"Не удалось подготовить тушку для рюкзака.");
                else Say("Не удалось подготовить тушку. Оставьте зайца на земле.");
                return;
            }
            var req=new Message{Op=stun==null?"pickup":"claim",Scene=session.Scene,Id=b.Id,
                Action=Guid.NewGuid(),Version=b.Version,Token=stun?.Token??Guid.Empty};
            Trace("rabbit/"+req.Op,player,req);
            carry=new Carry{Request=req,Source=b,Prefab=prefab,Player=player,Connection=ModMain.Client,Peer=ModMain.Client.m_HostEndPoint,
                Session=session,View=Views[b.Id],Deadline=Now+10};
            transitionFrame=Time.frameCount;
            if(req.Op=="pickup") pendingRabbits.Add(carry);
            RabbitLog("request",b.Id,$"op={req.Op} action={req.Action} v={req.Version}");
            Send(req);
        }
        static Message Choice(Message m,string op) => new Message{Op=op,Id=m.Id,Scene=m.Scene,
            Version=m.Version,Token=m.Token,Action=m.Action};
        static bool SameRecipient(Carry c) => c.Session==session && c.Connection==ModMain.Client &&
            c.Peer==c.Connection.m_HostEndPoint && c.Connection.m_HostEndPoint?.ConnectionState==ConnectionState.Connected &&
            c.Session.Scene==ModMain.GetCurrentSceneName() && !Minimalizer.s_LoadingFlag &&
            c.Player && c.Player==GameManager.GetPlayerManagerComponent();
        static bool Attached(Carry c) => c!=null && ready && ModMain.Client?.m_IsReady==true && SameRecipient(c);
        static void ForgetDetachedRabbits() => pendingRabbits.RemoveAll(c=>!SameRecipient(c));
        static bool SameAction(Carry c,Message m) =>
            m.Action==c.Request.Action && m.Id==c.Request.Id && m.Version==c.Request.Version;
        static bool IsHand(Carry c,WildlifeItem item) => c!=null && item &&
            (item==c.Item || item==c.HandItem || (c.Model && item.m_BaseAi && item.m_BaseAi.gameObject==c.Model));
        internal static bool PermitPickup(WildlifeItem item) => carry?.Picking==true && IsHand(carry,item);

        static void TakeInHands(Carry c)
        {
            var pos=BodyView.Position(c.Source);
            c.Model=AnimalsManager.SpawnAnimal("WILDLIFE_Rabbit",Guid.NewGuid().ToString(),"",pos,
                Quaternion.identity,-1,0,false);
            if(!c.Model) throw new InvalidOperationException("missing live rabbit prefab");
            var ai=c.Model.GetComponent<BaseAi>();
            c.Item=c.Model.GetComponent<WildlifeItem>();
            if(!ai || !c.Item) throw new InvalidOperationException("live rabbit lacks native wildlife item");
            ai.m_CurrentHP=ai.m_MaxHP;
            ai.m_StunPosition=pos;
            ai.ResetStunTimer();
            ai.SetAiMode(AiMode.Stunned);
            c.Item.enabled=true;
            bool sync=GearsSync.s_NoSyncFlag;
            GearsSync.s_NoSyncFlag=true;
            c.Picking=c.AwaitRelease=true; c.PickupFrame=Time.frameCount;
            try { c.Item.PickupWildlifeItem(); }
            finally { c.Picking=false; GearsSync.s_NoSyncFlag=sync; }
            var inHand=c.Player.m_ItemInHands?.m_WildlifeItem;
            if(IsHand(c,inHand)) c.HandItem=inHand;
            if(!c.Item.m_PickedUp && !IsHand(c,c.HandItem))
                throw new InvalidOperationException("native pickup did not take ownership");
        }
        static void CleanHand(Carry c)
        {
            if(c==null || (!c.Model && !c.Item && !c.HandItem) || c.Cleaning) return;
            c.Cleaning=true;
            bool sync=GearsSync.s_NoSyncFlag;
            GearsSync.s_NoSyncFlag=true;
            try {
                var inHand=c.Player && c.Player==GameManager.GetPlayerManagerComponent() ?
                    c.Player.m_ItemInHands?.m_WildlifeItem : null;
                if(c.Item && !Retired(c.Item)) retiredHands.Add(c.Item);
                if(IsHand(c,c.HandItem) && !Retired(c.HandItem)) retiredHands.Add(c.HandItem);
                if(c.Player!=GameManager.GetPlayerManagerComponent() && IsHand(c,c.HandItem) &&
                    c.HandItem.gameObject!=c.Model) UnityEngine.Object.Destroy(c.HandItem.gameObject);
                if(IsHand(c,inHand) && !Retired(inHand)) retiredHands.Add(inHand);
                if(IsHand(c,inHand)) inHand.OnReleased();
                else if(c.Player==GameManager.GetPlayerManagerComponent() && c.Item && c.Item.m_PickedUp)
                    c.Item.OnReleased();
            } catch(Exception e) { Log(e); }
            finally {
                GearsSync.s_NoSyncFlag=sync;
                try { if(c.Model) AnimalsManager.HandleRemove(c.Model,"(rabbit hand finished)"); }
                catch(Exception e) { Log(e); if(c.Model) UnityEngine.Object.Destroy(c.Model); }
                finally { c.Model=null; c.Item=null; c.HandItem=null; c.Cleaning=false; }
            }
        }
        static void AbandonRabbit()
        {
            var c=carry;
            if(c==null) return;
            try {
                if(c.Request.Op=="held" && !c.Settling && c.Connection==ModMain.Client && c.Peer==c.Connection.m_HostEndPoint)
                    { c.Settling=true; Send(Choice(c.Request,"release")); }
            } finally { CleanHand(c); if(carry==c) carry=null; }
        }
        static void ClearRabbits(bool newSession=true)
        {
            try { AbandonRabbit(); } catch(Exception e) { Log(e); }
            stuns.Clear();
            if(newSession) { endedStuns.Clear(); pendingRabbits.Clear(); }
        }
        static void RabbitFrame()
        {
            ForgetDetachedRabbits();
            retiredHands.RemoveAll(item=>!item);
            if(carry?.AwaitRelease==true && Time.frameCount!=carry.PickupFrame && InteractionReleased())
                carry.AwaitRelease=false;
            if(carry!=null && (!Attached(carry) || Now>=carry.Deadline)) AbandonRabbit();
        }
        static bool FinishHand(WildlifeItem item,bool kill)
        {
            var c=carry;
            if(!IsHand(c,item)) return item && !Retired(item) && (!kill || !ManagedAnimal.WildHook(item));
            if(c.Cleaning) return !kill;
            if(!c.Settling && c.Request.Op=="held" && Attached(c)) {
                c.Settling=true;
                Trace(kill?"rabbit/kill":"rabbit/release",c.Player,c.Request);
                c.Deadline=Now+10;
                // Let the game finish the hold through its normal release cleanup.
                // Its kill callback independently spawns gear and cannot run here.
                try { CleanHand(c); }
                finally {
                    if(SameRecipient(c)) {
                        if(kill) pendingRabbits.Add(c);
                        Send(Choice(c.Request,kill?"kill":"release"));
                    }
                }
            }
            return false;
        }
        [HarmonyPatch(typeof(WildlifeItem),nameof(WildlifeItem.IsActionAllowed))]
        static class HandChoiceInput
        {
            static bool Prefix(WildlifeItem __instance) =>
                !IsHand(carry,__instance) || carry.Picking || (!carry.AwaitRelease && !carry.Settling);
        }
        [HarmonyPatch(typeof(WildlifeItem),nameof(WildlifeItem.DoImmediateRelease))]
        static class ImmediateRelease
        {
            static bool Prefix(WildlifeItem __instance) => FinishHand(__instance,false);
        }
        [HarmonyPatch(typeof(WildlifeItem),nameof(WildlifeItem.OnKilled))]
        static class HandKill { static bool Prefix(WildlifeItem __instance) => FinishHand(__instance,true); }
        [HarmonyPatch(typeof(WildlifeItem),nameof(WildlifeItem.OnReleased))]
        static class HandRelease { static bool Prefix(WildlifeItem __instance) => FinishHand(__instance,false); }

        static void HideStun(string id)
        {
            stuns.Remove(id);
            if(Views.Remove(id,out var view)) view.Dispose();
            Retry.Remove(id);
        }
        static Carry ConsumeRabbit(Message m)
        {
            ForgetDetachedRabbits();
            var c=pendingRabbits.Find(p=>SameAction(p,m) && p.Request.Token==m.Token);
            if(c==null) return null;
            pendingRabbits.Remove(c); // consume before calling into the inventory
            if(carry==c) carry=null;
            return c;
        }
        static bool RabbitMessage(Message m)
        {
            if(m.Op is not ("stunned" or "hidden" or "escaped" or "held" or "carried" or "rabbit-denied")) return false;
            if(!Guid.TryParseExact(m.Id,"D",out _)) return true;
            if(m.Op=="stunned") {
                if(m.Body?.Valid()==true && m.Body.WholeRabbit && m.Id==m.Body.Id && m.Token!=Guid.Empty &&
                    !endedStuns.Contains(m.Id) && stuns.TryAdd(m.Id,m)) RabbitLog("stunned",m.Id,"v="+m.Version);
                return true;
            }
            var c=carry;
            if(m.Op is "hidden" or "escaped") {
                if(m.Token==Guid.Empty || (stuns.TryGetValue(m.Id,out var shown) && shown.Token!=m.Token)) return true;
                endedStuns.Add(m.Id);
                HideStun(m.Id);
                if(m.Op=="escaped" && c?.Source.Id==m.Id) AbandonRabbit();
                return true;
            }
            if(m.Op=="carried") {
                var paid=ConsumeRabbit(m);
                if(paid==null) return true;
                Trace("rabbit/carried",paid.Player,m);
                RabbitLog("carried",m.Id,$"action={m.Action} op={paid.Request.Op}");
                // This reply is itself proof of the dead body's debit. Suppress
                // interaction even if the following remove arrives next frame.
                if(paid.Request.Op=="pickup") session.Receive(Choice(m,"remove"),Send,null);
                try {
                    var gear=Give(paid.Player,paid.Prefab,PlayerManager.InventoryInstantiateFlags.DoNotStack);
                    if(!gear || gear==paid.Prefab || !gear.m_InPlayerInventory)
                        throw new InvalidOperationException("missing inventory instance or returned asset");
                    var target=RabbitBody(gear,"inventory",m.Id);
                    if(!target) throw new InvalidOperationException("inventory instance lacks BodyHarvest");
                    gear.m_BodyHarvest=target;
                    target.enabled=true;
                    target.RefreshInternalReferences();
                    target.m_GearItem=gear;
                    target.InitializeResourcesAndConditions();
                    target.m_MeatAvailableKG=QuarterKg*paid.Source.Left[0];
                    target.m_HideAvailableUnits=paid.Source.Left[1]; target.m_HideIsAvailable=true;
                    target.m_GutAvailableUnits=paid.Source.Left[2]; target.m_GutIsAvailable=true;
                    target.m_HasInitialized=true;
                    RabbitLog("inventory-ready",m.Id,$"action={m.Action} instance={gear.GetInstanceID()} enabled={target.enabled} resources={target.AreResourcesAvailable()} stock={string.Join(",",paid.Source.Left)}");
                    Say("Тушка зайца в рюкзаке.");
                } catch(Exception e) {
                    RabbitLog("inventory-error",m.Id,e.Message);
                    Say("Сервер подтвердил подбор, но не удалось подготовить тушку в рюкзаке.");
                }
                return true;
            }
            if(m.Op=="rabbit-denied" && ConsumeRabbit(m)!=null) {
                RabbitLog("denied",m.Id,"action="+m.Action);
                Say("Не удалось получить тушку зайца.");
                return true;
            }
            if(!Attached(c) || !SameAction(c,m)) {
                if(m.Op=="held" && m.Token!=Guid.Empty) Send(Choice(m,"release"));
                return true;
            }
            if(m.Op=="held") {
                if(c.Request.Op!="claim" || m.Token==Guid.Empty) return true;
                bool timely=Now<c.Deadline;
                c.Request=m; c.Deadline=Now+45;
                Trace("rabbit/held",c.Player,m);
                try {
                    var camera=GameManager.GetMainCamera();
                    if(!timely || !camera || !Eligible(c.Player) || !c.Player.AllowInteractionWithObjects() || c.Player.IsHoldingWildlifeItem() ||
                        c.Player.PlayerIsZooming() || c.Player.IsStaminaAiming() ||
                        !Hit(c.View,new Ray(camera.transform.position,camera.transform.forward),4f,out _) ||
                        Vector3.Distance(GameManager.GetPlayerTransform().position,BodyView.Position(c.Source))>Reach)
                        throw new InvalidOperationException("pickup lost player or range");
                    TakeInHands(c);
                } catch(Exception e) { Log(e); AbandonRabbit(); }
            } else if(m.Op=="rabbit-denied") {
                if(m.Token==c.Request.Token) { CleanHand(c); carry=null; Say("Заяц больше недоступен."); }
            }
            return true;
        }
    }
}
