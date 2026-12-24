using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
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
        static bool ready, installed;
        static ClientSession session;
        static string focus, opened;
        // A sent finish may already have debited the host. Its reply and inventory
        // recipient outlive the panel, including a timeout followed by a new selection.
        sealed class Work
        {
            public readonly ClientSession State;
            public readonly PlayerManager Player;
            public readonly GearItem Blade;
            readonly bool hadHarvestItem;
            public bool ToolUsable => Blade && !Blade.IsWornOut() && (!hadHarvestItem || Blade.m_BodyHarvestItem);
            public readonly GearItem[] Loot;
            public readonly float MeatCaloriesPerKg;
            public readonly Message Request;
            readonly SkyCoop.Client connection;
            readonly object peer;
            public Work(string scene,Body body,int[] amounts,PlayerManager player,GearItem blade,GearItem[] loot,float density)
            {
                State=new ClientSession(scene);
                State.Bodies.Add(body.Id,body);
                Request=State.Start(body,amounts);
                connection=ModMain.Client;
                peer=connection.m_HostEndPoint;
                Player=player;
                Blade=blade;
                hadHarvestItem=blade && blade.m_BodyHarvestItem;
                Loot=loot;
                MeatCaloriesPerKg=density;
            }
            public void Grant(string prefab,int[] amounts)
            {
                if(ModMain.Client!=connection || connection.m_HostEndPoint!=peer ||
                    connection.m_HostEndPoint?.ConnectionState!=ConnectionState.Connected ||
                    SkyCoopClient.Minimalizer.s_LoadingFlag || session?.Scene!=Request.Scene ||
                    ModMain.GetCurrentSceneName()!=Request.Scene) { Trace("discard/detached-grant",Player,Request); return; }
                Reward(this,amounts);
            }
        }
        static Work work;
        static readonly Dictionary<Guid,Work> submitted=new();
        static Message Pending => work?.State.Pending;
        static PlayerManager owner;
        static Vector3 origin;
        const float Reach=2.9f, MovementTolerance=0.15f;
        static int transitionFrame=-1, returnFrame=-1, tracesLeft=80;
        static string nextFrameTrace;
        static float due, deadline;
        static float Now => Time.realtimeSinceStartup;
        static void Say(string msg)
        {
            try { HUDMessage.AddMessage(msg,false,true); }
            catch(Exception e) { Log(e); }
        }
        static void Log(Exception e) => SkyCoop.Logger.Log(ConsoleColor.Red,"Carcass: "+e);
        public static void Install(MelonLoader.MelonBase mod)
        {
            try {
                if(!installed) {
                    new HarmonyLib.Harmony("skycoop.carcass.v1").PatchAll(typeof(Harvest).Assembly);
                    installed=true;
                }
                mod.OnUnregister.Subscribe(Shutdown,0,true);
                ready=true;
            } catch(Exception e) { Log(e); }
        }
        public static void Shutdown()
        {
            ready=false;
            Reset();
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
                    $"Enter={Press(KeyCode.Return)}");
            } catch(Exception e) { Log(e); }
        }
        static void Close(string reason)
        {
            if(opened!=null) {
                if(native!=null && Press(KeyCode.Return)) returnFrame=Time.frameCount;
                Trace("close/"+reason,owner);
                transitionFrame=Time.frameCount;
                nextFrameTrace="after-close";
            }
            var cancel=work!=null && !work.State.Finishing ? work.State.Cancel() : null;
            opened=null; focus=null; owner=null; work=null;
            try { Send(cancel); }
            catch(Exception e) { Log(e); } // The host can expire the lease if cancellation cannot be sent.
            finally { CloseNative(); }
        }
        static void ClearViews()
        {
            mapped=new GroundMapping{Frame=-1};
            foreach(var view in Views.Values) view.Dispose();
            Views.Clear();
            Retry.Clear();
        }
        static partial void ResetLanterns();
        static partial void ResetGroundLamps();
        static partial void EnterGroundScene(string scene);
        public static void Reset()
        {
            try { ResetGroundLamps(); } catch(Exception e) { Log(e); }
            try { ResetLanterns(); } catch(Exception e) { Log(e); }
            try { ClearRabbits(); Close("reset"); ClearViews(); } catch(Exception e) { Log(e); }
            submitted.Clear();
            session=null;
        }
        public static void Enter(string scene)
        {
            Reset();
            EnterGroundScene(scene);
            if (ready && !string.IsNullOrEmpty(scene) && scene!="Empty" && !scene.StartsWith("Menu")) session=new ClientSession(scene);
        }
        public static bool Receive(int type, NetDataReader reader)
        {
            if(type!=Message.Response) return false;
            try {
                var m=Message.Read(reader);
                if(m?.Body?.Prefab=="WILDLIFE_Rabbit")
                    RabbitLog("receive",m.Body.Id,$"op={m.Op} packetScene={m.Scene} valid={m.Body.Valid()} v={m.Body.Version} left={string.Join(",",m.Body.Left??Array.Empty<int>())}");
                if(session==null || m==null || session.Scene!=m.Scene) return true;
                if (RabbitMessage(m)) return true;
                if (m.Op is "reset" or "body" or "remove") {
                    if (m.Op=="reset") { ClearRabbits(false); Close("snapshot"); ClearViews(); }
                    session.Receive(m,Send,null);
                    if(m.Op=="body" && native!=null && opened!=null && !NativeStockCurrent()) {
                        Say("Остаток изменился. Откройте тушу заново.");
                        Close("stale");
                    }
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
                    Say($"Разделка…  {before.Seconds} с");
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
            // A destroyed Unity wrapper still represents a selected tool. Only
            // a managed null means hands. A dropped tool can still pay in place.
            if (blade is not null) {
                if (!job.ToolUsable) {
                    Say("Выбранный инструмент недоступен. Добыча не выдана.");
                    return;
                }
                float hp=blade.m_CurrentHP;
                var tool=blade.m_BodyHarvestItem;
                if (tool && tool.m_HPDecreasePerHourUse>0)
                    blade.Degrade(tool.m_HPDecreasePerHourUse*Species.Seconds(amounts)/60f);
                else blade.DegradeOnUse();
                if (!blade || !(blade.m_CurrentHP<hp || blade.IsWornOut())) {
                    Say("Не удалось подтвердить износ инструмента. Добыча не выдана.");
                    return;
                }
            }
            if (amounts[0]>0) GiveMeat(job.Player,job.Loot[0],amounts[0],job.MeatCaloriesPerKg);
            for(int i=1;i<amounts.Length;i++)
                for(int n=0;n<amounts[i];n++)
                    if (!Give(job.Player,job.Loot[i],PlayerManager.InventoryInstantiateFlags.EnableNotificationFlag))
                        throw new InvalidOperationException("Не удалось добавить "+job.Loot[i].name);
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
        static void GiveMeat(PlayerManager player,GearItem prefab,int units,float density)
        {
            while(units>0) {
                int portion=Math.Min(units,Species.MeatUnitsPerKg);
                float kg=(float)portion/Species.MeatUnitsPerKg;
                var meat=Give(player,prefab,PlayerManager.InventoryInstantiateFlags.DoNotStack);
                var food=meat && meat!=prefab ? meat.gameObject.GetComponent<FoodItem>() : null;
                if (!food) throw new InvalidOperationException("Не удалось добавить мясо в рюкзак.");
                meat.WeightKG=ItemWeight.FromKilograms(kg);
                food.m_CaloriesTotal=density*kg;
                food.m_CaloriesRemaining=density*kg;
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
        public static Comps.NetworkPlayer.Actions Activity(Comps.NetworkPlayer.Actions original)
        {
            var job=Pending;
            return original==Comps.NetworkPlayer.Actions.None && job!=null && job.Token!=Guid.Empty
                ? Comps.NetworkPlayer.Actions.Harvesting : original;
        }
        static bool Press(KeyCode key) => Input.GetKeyDown(key);
        static bool InteractionReleased()
        {
            var input=InputManager.m_InputSystem;
            return input!=null && !input.GetButton(InputManager.InputAction.Interact) &&
                !input.GetButtonUnpressed(InputManager.InputAction.Interact);
        }
        static Il2CppStructArray<RaycastHit> sightHits;
        const float AimRange=4f;
        // The native callback has no RaycastHit. Retain the ray from this
        // frame's mapping only while the same player and camera still own it.
        struct GroundMapping
        {
            public int Frame;
            public BodyView View;
            public PlayerManager Player;
            public Transform Lens;
            public Vector3 Position,Forward;
            public Ray? PhysicalRay,FloorRay;
        }
        static GroundMapping mapped=new(){Frame=-1};
        static int ReadSightHits(Ray ray,float distance)
        {
            sightHits??=new Il2CppStructArray<RaycastHit>(8);
            return Physics.RaycastNonAlloc(ray,sightHits,distance,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore);
        }
        static bool ClearTo(BodyView view,Ray ray,float distance,bool physicalEntry=false)
        {
            int count=ReadSightHits(ray,distance);
            if(count==sightHits.Length) return false;
            for(int i=0;i<count;i++) {
                var other=sightHits[i].collider;
                if(!other || other==view.Collider) continue;
                // Overlapping managed faces at exactly the same entry compete
                // by body ID below. Every other collider blocks this segment.
                if(physicalEntry && TiedFace(other,ray,distance)) continue;
                return false;
            }
            return true;
        }
        static bool TiedFace(Component collider,Ray ray,float distance)
        {
            foreach(var v in Views.Values)
                if(v.Collider==collider) return v.Bounds.IntersectRay(ray,out float entry) && entry==distance;
            return false;
        }
        static bool Hit(BodyView view,Ray ray,float best,out float hit,bool physical=false)
        {
            var bounds=view.IsRabbit && !physical ? view.RabbitAim : view.Bounds;
            if(!bounds.IntersectRay(ray,out hit) || hit>=AimRange || hit>best ||
                !ClearTo(view,ray,hit,physical)) return false;
            if(physical) return true;
            // Only a soft floor selection needs a second sight line to the body.
            var center=view.Bounds.center;
            var sight=new Ray(ray.origin,center-ray.origin);
            return ClearTo(view,sight,Vector3.Distance(ray.origin,center));
        }
        static bool RabbitInput(PlayerManager pm,BodyView view)
        {
            return !PopupBase.IsPopupActive() && pm.AllowInteractionWithObjects() && !pm.IsHoldingWildlifeItem() &&
                !pm.PlayerIsZooming() && !pm.IsStaminaAiming() &&
                (pm.ActiveInteraction==null || pm.ActiveInteraction.GetInteractiveObject()==view.Interaction.gameObject);
        }
        static string RabbitSurface(BodyView view,RaycastHit hit)
        {
            if(!hit.collider || hit.normal.y<0.5f || view.Bounds.SqrDistance(hit.point)>0.14f*0.14f) return "outside";
            if(hit.collider.GetComponentInParent<GearItem>() || hit.collider.GetComponentInParent<Comps.DroppedGearVisual>() ||
                hit.collider.GetComponentInParent<Il2CppTLD.Interactions.BaseInteraction>()) return "other-target";
            return "floor";
        }
        static bool FloorBeforeBox(BodyView view,Ray ray,float entry)
        {
            if(entry>=AimRange) return false;
            // Every obstruction up to the box must be eligible ground. A nearer
            // floor cannot excuse a wall or item just behind it.
            int count=ReadSightHits(ray,entry);
            if(count==sightHits.Length) return false;
            bool floor=false;
            for(int i=0;i<count;i++) {
                var hit=sightHits[i];
                if(hit.collider && hit.collider.gameObject==view.Interaction.gameObject) continue;
                if(RabbitSurface(view,hit)!="floor") return false;
                floor=true;
            }
            return floor;
        }
        static string AimTarget(out bool exactCollider,out bool margin,GameObject collider=null,Ray? physicalRay=null)
        {
            exactCollider=false;
            margin=false;
            if(Views.Count==0) return null;
            var camera=GameManager.GetMainCamera();
            var player=GameManager.GetPlayerTransform();
            if(!camera || !player) return null;
            var ray=physicalRay??new Ray(camera.transform.position,camera.transform.forward);
            var position=player.position;
            string target=null;
            float nearest=AimRange, colliderEntry=float.PositiveInfinity;
            float rabbitEntry=float.PositiveInfinity;
            for(int pass=0;pass<(physicalRay.HasValue ? 1 : 2) && target==null;pass++) {
                bool physical=pass==0;
                foreach(var (id,view) in Views) {
                    if(!view.Interaction || !view.Collider || !view.Collider.enabled ||
                        !view.Interaction.gameObject.activeInHierarchy || (!physical && !view.IsRabbit)) continue;
                    var body=session.Bodies.GetValueOrDefault(id)??stuns.GetValueOrDefault(id)?.Body;
                    if(body==null || Vector3.Distance(position,BodyView.Position(body))>Reach) continue;
                    if(!physical && view.Bounds.IntersectRay(ray,out var entry) && !FloorBeforeBox(view,ray,entry)) continue;
                    if(!Hit(view,ray,nearest,out var hit,physical)) continue;
                    if(physical && view.IsRabbit) rabbitEntry=hit;
                    if(physical && collider && view.Interaction.gameObject==collider) colliderEntry=hit;
                    // The stable body ID breaks ties even if Unity reports the other collider.
                    if(hit==nearest && string.CompareOrdinal(id,target)>=0) continue;
                    target=id;
                    margin=!physical;
                    nearest=hit;
                }
            }
            // A non-rabbit winner shares the rabbit's input guards only at the same physical entry.
            if(rabbitEntry==nearest && Views[target] is { IsRabbit: false } winner) {
                var pm=GameManager.GetPlayerManagerComponent();
                if(!pm || !RabbitInput(pm,winner)) return null;
            }
            exactCollider=colliderEntry==nearest;
            return target;
        }
        static bool StillInFocus(Body body,BodyView view,PlayerManager pm,out string reason)
        {
            reason="missing-camera/player";
            var camera=GameManager.GetMainCamera();
            var player=GameManager.GetPlayerTransform();
            if(!camera || !player) return false;
            if(Vector3.Distance(player.position,BodyView.Position(body))>Reach) {reason="player-range"; return false;}
            var lens=camera.transform;
            bool sameFrame=mapped.Frame==Time.frameCount;
            bool sameTarget=mapped.View==view && mapped.Player==pm;
            bool sameCamera=sameFrame && sameTarget && mapped.Lens==lens && mapped.Position.Equals(lens.position) &&
                mapped.Forward.Equals(lens.forward);
            var winner=AimTarget(out _,out bool margin);
            var sight=new Ray(lens.position,lens.forward);
            if(sameCamera && mapped.PhysicalRay is Ray stock && (winner==null || margin)) {
                sight=stock;
                winner=AimTarget(out _,out margin,physicalRay:stock);
            }
            if(winner==body.Id) {
                if(sameFrame && !sameTarget) {
                    reason=mapped.View==null ? "no-native-map" : "native-target-changed";
                    return false;
                }
                if(!margin) return true;
                // Recast through the stock floor point when available. Cover can
                // enter the gap between the soft box and that point after hover.
                var floorRay=sameCamera ? mapped.FloorRay??sight : sight;
                reason="no-visible-floor";
                return Physics.Raycast(floorRay,out var floor,AimRange,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore) &&
                    RabbitSurface(view,floor)=="floor";
            }
            var bounds=view.IsRabbit ? view.RabbitAim : view.Bounds;
            reason=winner!=null ? "other-body="+winner : !bounds.IntersectRay(sight,out float entry) ? "ray-miss" :
                entry>=AimRange ? "camera-range" : "blocked-sight/selection";
            return false;
        }
        public static void Update()
        {
            try { Frame(); } catch(Exception e) { Log(e); Close("error"); }
        }
        static void Frame()
        {
            focus=null;
            RabbitFrame();
            if(retiring.Count!=0) retiring.RemoveAll(target=>!target);
            if(native!=null && opened==null) CloseNative();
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
            if (!pm || !transform || (!camera && native==null)) { if(opened!=null) Close("no-player-or-camera"); return; }
            Vector3 position=transform.position;
            foreach(var b in session.Bodies.Values.Concat(stuns.Values.Select(s=>s.Body))) {
                float distance=Vector3.Distance(position,BodyView.Position(b));
                if(distance>80f) {
                    if(Views.Remove(b.Id,out var far)) far.Dispose();
                    continue;
                }
                if(!Views.ContainsKey(b.Id)) {
                    if(Retry.TryGetValue(b.Id,out var next) && Now<next) continue;
                    try { Views[b.Id]=BodyView.Create(b,stuns.ContainsKey(b.Id)); Retry.Remove(b.Id); }
                    catch(Exception e) {
                        if(b.Prefab=="WILDLIFE_Rabbit") RabbitLog("view-error",b.Id,e.Message);
                        else Log(e);
                        Retry[b.Id]=Now+15f; continue;
                    }
                }
            }
            focus=AimTarget(out _,out _);
            foreach(var (id,view) in Views) {
                if(!view.IsRabbit) continue;
                var b=session.Bodies.GetValueOrDefault(id)??stuns.GetValueOrDefault(id)?.Body;
                if(b==null) continue;
                float distance=Vector3.Distance(position,BodyView.Position(b));
                if(distance<=Reach+1) {
                    string state=distance>Reach ? "range" : focus!=id ? "ray-miss/blocked" :
                        !Eligible(pm) || !RabbitInput(pm,view) ? "input-blocked" : "focus";
                    if(view.LastAim!=state) {
                        view.LastAim=state;
                        RabbitLog("aim",b.Id,$"{state} distance={distance:F2} mode={pm.GetControlMode()} allow={pm.AllowInteractionWithObjects()} overlay={InterfaceManager.IsOverlayActiveImmediate()}");
                    }
                }
            }
            if(opened==null) {
                if (focus==null) return;
                var focused=Views[focus];
                if (!Eligible(pm) || transitionFrame==Time.frameCount || (focused.IsRabbit && !RabbitInput(pm,focused))) focus=null;
                return;
            }
            if(!session.Bodies.TryGetValue(opened,out var body)) { Close("removed"); return; }
            if(pm!=owner || native==null || !NativeControl(pm)) { Close("control"); return; }
            if(Vector3.Distance(position,BodyView.Position(body))>Reach) { Close("range"); return; }
            if(Vector3.Distance(position,origin)>MovementTolerance) { Close("movement"); return; }
            if(transitionFrame==Time.frameCount) return;
            if(native.AwaitRelease && InteractionReleased())
                native.AwaitRelease=false;
            if(Press(KeyCode.Backspace)) { Close("Backspace"); return; }
            // CanvasUI.Update runs later in this very frame and reads main Return.
            if(Press(KeyCode.Return)) returnFrame=Time.frameCount;
            if(work!=null) {
                if (Now>deadline) { Close("timeout"); return; }
                if(work.State.Finishing) return;
                if (work.Blade is not null && (!work.ToolUsable || !work.Blade.m_InPlayerInventory)) { Close("tool"); return; }
                if (Pending.Token!=Guid.Empty && Now>=due) {
                    var finish=work.State.Finish();
                    submitted.Add(finish.Action,work);
                    Trace("finish",pm);
                    Send(finish);
                }
            }
        }

        static void OpenGroundPanel(PlayerManager pm,Body b)
        {
            opened=b.Id; owner=pm; origin=GameManager.GetPlayerTransform().position;
            transitionFrame=Time.frameCount;
            Trace("native/interact "+b.Prefab,pm);
            OpenNative(b);
        }

        // FindInteractiveObject's stock postfix already recognizes Reborn's dropped gear.
        // Preserve the game's first choice. A rabbit also accepts a nearby
        // unclaimed ground hit when the current camera still sees the body.
        public static void FindGround(RaycastHit hit,ref GearItem gi,ref GameObject interactive)
        {
            mapped=new GroundMapping{Frame=Time.frameCount};
            var collider=hit.collider;
            if(opened!=null || carry!=null || Views.Count==0 || !Playable() || !collider) return;
            var obj=collider.gameObject;
            var camera=GameManager.GetMainCamera();
            if(!camera) return;
            var lens=camera.transform;
            Ray? stockRay=null;
            var id=AimTarget(out bool exactCollider,out bool margin,obj);
            if(!exactCollider && (id==null || margin)) {
                foreach(var struck in Views.Values) {
                    if(struck.Collider!=collider) continue;
                    var direction=hit.point-lens.position;
                    // Allow one millimeter of hit-point rounding on this exact
                    // collider. The segment must still intersect its live box.
                    if(struck.Bounds.SqrDistance(hit.point)<=0.000001f && Vector3.Dot(direction,lens.forward)>0) {
                        stockRay=new Ray(lens.position,direction);
                        id=AimTarget(out exactCollider,out margin,obj,stockRay);
                    }
                    break;
                }
            }
            if(id==null || !Views.TryGetValue(id,out var view)) return;
            var target=view.Interaction.gameObject;
            bool tied=exactCollider && obj!=target;
            bool otherInteraction=interactive && interactive!=target && !(tied && interactive==obj);
            var pm=GameManager.GetPlayerManagerComponent();
            if(view.IsRabbit) {
                string result;
                if(gi || otherInteraction) result="other-target";
                else {
                    result=obj==target || tied ? "collider" : RabbitSurface(view,hit);
                    if((result=="collider" || result=="floor") && (!Eligible(pm) || !RabbitInput(pm,view))) result="blocked";
                }
                if(view.LastRay!=result) {
                    view.LastRay=result;
                    RabbitLog("find",id,$"{result} hit={obj.name} layer={obj.layer} native={(interactive?interactive.name:"-")} gear={(gi?gi.name:"-")}");
                }
                if(result!="collider" && result!="floor") return;
            } else if((obj!=target && !tied) || (tied && gi) || otherInteraction || !Eligible(pm)) return;
            interactive=target;
            gi=null;
            mapped.View=view;
            mapped.Player=pm;
            mapped.Lens=lens;
            mapped.Position=lens.position;
            mapped.Forward=lens.forward;
            mapped.PhysicalRay=stockRay;
            if(margin) mapped.FloorRay=new Ray(lens.position,hit.point-lens.position);
        }

        static int blockedSamples=16;
        static void LogBlocked(string id,Body body,string reason)
        {
            if(blockedSamples==0) return;
            blockedSamples--;
            var camera=GameManager.GetMainCamera();
            var player=GameManager.GetPlayerTransform();
            var distance=player && body!=null ? Vector3.Distance(player.position,BodyView.Position(body)) : -1f;
            var cameraDistance=camera && body!=null ? Vector3.Distance(camera.transform.position,BodyView.Position(body)) : -1f;
            SkyCoop.Logger.Log(ConsoleColor.Gray,$"Carcass interact-blocked scene={session?.Scene} body={id} frame={Time.frameCount} "+
                $"reason={reason} playerDistance={distance:F2} cameraDistance={cameraDistance:F2} camera={(camera?camera.transform.position.ToString():"-")} "+
                $"forward={(camera?camera.transform.forward.ToString():"-")}");
        }

        [HarmonyPatch(typeof(Il2CppTLD.Interactions.SimpleInteraction),nameof(Il2CppTLD.Interactions.SimpleInteraction.PerformInteraction))]
        static class GroundInteract
        {
            static bool Prefix(Il2CppTLD.Interactions.SimpleInteraction __instance,ref bool __result)
            {
                if(!__instance || !Playable()) return true;
                var id=Views.FirstOrDefault(kv=>kv.Value.Interaction==__instance).Key;
                if(id==null) return true;
                __result=false;
                var pm=GameManager.GetPlayerManagerComponent();
                var view=Views[id];
                if(view.IsRabbit) RabbitLog("interact",id,$"opened={opened} carry={carry!=null} eligible={Eligible(pm)} input={pm && RabbitInput(pm,view)} transition={transitionFrame==Time.frameCount}");
                try {
                    stuns.TryGetValue(id,out var stun);
                    var b=stun?.Body??session.Bodies.GetValueOrDefault(id);
                    if(opened!=null || carry!=null || native!=null || transitionFrame==Time.frameCount) return false;
                    if(!Eligible(pm) || !pm.AllowInteractionWithObjects() || pm.IsHoldingWildlifeItem() ||
                        (pm.ActiveInteraction!=null && pm.ActiveInteraction.GetInteractiveObject()!=view.Interaction.gameObject) ||
                        (view.IsRabbit && !RabbitInput(pm,view))) {LogBlocked(id,b,"input"); return false;}
                    string reason="removed";
                    if(b==null || !StillInFocus(b,view,pm,out reason)) {LogBlocked(id,b,reason); return false;}
                    __result=true;
                    if(stun!=null || b.WholeRabbit) { RequestRabbit(pm,b,stun); return false; }
                    if(view.IsRabbit) { RabbitGround(pm,b,"Тушка уже частично разделана."); return false; }
                    OpenGroundPanel(pm,b);
                } catch(Exception e) {
                    Trace("native/unavailable "+e.Message,pm);
                    Say("Не удалось открыть разделку туши.");
                    Close("native-unavailable");
                }
                return false;
            }
        }

        static void StartWork(Body body,PlayerManager pm,GearItem blade,int[] take)
        {
            var loot=BodyView.ResolveLoot(body,take,out float density,out string error,forWork:true,panelMeat:native?.Target.m_MeatPrefab);
            if(loot==null) { Say(error); return; }
            deadline=Now+10;
            work=new Work(session.Scene,body,take,pm,blade,loot,density);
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
        internal static Comps.BaseAiHook WildHook(WildlifeItem item) => item && item.m_BaseAi ? Hook(item.m_BaseAi) : Hook(item);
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
    static class NoWildlifePickup { static bool Prefix(WildlifeItem __instance) => Harvest.PermitPickup(__instance) || !Harvest.BlockLocalCarcass(__instance); }
    [HarmonyPatch(typeof(WildlifeItem),nameof(WildlifeItem.SpawnCarcass))]
    static class NoPortableCarcass { static bool Prefix(WildlifeItem __instance) => !Harvest.BlockLocalCarcass(__instance); }
    [HarmonyPatch(typeof(BodyHarvest),nameof(BodyHarvest.InteractWithBodyHarvest))]
    static class NoLocalHarvest { static bool Prefix(BodyHarvest __instance) => !Harvest.IsProxy(__instance) && !ManagedAnimal.Hook(__instance); }
}
