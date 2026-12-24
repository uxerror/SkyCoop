using System;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using SkyCoop;
using SkyCoopClient;
using LiteNetLib;
using LiteNetLib.Utils;
using Il2Cpp;
using Il2CppTLD.IntBackedUnit;
using UnityEngine;

namespace Il2Cpp
{
    // Inventory selection and the native body panel are interop thunks in this
    // workcopy. Model their gear/body boundary and run the actual patch guards.
    class InventoryGridDataItem { public GearItem m_GearItem; }
    class Panel_Inventory {
        public InventoryGridDataItem selected=new();
        public InventoryGridDataItem GetCurrentlySelectedItem()=>selected;
        public void OnHarvest() {
            Harmony.inventoryHarvest?.Invoke(this);
            var gear=GetCurrentlySelectedItem().m_GearItem;
            var target=gear.m_BodyHarvest;
            var panel=InterfaceManager.bodyPanel;
            if(target && target==gear.GetComponent<BodyHarvest>() && target.m_GearItem==gear && panel.CanEnable(target))
                panel.Enable(true,target,false,ComingFromScreenCategory.Inventory);
        }
    }
    static class PopupBase {
        public static bool active;
        public static bool IsPopupActive()=>active;
    }
    enum ComingFromScreenCategory {NotUI, Inventory}
    class Panel_Base : Component {
        protected bool active;
        public void Show(bool value)=>active=value;
        public bool IsEnabled()=>active;
        public bool IsOverlayPanel()=>true;
    }
    class Panel_BodyHarvest_MenuItem : Component {
        public enum AmountType {Weight, Unit}
        public AmountType m_AmountType;
        public ItemWeight HarvestAmount, HarvestAmountAvailable, m_HarvestWeightIncrements;
        public int HarvestUnits, HarvestUnitsAvailable;
    }
    class Panel_BodyHarvest : Panel_Base {
        public readonly Panel_BodyHarvest_MenuItem m_MenuItem_Meat=new(){m_HarvestWeightIncrements=new(.5f)},
            m_MenuItem_Hide=new(){m_AmountType=Panel_BodyHarvest_MenuItem.AmountType.Unit},
            m_MenuItem_Gut=new(){m_AmountType=Panel_BodyHarvest_MenuItem.AmountType.Unit};
        public BodyHarvest m_BodyHarvest;
        public GearItem selectedTool;
        public bool failDuringOpen;
        public GearItem GetSelectedTool()=>selectedTool;
        public bool CanEnable(BodyHarvest target)=>!active && target && target.gameObject.activeInHierarchy &&
            target.enabled && target.m_HasInitialized && target.AreResourcesAvailable();
        public void Enable(bool enable,BodyHarvest bh,bool playBookEndAnim,ComingFromScreenCategory screen) {
            if(!Harmony.Run(nameof(Enable),this,enable,bh)) return;
            active=InterfaceManager.immediate=enable;
            if(enable && failDuringOpen) throw new InvalidOperationException("injected partial native open");
            m_BodyHarvest=enable?bh:null;
            if(enable) {
                m_MenuItem_Meat.HarvestAmount=default;
                m_MenuItem_Hide.HarvestUnits=m_MenuItem_Gut.HarvestUnits=0;
                m_MenuItem_Meat.HarvestAmountAvailable=bh.m_MeatAvailableKG;
                m_MenuItem_Hide.HarvestUnitsAvailable=bh.m_HideAvailableUnits;
                m_MenuItem_Gut.HarvestUnitsAvailable=bh.m_GutAvailableUnits;
            }
        }
        public int exits;
        public void ExitBodyHarvestPanel() {
            exits++;
            Enable(false,null,false,ComingFromScreenCategory.NotUI);
        }
        public void Update() {}
        public int localEffects;
        void Effect([CallerMemberName] string caller="") {if(Harmony.Run(caller,this)) localEffects++;}
        public void OnHarvest()=>Effect();
        public void OnBack(){if(Harmony.Run(nameof(OnBack),this)) ExitBodyHarvestPanel();}
        public void OnCancel(){if(Harmony.Run(nameof(OnCancel),this)) ExitBodyHarvestPanel();}
        public void OnQuarter()=>Effect();
        public void OnTabQuarterSelected()=>Effect();
        public void StartHarvest(int minutes,string audio)=>Effect();
        public void StartQuarter(int minutes,string audio)=>Effect();
        public void UpdateHarvest()=>Effect();
        public void UpdateQuarter()=>Effect();
        public void InterruptHarvest()=>Effect();
        public void InterruptQuarter()=>Effect();
        public void HarvestSuccessful()=>Effect();
        public void QuarterSuccessful()=>Effect();
        public void OnBodyHarvested()=>Effect();
        public void ApplyWearToTool()=>Effect();
        public void TransferMeatFromCarcassToInventory()=>Effect();
        public void TransferGearFromCarcassToInventoryByWeight(GameObject prefab,ItemWeight weight)=>Effect();
        public void TransferGutFromCarcassToInventory()=>Effect();
        public void TransferHideFromCarcassToInventory()=>Effect();
        public void SpawnQuarters()=>Effect();
        public void SpawnHideAndGutsAfterQuarter()=>Effect();
        public void SpawnOrRefreshCarcassSite()=>Effect();
        public void MaybeGiveBonusItemsOnHarvest()=>Effect();
        public void MaybeDestroyDepletedGearItem()=>Effect();
        public void MaybeCollectSpentArrows()=>Effect();
        public static void CollectArrows(BodyHarvest bh) {}
        public void AccelerateTimeOfDay(int minutes)=>Effect();
        public void RestoreTimeOfDay()=>Effect();
        public void MaybeHandleGearItemPlacement(bool enabled)=>Effect();
        public void MaybeHandleItemInHands()=>Effect();
        public void MaybeRestoreItemInHands()=>Effect();
        public void PlayIntroTimeline()=>Effect();
        public void PlayLoopTimeline()=>Effect();
    }
}

