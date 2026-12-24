using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Carcass.ServerSide;
using Il2Cpp;
using SkyCoop;
using UnityEngine;

namespace Carcass.ClientSide
{
    public static partial class Harvest
    {
        enum NeighborPlacement { Margin, NearerDeer, NearerRabbit, ExactTie }

        static (string winner,string loser) AimAtNeighbors(RabbitWorld w,bool rabbitFirst,NeighborPlacement placement,bool rabbitWinsTie=false)
        {
            const string low="00000000-0000-0000-0000-000000000001", high="00000000-0000-0000-0000-000000000002";
            string rabbit=rabbitWinsTie ? low : high, deer=rabbitWinsTie ? high : low;
            void Spawn(string id,string species,float x,float z) {
                var animal=Baseline.Animal(w.Scene,species);
                w.Scene.m_Animals.Remove(animal.m_GUID);
                w.Scene.m_Animals.Add(animal.m_GUID=id,animal);
                animal.m_Position=new(x,2,z);
                animal.Damage(w.Host,w.Scene,100);
            }
            bool rabbitOnRay=placement!=NeighborPlacement.Margin, tie=placement==NeighborPlacement.ExactTie;
            float rabbitX=rabbitOnRay ? 1.08f : 1.19f, deerZ=tie ? 3 : placement==NeighborPlacement.NearerRabbit ? 3.06f : 2.94f;
            if(rabbitFirst) Spawn(rabbit,"WILDLIFE_Rabbit",rabbitX,3);
            Spawn(deer,"WILDLIFE_Stag",1,deerZ);
            if(!rabbitFirst) Spawn(rabbit,"WILDLIFE_Rabbit",rabbitX,3);
            bool rabbitWins=placement==NeighborPlacement.NearerRabbit || (tie && rabbitWinsTie);
            string winner=rabbitWins ? rabbit : deer, loser=rabbitWins ? deer : rabbit;
            var camera=GameManager.camera.transform;
            camera.forward=new(0,0,1);
            camera.position=new(rabbitWins ? .92f : 1.15f,2,2);
            Tick();
            Check(focus==loser && Views.Keys.First()==(rabbitFirst ? rabbit : deer),"incorrect initial focus or enumeration order");

            camera.position=new(1,2,2);
            var ray=new Ray(camera.position,camera.forward);
            var rabbitView=Views[rabbit];
            var deerView=Views[deer];
            Check(rabbitView.RabbitAim.IntersectRay(ray,out float soft) && Math.Abs(soft-.77f)<.001f &&
                deerView.Bounds.IntersectRay(ray,out float exact) && Math.Abs(exact-(deerZ-2.09f))<.001f &&
                rabbitView.Bounds.IntersectRay(ray,out float physical)==rabbitOnRay &&
                (!rabbitOnRay || (tie ? physical==exact : (physical<exact)==rabbitWins)),
                "incorrect neighboring collider geometry");
            return (winner,loser);
        }