namespace Carcass.ClientSide
{
    public static partial class Harvest
    {
        static int Native36Tests()
        {
            Install();
            int failures=0;
            void Scenario(string name,string species,Action run) {
                Fixture(species);
                try { run(); Console.WriteLine("GREEN "+name); }
                catch(Exception e) { failures++;Console.WriteLine("RED "+name+" — "+e.Message); }
            }
            void Remaining(params int[] left) {
                var b=session.Bodies[rabbitId];
                Deliver(new Message{Op="body",Scene=session.Scene,Body=new Body{
                    Id=b.Id,Prefab=b.Prefab,Pose=b.Pose,Version=b.Version+1,Left=left}});
                Tick();
            }
            Scenario("removed shortcut","WILDLIFE_Stag",()=>{
                Input.shift=true;Tick(KeyCode.G);Input.shift=false;
                Check(opened==null && native==null && Sent.Count==0,"Shift+G still opens selection");
                var p=GroundMenu();Tick(KeyCode.G);
                Check(p.IsEnabled(),"G closed the stock panel");
            });
            Scenario("partial ground rabbit","WILDLIFE_Rabbit",()=>{
                Remaining(2,0,1,0,0);
                var p=GroundMenu();
                Check(p.m_MenuItem_Meat.HarvestAmountAvailable==new ItemWeight(.5f) &&
                    p.m_MenuItem_Hide.HarvestUnitsAvailable==0 && Sent.Count==0,"partial stock or unexpected pickup");
            });
            Scenario("unavailable whole pickup","WILDLIFE_Rabbit",()=>{
                var prefab=BodyView.RabbitGear();
                var component=prefab.GetComponent<BodyHarvest>();
                var wildlife=AssetManager.GetAssetFromGame<GameObject>("WILDLIFE_Rabbit");
                var aiBody=wildlife.GetComponent<BodyHarvest>();
                prefab.gameObject.components.Remove(typeof(BodyHarvest));
                wildlife.components.Remove(typeof(BodyHarvest));
                try { var p=GroundMenu(); Check(Sent.Count==0 && p.m_MenuItem_Meat.HarvestAmountAvailable==new ItemWeight(1),
                    "unavailable pickup submitted a request or lost stock"); }
                finally {
                    prefab.gameObject.components[typeof(BodyHarvest)]=component;
                    wildlife.components[typeof(BodyHarvest)]=aiBody;
                }
            });
            foreach(var (species,slot,part) in new[]{("WILDLIFE_Ptarmigan",3,"GEAR_PtarmiganFeathers"),("WILDLIFE_CougarA",4,"GEAR_CougarClaw")})
                Scenario("native "+part,species,()=>{
                    var left=new int[5];left[slot]=slot==3?4:1;Remaining(left);
                    var p=GroundMenu();
                    Check(p.m_MenuItem_Hide.HarvestUnitsAvailable==left[slot] && p.m_BodyHarvest.m_HidePrefab.name==part,
                        "extra missing from native units row");
                    p.m_MenuItem_Hide.HarvestUnits=1;
                    if(slot==4) {
                        p.OnHarvest();Check(Sent.Count==0,"claw without blade");
                        p.selectedTool=new GearItem{name="GEAR_Knife"};
                    }
                    p.OnHarvest();var req=Sent.Single();var ack=Accept(req);
                    Check(req.Take[slot]==1 && req.Take.Sum()==1,"native row debited wrong slot");
                    Time.realtimeSinceStartup+=ack.Seconds+.2f;Tick();
                    var grant=new Message{Op="grant",Scene=req.Scene,Id=req.Id,Action=req.Action,Token=ack.Token,
                        Version=ack.Version,Take=req.Take};
                    Deliver(grant);Deliver(grant);
                    Check(GameManager.player.inventory.Single().name==part,"extra lost or paid twice");
                });
            return failures==0?0:42;
        }