        static void NeighboringDeer(RabbitWorld w,bool rabbitFirst,NeighborPlacement placement,bool rabbitWinsTie=false)
        {
            var (winner,loser)=AimAtNeighbors(w,rabbitFirst,placement,rabbitWinsTie);
            bool rabbitWins=Views[winner].IsRabbit, tie=placement==NeighborPlacement.ExactTie;
            GearItem gear=null;
            GameObject target=null;
            var chosen=Views[winner].Interaction;
            var stale=Views[loser].Interaction;
            if(!rabbitWins && !tie) {
                var floor=new GameObject("floor").AddComponent<BoxCollider>();
                FindGround(new RaycastHit{collider=floor,point=new(1,2,2.84f),normal=new(0,1,0)},ref gear,ref target);
                Check(!target,"rabbit margin displaced physical deer");
            }
            if(tie) {
                // Unity may hit either coincident surface and may already have mapped its interaction.
                foreach(var collider in new[]{chosen,stale}) {
                    var tiedHit=new RaycastHit{collider=collider.GetComponent<BoxCollider>()};
                    foreach(var mapped in new GameObject[]{null,collider.gameObject}) {
                        target=mapped;
                        FindGround(tiedHit,ref gear,ref target);
                        Check(target==chosen.gameObject,"tied native hit did not map to canonical body");
                    }
                }
                var otherHit=new RaycastHit{collider=stale.GetComponent<BoxCollider>()};
                target=new GameObject("ordinary interaction");
                var ordinary=target;
                FindGround(otherHit,ref gear,ref target);
                Check(target==ordinary,"tie displaced another interaction");
                target=null;
                gear=BodyView.RabbitGear();
                FindGround(otherHit,ref gear,ref target);
                Check(!target && gear==BodyView.RabbitGear(),"tie displaced another gear item");
                gear=null;
            }
            Check(!stale.PerformInteraction() && opened==null && Sent.Count==0,"accepted stale callback before Update");
            Tick();
            Check(focus==winner && chosen.HoverText==(rabbitWins ? "Заяц" : "Олень"),"wrong prompt");
            Input.shift=true;
            Tick(KeyCode.G);
            Check(opened==null && native==null && Sent.Count==0,"Shift+G started an action");
            Input.shift=false;
            Tick(KeyCode.Backspace);
            Tick();
            // A soft or farther rabbit must not impose its aim guard on a nearer deer.
            if(!rabbitWins && !tie) GameManager.player.aiming=true;
            var nativeHit=tie ? stale : chosen;
            var hit=new RaycastHit{collider=nativeHit.GetComponent<BoxCollider>()};
            target=null;
            FindGround(hit,ref gear,ref target);
            Check(target==chosen.gameObject && target.GetComponent<Il2CppTLD.Interactions.SimpleInteraction>().PerformInteraction(),
                "native interaction missed chosen body");
            Check(rabbitWins ? Sent.Single(m=>m.Op=="pickup").Id==winner && GameManager.player.inventory.Count==1 :
                opened==winner && InterfaceManager.bodyPanel.IsEnabled(),"LMB acted on the wrong body");
        }

        // Intersect small planar surfaces with each actual ray segment (aim or center sight).
        static RaycastHit[] SurfaceHits(Ray ray,float range,RaycastHit[] surfaces)
        {
            float Dot(Vector3 a,Vector3 b)=>a.x*b.x+a.y*b.y+a.z*b.z;
            var hits=new List<RaycastHit>();
            foreach(var surface in surfaces) {
                float slope=Dot(ray.direction,surface.normal);
                if(slope==0) continue;
                float t=Dot(surface.point-ray.origin,surface.normal)/slope;
                var point=ray.origin+new Vector3(t*ray.direction.x,t*ray.direction.y,t*ray.direction.z);
                if(t<0 || Vector3.Distance(point,ray.origin)>range || Vector3.Distance(point,surface.point)>.04f) continue;
                hits.Add(new RaycastHit{point=point,normal=surface.normal,collider=surface.collider});
            }
            return hits.ToArray();
        }