        static int GroundProbe()
        {
            Install(); Fixture("WILDLIFE_Moose");
            var b=session.Bodies[rabbitId];
            Tick(KeyCode.G);
            var p=InterfaceManager.bodyPanel;
            Check(!p.IsEnabled(),"plain G opened native panel");
            var owned=Views[b.Id].Interaction;
            var ordinary=new Il2CppTLD.Interactions.SimpleInteraction();
            var gear=new GearItem(); var originalGear=gear;
            var candidate=ordinary.gameObject;
            FindGround(new RaycastHit{collider=ordinary},ref gear,ref candidate);
            Check(candidate==ordinary.gameObject && gear==originalGear,"foreign ray hit overwritten");
            candidate=null;
            FindGround(new RaycastHit{collider=owned},ref gear,ref candidate);
            Check(candidate==owned.gameObject && gear==null,"managed ray hit missing");
            ordinary.PerformInteraction();
            Check(ordinary.vanillaCalls==1 && !p.IsEnabled(),"ordinary interaction consumed");
            GameManager.player.allowInteraction=false;
            Check(!owned.PerformInteraction(),"consumed a disabled native action"); GameManager.player.allowInteraction=true;
            Physics.obstruction=true; owned.PerformInteraction(); Physics.obstruction=false;
            GameManager.location.position=new(0,0,9); owned.PerformInteraction(); GameManager.location.position=default;
            InterfaceManager.immediate=true; owned.PerformInteraction(); InterfaceManager.immediate=false;
            Check(!p.IsEnabled() && Sent.Count==0,"opened through cover, range or UI");
            Input.mouse=true;
            Check(owned.PerformInteraction() && owned.vanillaCalls==0 && p.IsEnabled(),"mapped interaction did not open moose panel");
            p.m_MenuItem_Gut.HarvestUnits=1;
            p.OnHarvest(); Tick(); p.OnHarvest(); p.OnBack();
            Input.mouse=false; Input.mouseUp=true; Tick(); p.OnHarvest(); Input.mouseUp=false;
            Check(p.IsEnabled() && Sent.Count==0,"opening press/release activated panel button");
            Tick(); p.OnHarvest();
            Check(Sent.Single().Op=="start","next native confirmation blocked");
            Console.WriteLine("GREEN moose mapped interaction, ordinary action, cover/range/UI, held press/release and next confirmation");
            return 0;
        }
        static Panel_BodyHarvest GroundMenu()
        {
            Tick();
            Views[focus].Interaction.PerformInteraction();
            Tick();
            var p=InterfaceManager.bodyPanel;
            Check(p.IsEnabled() && p.m_BodyHarvest,"ground interaction did not bind native panel");
            var template=BodyView.HarvestTemplate(session.Bodies[opened]);
            Check(p.m_BodyHarvest.enabled && p.m_BodyHarvest.gameObject.activeSelf &&
                p.m_BodyHarvest!=template && (!template || !template.m_HasInitialized),"template mutated or inactive selection");
            Check(p.m_MenuItem_Meat.m_HarvestWeightIncrements==new ItemWeight(.25f),"wrong native increment");
            return p;
        }

        static void RabbitClientWire(string saves)
        {
            SkyCoopServer.FilesManager.SetSavesFolder(saves);
            var server=Baseline.World();
            var wire=new Regression.MemoryWire(server);
            ModMain.scene="Fixture"; Enter(ModMain.scene);
            GameManager.location.position=new(1,2,2);
            var sc=server.m_ScenesData.GetSceneData(ModMain.scene);
            Message grant=null;
            wire.ClientReceive=(type,r)=>{
                var bytes=r.GetRemainingBytes();
                var msg=Message.Read(new NetDataReader(bytes));
                if(msg.Op=="carried") grant=msg;
                Receive(type,new NetDataReader(bytes));
            };
            ModMain.Client.wire=w=>wire.Raw(0,w);
            foreach(string end in new[]{"release","expiry","kill"}) {
                var a=Baseline.Animal(sc,"WILDLIFE_Rabbit");
                a.m_Owner=1; a.m_Active=true;
                var id=a.m_GUID;
                WildlifeItem.separateHand=end=="kill";
                var ai=new BaseAi{m_CurrentHP=10,parentHook=new Comps.BaseAiHook{m_GUID=id,m_IsActor=true}};
                Check(NetworkStone(ai) && ai.m_CurrentHP==10 && stuns.ContainsKey(id),"owner/remote stone bridge");
                Input.shift=true; Tick(KeyCode.G); Input.shift=false;
                Check(opened==null && !session.Bodies.Any(),"Shift+G bypassed stun");
                Tick();
                Views[id].Interaction.PerformInteraction();
                var hand=GameManager.player.m_ItemInHands?.m_WildlifeItem;
                Check(hand && carry?.HandItem==hand && !Views.ContainsKey(id) && !stuns.ContainsKey(id) &&
                    !GameManager.player.inventory.Any(),"missing native hands or duplicate world model");
                Tick();
                if(end=="kill") { hand.m_BaseAi=null; hand.OnKilled(); }
                else if(end=="release") hand.OnReleased();
                else {wire.Clock+=46000; Carcass.ServerSide.Rules.Tick(server);}
                hand.OnKilled(); hand.OnReleased();
                Check(carry==null && !GameManager.player.m_ItemInHands && !stuns.ContainsKey(id),"stale hand after "+end);
                if(end=="kill") {
                    Deliver(grant);
                    Check(!sc.m_Animals.ContainsValue(a) && GameManager.player.inventory.Single().m_BodyHarvest.m_HasInitialized,
                        "kill did not yield one initialized native gear");
                } else Check(sc.m_Animals.ContainsValue(a) && !GameManager.player.inventory.Any(),"escape created gear");
            }
            WildlifeItem.separateHand=false;
            var dead=Baseline.Animal(sc,"WILDLIFE_Rabbit");
            dead.Damage(server,sc,100);
            sc=Regression.Reload(server,saves);
            server.m_ScenesData.SendAllGears("Fixture",wire.Ends[0]);
            Tick();
            Views[dead.m_GUID].Interaction.PerformInteraction();
            Deliver(grant);
            var gear=GameManager.player.inventory.Last();
            Check(GameManager.player.inventory.Count==2 && gear.name=="GEAR_RabbitCarcass" &&
                !GameManager.player.m_ItemInHands && !sc.m_Animals.ContainsKey(dead.m_GUID) &&
                !session.Bodies.ContainsKey(dead.m_GUID) && !sc.m_Gears.Any(),"dead pickup revived or duplicated");
            var p=InterfaceManager.bodyPanel;
            int effects=p.localEffects;
            p.Enable(true,gear.m_BodyHarvest,false,ComingFromScreenCategory.Inventory); p.OnHarvest(); p.OnCancel();
            Check(p.localEffects==effects+1,"native inventory harvest was intercepted");
            var partial=Baseline.Animal(sc,"WILDLIFE_Rabbit"); partial.Damage(server,sc,100);
            var other=wire.Views[1].State;
            wire.Begin(1,other.Bodies[partial.m_GUID],new[]{1,0,0,0,0});
            wire.Clock+=other.Pending.Seconds*1000;
            wire.Request(1,other.Finish());
            Tick(); Views[partial.m_GUID].Interaction.PerformInteraction();
            Check(opened==partial.m_GUID && native!=null && carry==null,"partial refilled by pickup");
            Tick(KeyCode.Backspace);
            Input.shift=true; Tick(KeyCode.G); Input.shift=false;
            Check(opened==null && session.Bodies[partial.m_GUID].Left[0]==3,"shortcut reopened partial stock");
            Close("fixture"); Reset();
            Console.WriteLine("GREEN production rabbit client/server dispatch, native pickup and decisions at wrapper boundary, delayed callbacks, saved dead pickup, vanilla inventory callback and partial ground panel");
        }

        static void NativeExtraStock(string saves)
        {
            foreach(var species in new[]{"WILDLIFE_CougarA","WILDLIFE_Ptarmigan"}) {
                var world=new RabbitWorld(System.IO.Path.Combine(saves,species));
                var animal=Baseline.Animal(world.Scene,species);
                animal.Damage(world.Host,world.Scene,100);
                var knife=new GearItem{name="GEAR_Knife"};
                var left=Species.Stock(species);
                foreach(int slot in species=="WILDLIFE_CougarA" ? new[]{1,4} : new[]{3,3}) {
                    var panel=GroundMenu();
                    Check(panel.m_MenuItem_Hide.HarvestUnitsAvailable==left[slot],"wrong available count after reopen");
                    panel.selectedTool=slot==3 ? null : knife;
                    panel.m_MenuItem_Hide.HarvestUnits=1;
                    panel.OnHarvest();
                    Check(Pending!=null && Pending.Token!=Guid.Empty && Pending.Take[slot]==1,"extra row failed to reserve");
                    int seconds=Pending.Seconds;
                    var replies=world.Capture(()=>{
                        world.Wire.Clock+=seconds*1000;
                        Time.realtimeSinceStartup+=seconds+.2f;
                        Tick();
                    });
                    replies.ForEach(Deliver); Deliver(replies.Single(m=>m.Op=="grant"));
                    left[slot]--;
                    Check(world.Wire.Views[1].State.Bodies[animal.m_GUID].Left.SequenceEqual(left),"observer stock differs from grant");
                }
                var items=GameManager.player.inventory.Select(g=>g.name).ToArray();
                Check(items.SequenceEqual(species=="WILDLIFE_CougarA" ? new[]{"GEAR_CougarHide","GEAR_CougarClaw"} :
                    new[]{"GEAR_PtarmiganFeathers","GEAR_PtarmiganFeathers"}) && knife.wear==(species=="WILDLIFE_CougarA"?2:0),
                    "wrong items, wear or duplicate grant");
            }
            Console.WriteLine("GREEN stock count row, real host debits, cougar hide then claw, partial down, single payouts");
        }