        static void FloorBeforeRabbit(RabbitWorld w,bool live)
        {
            var id=w.Spawn(live);
            var camera=GameManager.camera.transform;
            camera.position=new(1,3.6776f,1.5966f);
            camera.forward=new(0,-.8f,.6f);
            Tick();
            var view=Views[id];
            var ray=new Ray(camera.position,camera.forward);
            var floor=new RaycastHit{collider=new GameObject("floor").AddComponent<BoxCollider>(),normal=new(0,1,0),
                point=new(1,1.98f,2.8698f)};
            Check(view.RabbitAim.IntersectRay(ray,out float soft) && Math.Abs(soft-1.9557f)<.001f,"soft entry geometry");
            Check(view.Bounds.IntersectRay(ray,out float physical) && Math.Abs(physical-2.189f)<.001f &&
                Math.Abs(Vector3.Distance(camera.position,floor.point)-2.122f)<.001f &&
                Math.Abs(MathF.Sqrt(view.Bounds.SqrDistance(floor.point))-.04f)<.001f,"floor/box geometry");
            var surfaces=new[]{floor};
            Physics.surfaces=(r,d)=>SurfaceHits(r,d,surfaces);
            var center=view.Bounds.center;
            Check(Physics.surfaces(ray,soft).Length==0 && Physics.surfaces(ray,physical).Length==1 &&
                Physics.surfaces(new Ray(ray.origin,center-ray.origin),Vector3.Distance(ray.origin,center)).Length==0,
                "floor should block physical entry only");

            void Blocked(string why,params RaycastHit[] obstacles) {
                surfaces=obstacles;
                int requests=Sent.Count;
                Input.shift=true;
                Tick(KeyCode.G);
                GameObject mapped=null; GearItem gear=null;
                FindGround(obstacles[0],ref gear,ref mapped);
                Check(focus==null && opened==null && !mapped && !view.Interaction.PerformInteraction() && Sent.Count==requests,
                    "targeted rabbit through "+why);
            }
            var wall=new RaycastHit{collider=new GameObject("wall").AddComponent<BoxCollider>(),normal=new(0,0,-1),
                point=floor.point};
            Blocked("wall",wall);
            wall.point+=new Vector3(0,-.016f,.012f); // Behind the floor, still in front of the physical box.
            Blocked("wall behind floor",floor,wall);
            wall.point=new(1,1.928f,2.909f); // A wall in the last 2 mm before the box.
            Blocked("wall at box entry",floor,wall);
            wall.point=new(1,(center.y+ray.origin.y)/2,(center.z+ray.origin.z)/2);
            Blocked("covered center",floor,wall);
            var item=new GameObject("dropped gear");
            item.AddComponent<GearItem>();
            var competing=floor;
            competing.collider=item.AddComponent<BoxCollider>();
            Blocked("gear",competing);
            var other=new GameObject("interactable");
            other.AddComponent<Il2CppTLD.Interactions.SimpleInteraction>();
            competing.collider=other.AddComponent<BoxCollider>();
            Blocked("foreign interaction",competing);
            var distant=floor;
            distant.point=new(1,2.1124f,2.7705f); // Just inside the soft corner but over 14 cm from the box.
            Check(view.Bounds.SqrDistance(distant.point)>.14f*.14f,"distant floor geometry");
            Blocked("distant floor",distant);

            var box=new RaycastHit{collider=view.Interaction.GetComponent<BoxCollider>(),normal=new(0,0,-1),
                point=new(1,1.9264f,2.91f)};
            surfaces=new[]{floor,box};
            Tick();
            Check(focus==id && view.Interaction.HoverText=="Заяц","visible floor-assisted rabbit has no prompt");
            Tick(KeyCode.G);
            Check(opened==null && native==null,"wrong Shift+G action");
            Input.shift=false;
            if(!live) Tick(KeyCode.Backspace);
            Tick();
            GearItem pickup=null; GameObject target=null;
            FindGround(floor,ref pickup,ref target);
            Check(target==view.Interaction.gameObject && target.GetComponent<Il2CppTLD.Interactions.SimpleInteraction>().PerformInteraction(),
                "LMB missed visible floor-assisted rabbit");
            Check(live ? GameManager.player.m_ItemInHands?.m_WildlifeItem && GameManager.player.inventory.Count==0 :
                GameManager.player.inventory.Count==1 && !session.Bodies.ContainsKey(id),"incorrect floor-assisted pickup");
        }