        static void NativeWire(string saves)
        {
            SkyCoopServer.FilesManager.SetSavesFolder(saves);
            var server=Baseline.World();
            var wire=new Regression.MemoryWire(server);
            ModMain.scene="Fixture";
            Enter(ModMain.scene);
            GameManager.location.position=new(1,2,2);
            var scene=server.m_ScenesData.GetSceneData(ModMain.scene);
            Message grant=null;
            wire.ClientReceive=(type,r)=>{
                var bytes=r.GetRemainingBytes();
                var msg=Message.Read(new NetDataReader(bytes));
                if(msg.Op=="grant") grant=msg;
                Check(Receive(type,new NetDataReader(bytes)),"client dispatch");
            };
            ModMain.Client.wire=w=>wire.Raw(0,w);
            var wolf=Baseline.Animal(scene,"WILDLIFE_Wolf");
            wolf.m_Owner=0;
            wire.Raw(0,Wire.Sync(wolf,0));
            var p=GroundMenu();
            p.localEffects=0;
            p.m_MenuItem_Meat.HarvestAmount=new(.251f); p.OnHarvest();
            Check(work==null && Sent.Count==0 && HUDMessage.Last.Contains("0,25"),"inexact weight accepted silently");
            p.m_MenuItem_Meat.HarvestAmount=new(4.25f); p.OnHarvest();
            p.m_MenuItem_Meat.HarvestAmount=new(.25f); p.m_MenuItem_Gut.HarvestUnits=3; p.OnHarvest();
            Check(Sent.Count==0,"amount above remaining stock accepted");
            p.m_MenuItem_Gut.HarvestUnits=0; p.m_MenuItem_Hide.HarvestUnits=1; p.OnHarvest();
            Check(Sent.Count==0 && HUDMessage.Last.Contains("нож"),"native bare hands substituted for a blade");
            p.m_MenuItem_Hide.HarvestUnits=0;
            p.OnHarvest(); p.OnHarvest();
            Check(Pending!=null && Pending.Token!=Guid.Empty && Sent.Count==1,"native double confirmation");
            p.OnBack();
            Check(opened==null && !p.IsEnabled() && Sent.Last().Op=="cancel" && p.m_MenuItem_Meat.m_HarvestWeightIncrements==new ItemWeight(.5f),"Back did not release lease/step");
            Check(GameManager.player.inventory.Count==0 && GameManager.hunger.charged==0,"spent on cancel");
            p=GroundMenu();
            var knife=new GearItem{name="GEAR_Knife(Clone)"};
            p.selectedTool=knife;
            p.m_MenuItem_Meat.HarvestAmount=new(.75f); p.m_MenuItem_Hide.HarvestUnits=1;
            p.OnHarvest();
            var request=Sent.Last();
            Check(request.Take.SequenceEqual(new[]{3,1,0,0,0}) && request.Version==2 && Pending.Token!=Guid.Empty,"native selection on wire");
            var other=wire.Views[1].State;
            wire.Begin(1,other.Bodies[wolf.m_GUID],new[]{1,0,0,0,0});
            Check(wire.Views[1].Inbox.Last().Op=="denied","other UI obtained reserved stock");
            p.OnQuarter(); p.StartQuarter(1,""); p.QuarterSuccessful(); p.HarvestSuccessful();
            p.TransferGearFromCarcassToInventoryByWeight(new(),new(.75f)); p.SpawnQuarters(); p.ApplyWearToTool();
            p.AccelerateTimeOfDay(1); p.MaybeGiveBonusItemsOnHarvest(); p.InterruptHarvest();
            Check(p.localEffects==0 && GameManager.player.inventory.Count==0 && knife.wear==0,"vanilla effect bypass");
            int seconds=Pending.Seconds;
            wire.Clock+=seconds*1000;
            Time.realtimeSinceStartup+=seconds+.2f; Tick();
            Check(grant!=null,"missing authenticated grant");
            Deliver(grant); wire.Request(0,Sent.Last(m=>m.Op=="finish"));
            Check(GameManager.player.inventory.Count==2 && GameManager.player.inventory[0].WeightKG==new ItemWeight(.75f) &&
                knife.wear==1 && GameManager.hunger.charged==1.5f*seconds &&
                other.Bodies[wolf.m_GUID].Left.SequenceEqual(new[]{13,0,2,0,0}),"grant, stock or tool wear duplicated");
            // A second animal uses precisely the same entry and protocol.
            wire.Begin(1,other.Bodies[wolf.m_GUID],other.Bodies[wolf.m_GUID].Left);
            wire.Clock+=other.Pending.Seconds*1000;
            wire.Request(1,other.Finish());
            var deer=Baseline.Animal(scene,"WILDLIFE_Stag");
            deer.Damage(server,scene,20);
            p=GroundMenu();
            Check(p.m_MenuItem_Meat.HarvestAmountAvailable==new ItemWeight(8),"deer stock");
            p.m_MenuItem_Gut.HarvestUnits=1;
            wire.Begin(1,other.Bodies[deer.m_GUID],new[]{0,0,1,0,0});
            Check(!p.IsEnabled() && opened==null && HUDMessage.Last.Contains("Остаток"),"stale native selection remained active");
            Console.WriteLine("GREEN native wolf after owner zero-HP report, real server packets, cancel/reopen, competing client, single grant/wear, deer stale version");
        }

        static void CancelSendDuringReset()
        {
            foreach(bool snapshot in new[]{false,true}) {
                Fixture("WILDLIFE_Stag");
                var p=GroundMenu();
                var proxy=p.m_BodyHarvest.gameObject;
                var view=Views[rabbitId];
                Retry["missing-mesh"]=Time.realtimeSinceStartup+15;
                p.m_MenuItem_Gut.HarvestUnits=1;
                p.OnHarvest();
                var ack=Accept(Sent.Single());
                ModMain.Client.wire=_=>throw new InvalidOperationException("injected cancel send failure");
                if(snapshot) Deliver(new Message{Op="reset",Scene="Lake"});
                else Reset();
                Check(Sent.Single(m=>m.Op=="cancel").Token==ack.Token,"reset did not attempt the lease cancellation");
                Check(!view.Root && Views.Count==0 && Retry.Count==0,
                    "cancel send failure stranded visuals or retry entries");
                Check(opened==null && work==null && submitted.Count==0 && !p.IsEnabled() && !proxy &&
                    (snapshot ? session!=null && session.Bodies.Count==0 : session==null),
                    "cancel send failure stranded the panel or session");
                Check(Logger.errors.RemoveAll(s=>s.Contains("injected cancel send failure"))==1,"missing cancel diagnostic");
            }
        }

        static void NativePlayerReplacement()
        {
            Fixture("WILDLIFE_Stag");
            var p=GroundMenu();
            var proxy=p.m_BodyHarvest.gameObject;
            p.m_MenuItem_Meat.HarvestAmount=new(.25f);
            p.OnHarvest();
            var ack=Accept(Sent.Single());
            var old=GameManager.player;
            var current=GameManager.player=new(){mode=PlayerControlMode.Locked,controller=false};
            int exits=p.exits;
            Tick();
            Check(old && opened==null && native==null && !p.IsEnabled() && !proxy,
                "live player replacement stranded the owned panel or proxy");
            Check(Sent.Single(m=>m.Op=="cancel").Token==ack.Token && p.exits==exits &&
                current.modeWrites==0 && current.mode==PlayerControlMode.Locked && !current.controller,
                "replacement used the player exit path or kept the lease");

            current.mode=PlayerControlMode.Normal; current.controller=true;
            p=GroundMenu();
            proxy=p.m_BodyHarvest.gameObject;
            GameManager.player=new();
            var inventoryBody=new BodyHarvest{m_GutAvailableUnits=2};
            p.Enable(true,inventoryBody,false,ComingFromScreenCategory.Inventory);
            var inventoryTool=p.selectedTool=new();
            p.m_MenuItem_Gut.HarvestUnits=2;
            Tick();
            Check(native==null && !proxy && p.IsEnabled() && p.m_BodyHarvest==inventoryBody &&
                p.selectedTool==inventoryTool && p.m_MenuItem_Gut.HarvestUnits==2 &&
                p.m_MenuItem_Meat.m_HarvestWeightIncrements==new ItemWeight(.5f) && p.exits==exits,
                "cleanup disturbed the rebound inventory panel");
            p.OnBack();
            p.selectedTool=null;
        }

        static Message CommitNative(GearItem tool=null)
        {
            var p=GroundMenu();
            p.selectedTool=tool;
            p.m_MenuItem_Meat.HarvestAmount=new(.25f);
            p.OnHarvest();
            var request=Sent.Last();
            var ack=Accept(request);
            Time.realtimeSinceStartup+=ack.Seconds+.2f;
            Tick();
            Check(Sent.Last().Op=="finish","native finish not submitted");
            return new Message{Op="grant",Scene="Lake",Id=rabbitId,Action=request.Action,Token=ack.Token,
                Version=ack.Version,Take=request.Take};
        }