        static int RabbitInteractionTests(string saves)
        {
            Install();
            int failures=0;
            var prefab=BodyView.RabbitGear();
            var component=prefab.GetComponent<BodyHarvest>();
            void Scenario(string name,Action<RabbitWorld> run) {
                prefab.gameObject.components[typeof(BodyHarvest)]=component;
                prefab.m_BodyHarvest=component;
                Physics.centerHits=Array.Empty<Component>();
                Physics.surfaces=null;
                Input.shift=false;
                InterfaceManager.bodyPanel=new();
                try {
                    run(new RabbitWorld(Path.Combine(saves,name)));
                    Console.WriteLine("GREEN "+name);
                } catch(Exception e) { failures++; Console.WriteLine("RED "+name+" — "+e.Message); }
            }
            foreach(bool prefabCache in new[]{false,true})
                Scenario("inventory-prefab-cache-"+prefabCache,w=>{
                    prefab.m_BodyHarvest=prefabCache ? component : null;
                    GameManager.player.uncachedInstance=true;
                    var id=w.Spawn(false);
                    var replies=w.Capture(()=>RabbitWorld.Interact(id));
                    Check(replies.Any(m=>m.Op=="carried"),"no host pickup for authored BodyHarvest, notice="+HUDMessage.Last);
                    replies.ForEach(Deliver); replies.ForEach(Deliver);
                    var gear=GameManager.player.inventory.Single();
                    var panel=InterfaceManager.bodyPanel;
                    var inventory=new Panel_Inventory();
                    inventory.selected.m_GearItem=gear;
                    inventory.OnHarvest();
                    var target=panel.m_BodyHarvest;
                    Check(target && target!=component && target.m_MeatAvailableKG.Kg==1 &&
                        target.m_GutAvailableUnits==1 && target.m_HideAvailableUnits==1,"inventory did not bind initialized instance");
                    panel.OnHarvest(); panel.OnCancel();
                    Check(panel.localEffects==1 && !panel.IsEnabled() && !Sent.Any(m=>m.Op=="start") &&
                        prefab.m_BodyHarvest==(prefabCache?component:null) && !component.m_HasInitialized,
                        "native inventory action intercepted or asset mutated");
                });
            Scenario("inventory-returns-asset",w=>{
                var id=w.Spawn(false);
                // Simulate an ambiguous return after insertion. Retrying Give or
                // initializing this reference would duplicate or mutate assets.
                GameManager.player.inventoryResult=_=>prefab;
                var replies=w.Capture(()=>RabbitWorld.Interact(id));
                replies.ForEach(Deliver); replies.ForEach(Deliver);
                Input.shift=true; Tick(KeyCode.G);
                Check(GameManager.player.inventory.Count==1 && !component.m_HasInitialized && opened==null &&
                    !session.Bodies.ContainsKey(id) && HUDMessage.Last?.Contains("Сервер подтвердил")==true &&
                    !Sent.Any(m=>m.Op=="start"),"ambiguous insertion mutated prefab, retried or opened fallback");
            });
            Scenario("mixed-ground-and-partial",w=>{
                var id=w.Spawn(false);
                prefab.gameObject.components.Remove(typeof(BodyHarvest));
                prefab.m_BodyHarvest=null;
                RabbitWorld.Interact(id);
                var panel=InterfaceManager.bodyPanel;
                Check(opened==id && panel.IsEnabled() && Sent.Count==0,"preflight did not open the stock panel");
                var knife=panel.selectedTool=new GearItem{name="GEAR_Knife"};
                Tick();
                panel.m_MenuItem_Meat.HarvestAmount=new(.25f);
                panel.m_MenuItem_Hide.HarvestUnits=panel.m_MenuItem_Gut.HarvestUnits=1;
                panel.OnHarvest();
                Check(Pending!=null && Pending.Token!=Guid.Empty,"no host lease");
                w.Wire.Clock+=Pending.Seconds*1000; Time.realtimeSinceStartup+=Pending.Seconds+.2f;
                Tick();
                var items=GameManager.player.inventory;
                var meat=items.Single(g=>g.name=="GEAR_RawMeatRabbit");
                Check(items.Count==3 && items.Any(g=>g.name=="GEAR_RabbitPelt") && items.Any(g=>g.name=="GEAR_Gut") &&
                    meat.WeightKG.Kg==.25f && meat.GetComponent<FoodItem>().m_CaloriesRemaining==125 && knife.wear==1 &&
                    w.Wire.Views[1].State.Bodies[id].Left.SequenceEqual(new[]{3,0,0,0,0}),"mixed rabbit payout or host balance");
                RabbitWorld.Interact(id);
                Check(opened==id && panel.IsEnabled() && panel.m_MenuItem_Meat.HarvestAmountAvailable==new Il2CppTLD.IntBackedUnit.ItemWeight(.75f) && !Sent.Any(m=>m.Op=="pickup"),
                    "partial stock did not open directly");
                Tick(KeyCode.Backspace); Input.shift=true; Tick(KeyCode.G);
                Check(opened==null && !panel.IsEnabled(),"shortcut bypassed normal interaction");
            });
            Scenario("stale-focus-and-small-ground-hit",w=>{
                const string id="00000000-0000-0000-0000-000000000003", scene="RabbitInteractionFixture";
                var b=new Body{Id=id,Prefab="WILDLIFE_Rabbit",Version=1,Left=new[]{4,1,1,0,0},
                    Pose=new[]{1f,2f,3f,0f,0f,0f,1f}};
                w.Scene.m_SceneName=scene;
                w.Host.m_ScenesData.m_LoadedScenes.Add(scene,w.Scene);
                var peer=w.Host.GetPlayerDataByNetPeer(w.Wire.Ends[0]);
                peer.m_Scene=scene;
                peer.m_Position=new(b.Pose[0],b.Pose[1],b.Pose[2]-1);
                Enter(ModMain.scene=scene);
                GameManager.camera.transform.position=GameManager.location.position=new(peer.m_Position.X,peer.m_Position.Y,peer.m_Position.Z);
                GameManager.camera.transform.forward=new(0,0,1);
                Rules.Load(w.Scene,System.Text.Json.JsonSerializer.Serialize(new[]{b}));
                Rules.Replay(w.Host.m_ScenesData,scene,w.Wire.Ends[0]);
                Tick();
                var view=Views[id];
                var hit=new RaycastHit{collider=view.Interaction.gameObject.GetComponent<BoxCollider>()};
                focus=null; // native selection before the next mod Update
                GameObject target=null; GearItem gear=null;
                FindGround(hit,ref gear,ref target);
                Check(target==view.Interaction.gameObject,"exact collider depended on previous Update focus");
                // Aim 10 cm beyond the physical box. The floor is the stock hit.
                GameManager.camera.transform.position+=new Vector3(view.Bounds.size.x/2+.10f,0,0);
                Tick();
                var floor=new GameObject("floor").AddComponent<BoxCollider>();
                hit=new RaycastHit{collider=floor,point=view.Bounds.center+new Vector3(view.Bounds.size.x/2+.10f,0,0),normal=new(0,1,0)};
                target=null;
                FindGround(hit,ref gear,ref target);
                Check(target==view.Interaction.gameObject,"nearby empty floor hit missed small target");
                target=floor.gameObject;
                FindGround(hit,ref gear,ref target);
                Check(target==floor.gameObject,"replaced another interaction");
                var other=new GameObject("ordinary interactable");
                other.AddComponent<Il2CppTLD.Interactions.SimpleInteraction>();
                hit.collider=other.AddComponent<BoxCollider>(); target=null;
                FindGround(hit,ref gear,ref target);
                Check(!target,"claimed another interaction's collider during native selection");
                hit.collider=floor;
                gear=prefab; target=null;
                FindGround(hit,ref gear,ref target);
                Check(target==null && gear==prefab,"replaced another gear hit");
                gear=null; Physics.obstruction=true;
                FindGround(hit,ref gear,ref target);
                Check(!target && !view.Interaction.PerformInteraction() && Sent.Count==0,"targeted through obstruction");
                Physics.obstruction=false;
                Physics.centerHits=new[]{view.Interaction.gameObject.GetComponent<BoxCollider>(),floor};
                FindGround(hit,ref gear,ref target);
                Check(!target && !view.Interaction.PerformInteraction() && Sent.Count==0,"wall masked by own collider");
                Physics.centerHits=Array.Empty<Component>();
                // Supply the selected floor to the physics boundary as well as
                // the stock postfix, so the callback can raycast it again.
                var surface=hit;
                GameManager.camera.transform.position+=new Vector3(0,.15f,0);
                GameManager.camera.transform.forward=new Ray(GameManager.camera.transform.position,
                    surface.point-GameManager.camera.transform.position).direction;
                Physics.surfaces=(r,d)=>SurfaceHits(r,d,new[]{surface});
                FindGround(hit,ref gear,ref target);
                Check(target && target.GetComponent<Il2CppTLD.Interactions.SimpleInteraction>().PerformInteraction() &&
                    GameManager.player.inventory.Count==1 && Rules.Save(w.Scene)=="[]","assisted native interaction did not settle disk row");
            });
            foreach(bool live in new[]{false,true})
                Scenario("floor-before-physical-"+(live?"stunned":"dead"),w=>FloorBeforeRabbit(w,live));
            foreach(bool rabbitFirst in new[]{true,false}) {
                string order=rabbitFirst ? "rabbit-first" : "deer-first";
                foreach(var placement in Enum.GetValues<NeighborPlacement>())
                    Scenario($"nearest-exact-{order}-{placement}",w=>NeighboringDeer(w,rabbitFirst,placement));
                Scenario($"nearest-exact-{order}-ExactTie-low-rabbit",w=>NeighboringDeer(w,rabbitFirst,NeighborPlacement.ExactTie,true));
                foreach(var (guard,block) in new (string,Action<PlayerManager>)[] {
                    ("aim",pm=>pm.aiming=true),
                    ("zoom",pm=>pm.zooming=true),
                    ("active",pm=>pm.ActiveInteraction=new GameObject("other interaction").AddComponent<Il2CppTLD.Interactions.SimpleInteraction>()),
                    ("disabled",pm=>pm.allowInteraction=false)
                }) {
                    Scenario($"deer-tie-{order}-{guard}-mapping",w=>{
                        var (_,rabbit)=AimAtNeighbors(w,rabbitFirst,NeighborPlacement.ExactTie);
                        var collider=Views[rabbit].Interaction.GetComponent<BoxCollider>();
                        var hit=new RaycastHit{collider=collider};
                        block(GameManager.player);
                        foreach(var initial in new GameObject[]{null,collider.gameObject}) {
                            GameObject target=initial; GearItem gear=null;
                            FindGround(hit,ref gear,ref target);
                            Check(target==initial && !gear,"blocked rabbit hit was redirected");
                        }
                    });
                    Scenario($"deer-tie-{order}-{guard}-callback",w=>{
                        var (deer,_)=AimAtNeighbors(w,rabbitFirst,NeighborPlacement.ExactTie);
                        block(GameManager.player);
                        bool handled=Views[deer].Interaction.PerformInteraction();
                        Check(!handled && opened==null && !InterfaceManager.bodyPanel.IsEnabled() && Sent.Count==0,
                            "blocked deer callback accepted or opened harvest");
                    });
                }
            }
            Scenario("shift-respects-active-object-and-weapon",w=>{
                var id=w.Spawn(false);
                Input.shift=true;
                GameManager.player.ActiveInteraction=new();
                Tick(KeyCode.G);
                Check(opened==null && !Views[id].Interaction.PerformInteraction(),"stole active object");
                GameManager.player.ActiveInteraction=null;
                GameManager.player.aiming=true;
                Tick(KeyCode.G);
                Check(opened==null && !Views[id].Interaction.PerformInteraction(),"stole aimed action");
                GameManager.player.aiming=false;
                GameManager.player.allowInteraction=false;
                Tick(KeyCode.G);
                Check(opened==null && Sent.Count==0,"opened during disabled interactions");
            });
            Scenario("pending-and-committed-pickup",w=>{
                var id=w.Spawn(false);
                var replies=w.Capture(()=>RabbitWorld.Interact(id));
                PassDeadline();
                Input.shift=true; Tick(KeyCode.G);
                Check(opened==null,"Shift+G opened on unpaid host debit");
                prefab.m_BodyHarvest=null;
                prefab.gameObject.components.Remove(typeof(BodyHarvest));
                RabbitWorld.Interact(id);
                Check(opened==null,"interaction fallback on pending pickup");
                prefab.gameObject.components[typeof(BodyHarvest)]=component;
                var paid=replies.Single(m=>m.Op=="carried");
                Deliver(paid); Tick(KeyCode.G);
                Check(opened==null && GameManager.player.inventory.Count==1,"fallback before remove broadcast");
                replies.ForEach(Deliver);
                Check(GameManager.player.inventory.Count==1 && !Sent.Any(m=>m.Op=="start"),"replayed debit");
            });
            Scenario("live-missing-preflight",w=>{
                var id=w.Spawn(true);
                prefab.gameObject.components.Remove(typeof(BodyHarvest));
                prefab.m_BodyHarvest=null;
                RabbitWorld.Interact(id); Input.shift=true; Tick(KeyCode.G);
                Check(opened==null && carry==null && !Sent.Any(m=>m.Op!="stone") && !GameManager.player.inventory.Any(),
                    "live animal entered ground settlement");
            });
            Scenario("diagnostic-budget",w=>{
                var id=w.Spawn(false);
                for(int i=0;i<60;i++) {
                    Physics.obstruction=(i%2)==0;
                    Tick();
                }
                var samples=Logger.messages.Where(s=>s.StartsWith("Carcass rabbit/")).ToArray();
                Check(samples.GroupBy(s=>s.Split(' ')[1]).All(g=>g.Count()<=16),"stage budget exceeded");
                foreach(string stage in new[]{"receive","view","aim","find","interact","preflight","request","carried",
                    "inventory","inventory-ready","inventory-action","inventory-panel","ground"}) {
                    var sample=samples.FirstOrDefault(s=>s.StartsWith("Carcass rabbit/"+stage+" "));
                    Check(sample!=null,"missing diagnostic "+stage);
                    Console.WriteLine(sample);
                }
            });
            return failures==0 ? 0 : 42;
        }
    }
}