        static void DroppedToolGrant()
        {
            Fixture("WILDLIFE_Stag");
            var selected=new GearItem{name="GEAR_Hacksaw"};
            selected.m_BodyHarvestItem.m_HPDecreasePerHourUse=60;
            var grant=CommitNative(selected);
            Check(selected.wear==0 && GameManager.hunger.charged==0 && GameManager.player.inventory.Count==0,
                "submitted finish spent cost before grant");
            selected.m_InPlayerInventory=false;
            InterfaceManager.bodyPanel.OnBack();
            var p=GroundMenu();
            var spare=p.selectedTool=GameManager.bag.tool=new GearItem{name=selected.name};
            Deliver(grant); Deliver(grant);
            int seconds=Species.Seconds(grant.Take);
            Check(selected.wear==1 && selected.m_CurrentHP==100-seconds && spare.wear==0 &&
                GameManager.player.inventory.Single().WeightKG==new ItemWeight(.25f) &&
                GameManager.hunger.charged==seconds*1.5f && p.IsEnabled() && p.selectedTool==spare,
                "dropped selected tool was not charged exactly once on the late grant");
            p.OnBack();
            p.selectedTool=null;
        }

        static void UnpayableToolGrant()
        {
            foreach(var failure in new[]{"destroyed","worn","lost harvest component","no condition change","wear throws"}) {
                Fixture("WILDLIFE_Stag");
                var selected=new GearItem{name="GEAR_Knife"};
                var grant=CommitNative(selected);
                var spare=InterfaceManager.bodyPanel.selectedTool=GameManager.bag.tool=new GearItem{name=selected.name};
                if(failure=="destroyed") UnityEngine.Object.Destroy(selected);
                if(failure=="lost harvest component") UnityEngine.Object.Destroy(selected.m_BodyHarvestItem);
                if(failure=="worn") selected.worn=true;
                if(failure=="no condition change") selected.ignoreWear=true;
                if(failure=="wear throws") selected.throwAfterWear=true;
                Deliver(grant);
                selected.worn=selected.ignoreWear=selected.throwAfterWear=false;
                Deliver(grant);
                int attempts=failure is "wear throws" or "no condition change" ? 1 : 0;
                Check(selected.wear==attempts && spare.wear==0 && GameManager.player.inventory.Count==0 &&
                    GameManager.hunger.charged==0 && submitted.Count==0 && opened==null,
                    failure+" selected tool produced an unpaid reward, substitution or retry");
                if(failure=="wear throws")
                    Check(Logger.errors.RemoveAll(s=>s.Contains("injected wear failure"))==1,"missing wear diagnostic");
            }
        }

        static void DeniedOrCancelledTool()
        {
            Fixture("WILDLIFE_Stag");
            var selected=new GearItem{name="GEAR_Hatchet"};
            var grant=CommitNative(selected);
            Deliver(new Message{Op="denied",Scene=grant.Scene,Id=grant.Id,Action=grant.Action});
            Deliver(grant);
            var p=GroundMenu();
            p.selectedTool=selected;
            p.m_MenuItem_Hide.HarvestUnits=1;
            p.OnHarvest();
            var ack=Accept(Sent.Last());
            selected.m_InPlayerInventory=false;
            Tick();
            Check(Sent.Single(m=>m.Op=="cancel").Token==ack.Token && Sent.Count(m=>m.Op=="finish")==1 &&
                opened==null && selected.wear==0 && GameManager.hunger.charged==0 &&
                GameManager.player.inventory.Count==0,"denial or pre-finish cancellation spent resources");
            p.selectedTool=null;
        }

        static void NativeLifecycle()
        {
            Fixture("WILDLIFE_Stag");
            var p=GroundMenu();
            p.m_MenuItem_Gut.HarvestUnits=1; p.OnHarvest();
            var rejected=Sent.Single();
            Deliver(new Message{Op="denied",Scene="Lake",Id=rabbitId,Action=rejected.Action});
            Check(opened==null && !p.IsEnabled() && GameManager.player.inventory.Count==0,"denied panel/reward");
            p=GroundMenu(); p.m_MenuItem_Gut.HarvestUnits=1; p.OnHarvest();
            var ack=Accept(Sent.Last());
            GameManager.location.position=new(.2f,0,0); Tick();
            Check(!p.IsEnabled() && Sent.Last().Op=="cancel" && Sent.Last().Token==ack.Token,"native movement before finish");
            Fixture("WILDLIFE_Stag");
            p=GroundMenu(); p.m_MenuItem_Meat.HarvestAmount=new(.25f);
            p.selectedTool=new GearItem{name="GEAR_Hacksaw"};
            p.OnHarvest(); Accept(Sent.Last()); p.selectedTool.worn=true; Tick();
            Check(!p.IsEnabled() && Sent.Last().Op=="cancel" && p.selectedTool.wear==0,"loss of optional selected tool");
            p.selectedTool=null;
            p=GroundMenu(); PopupBase.active=true; Tick();
            Check(opened==null && p.IsEnabled(),"foreign popup forced closed");
            PopupBase.active=false; Tick();
            Check(!p.IsEnabled(),"panel remained after popup");
            Fixture("WILDLIFE_Stag");
            var grant=CommitNative();
            p.OnCancel(); Tick(); GroundMenu();
            Deliver(grant); Deliver(grant);
            Check(opened==rabbitId && p.IsEnabled() && GameManager.player.inventory.Count==1,"late grant disrupted native UI or paid twice");
            Fixture("WILDLIFE_Stag");
            grant=CommitNative();
            ModMain.Client.m_HostEndPoint.ConnectionState=ConnectionState.Disconnected;
            Deliver(grant); Tick();
            Check(opened==null && !p.IsEnabled() && session==null && GameManager.player.inventory.Count==0,"grant crossed disconnect before frame");
            Fixture("WILDLIFE_Stag"); grant=CommitNative(); Reset(); Deliver(grant);
            Check(!p.IsEnabled() && GameManager.player.inventory.Count==0 && !submitted.Any(),"unload retained native grant");
            Fixture("WILDLIFE_Stag"); GroundMenu();
            ModMain.instance.OnUnregister.handler(); Enter("Lake");
            Check(!p.IsEnabled() && !ready && session==null,"mod unload retained native input");
            Install();
            Console.WriteLine("GREEN native denial, movement, optional tool loss, popup, late/replayed grant over new panel, disconnect and unload");
        }

        internal static int NativeTests(string saves)
        {
            try {
                Install();
                Fixture("WILDLIFE_Stag");
                var testPanel=InterfaceManager.bodyPanel;
                testPanel.failDuringOpen=true;
                Views[focus].Interaction.PerformInteraction();
                Check(!testPanel.IsEnabled() && native==null && opened==null && Sent.Count==0 && HUDMessage.Last.Contains("открыть") && !HUDMessage.Last.Contains("Shift"),
                    "partial native open left an orphan overlay or offered a shortcut");
                testPanel.failDuringOpen=false;
                Tick(); GroundMenu(); Tick(KeyCode.Backspace);
                var p=GroundMenu();
                Tick(KeyCode.Return);
                Check(!CanvasUI.m_ChatIsOpen,"native Return opened invisible chat");
                var foreign=new Panel_Base();
                foreign.Show(true);
                InterfaceManager.instance.m_PanelCache.Add(typeof(Panel_Base),foreign);
                p.OnHarvest(); Tick();
                Check(opened==null && p.IsEnabled() && foreign.IsEnabled() && Sent.Count==0,"closed foreign overlay or accepted input under it");
                p.HarvestSuccessful(); Check(p.localEffects==0,"unprotected detached native panel");
                foreign.Show(false); Tick();
                Check(!p.IsEnabled(),"did not release native panel after foreign overlay closed");
                p=GroundMenu();
                var inventoryBody=new BodyHarvest();
                p.Enable(true,inventoryBody,false,ComingFromScreenCategory.Inventory);
                Tick(); p.OnHarvest(); p.OnQuarter(); p.TransferMeatFromCarcassToInventory();
                Check(p.localEffects==3 && p.IsEnabled() && p.m_BodyHarvest==inventoryBody &&
                    p.m_MenuItem_Meat.m_HarvestWeightIncrements==new ItemWeight(.5f),"inventory panel affected");
                p.OnCancel();
                p.Enable(true,new BodyHarvest{parentHook=new Comps.BaseAiHook()},false,ComingFromScreenCategory.NotUI);
                Check(!p.IsEnabled(),"real network AI entered vanilla panel");
                p=GroundMenu(); p.localEffects=0; p.OnCancel(); Tick(KeyCode.Return);
                Check(CanvasUI.m_ChatIsOpen && !p.IsEnabled(),"native cancel did not restore chat");
                CanvasUI.m_ChatIsOpen=false;
                Fixture("WILDLIFE_Stag"); GroundMenu(); Tick(KeyCode.Backspace);
                Check(!p.IsEnabled() && work==null && Sent.Count==0,"unexpected work after close");
                Console.WriteLine("GREEN real callback routing, foreign overlay and inventory rebinding, native cancel/chat and failed panel open");
                NativeLifecycle();
                Fixture("WILDLIFE_Stag");
                RabbitClientWire(saves);
                Fixture("WILDLIFE_Stag");
                NativeWire(saves);
                NativeExtraStock(saves);
                return 0;
            } catch(Exception e) { Console.WriteLine("RED native ground panel — "+e); return 42; }
        }
    }
}
