using System;
using System.Linq;
using Il2Cpp;
using SkyCoop;
using UnityEngine;

namespace Carcass.ClientSide
{
    public static partial class Harvest
    {
        static int MeatTests(string saves)
        {
            try {
                Install();
                var prefab=AssetManager.RawDeer.GetComponent<GearItem>();
                prefab.m_FoodItem=null;
                prefab.m_FoodWeight=null;
                var authored=prefab.gameObject.GetComponent<FoodWeight>();
                foreach(var (units,hide,guts,bitmap) in new[]{(1,0,0,false),(4,0,0,true),(18,0,0,false),
                        (18,1,0,false),(18,1,2,false),(32,0,0,false)}) {
                    Fixture("WILDLIFE_Stag");
                    authored.m_CaloriesPerKG=713;
                    var knife=GameManager.bag.tool=new GearItem{name="GEAR_Knife"};
                    if(bitmap) {
                        OpenRabbit();
                        for(int i=0;i<units;i++) Tick(KeyCode.RightArrow);
                        Tick(KeyCode.KeypadEnter);
                    } else {
                        var p=GroundMenu();
                        Check(p.m_BodyHarvest.m_MeatPrefab==prefab.gameObject,"native meat row bound to incorrect prefab");
                        p.selectedTool=knife;
                        p.m_MenuItem_Meat.HarvestAmount=new(units/4f);
                        p.m_MenuItem_Hide.HarvestUnits=hide;
                        p.m_MenuItem_Gut.HarvestUnits=guts;
                        p.OnHarvest();
                    }
                    var request=Sent.SingleOrDefault();
                    Check(request?.Op=="start" && request.Take.SequenceEqual(new[]{units,hide,guts,0,0}),
                        $"Stag {units}/4 kg, authored FoodItem and FoodWeight, both caches null: expected start, got {request?.Op??"no packet"}; notice={notice}");
                    Check(GameManager.player.inventory.Count==0 && knife.wear==0,"precheck spawned or charged");
                    var ack=Accept(request);
                    authored.m_CaloriesPerKG=0; // the quote must survive through grant
                    Time.realtimeSinceStartup+=ack.Seconds+1;
                    Tick();
                    Check(Sent.Last().Op=="finish","missing finish");
                    var grant=new Message{Op="grant",Scene="Lake",Id=rabbitId,Action=request.Action,
                        Version=ack.Version,Token=ack.Token,Take=request.Take};
                    Deliver(grant); Deliver(grant);
                    var items=GameManager.player.inventory;
                    var meat=items.Where(item=>item.name==prefab.name).ToArray();
                    Check(meat.Length==(units+3)/4 && items.Count==meat.Length+hide+guts,"missing or duplicate inventory reward");
                    for(int i=0;i<meat.Length;i++) {
                        var food=meat[i].gameObject.GetComponent<FoodItem>();
                        float kg=Math.Min(4,units-4*i)/4f;
                        Check(meat[i]!=prefab && food!=prefab.gameObject.GetComponent<FoodItem>() &&
                            meat[i].WeightKG.Kg==kg && food.m_CaloriesTotal==713*kg && food.m_CaloriesRemaining==713*kg,
                            "wrong portion weight or calories on inventory instance");
                    }
                    Check(prefab.WeightKG.Kg==0 && prefab.gameObject.GetComponent<FoodItem>().m_CaloriesTotal==0 &&
                        prefab.m_FoodItem==null && prefab.m_FoodWeight==null,"shared prefab modified");
                    Check(knife.wear==(bitmap?0:1) && GameManager.hunger.charged==ack.Seconds*1.5f,"incorrect cost");
                    Console.WriteLine($"GREEN Stag {units/4f} kg hide={hide} guts={guts} bitmap={bitmap}, exact portions at 713 kcal/kg");
                }
                MeatFallbacks(prefab);
                MeatStock(saves,prefab);
                return 0;
            } catch(Exception e) {Console.WriteLine("RED ground meat: "+e);return 42;}
        }

        static void MeatFallbacks(GearItem deer)
        {
            Fixture("WILDLIFE_Stag");
            var p=GroundMenu();
            var target=p.m_BodyHarvest;
            var corpse=BodyView.HarvestTemplate(session.Bodies[opened]);
            corpse.m_MeatPrefab=null;
            var wolf=AssetManager.GetAssetFromGame<GameObject>("GEAR_RawMeatWolf");
            target.m_MeatPrefab=wolf;
            // Neither the wrong species nor a cooked food with valid numbers is an award.
            var food=deer.gameObject.GetComponent<FoodItem>();
            var weight=deer.gameObject.GetComponent<FoodWeight>();
            weight.m_CaloriesPerKG=float.NaN;
            food.m_CaloriesTotal=561;
            deer.m_GearItemData=new(){m_BaseWeight=new(.75f)};
            p.m_MenuItem_Meat.HarvestAmount=new(1);
            p.OnHarvest();
            Check(work?.Loot[0]==deer && Logger.messages.Any(s=>s.Contains("wrong-meat") && s.Contains("GEAR_RawMeatWolf")) &&
                Logger.messages.Any(s=>s.Contains("source=species-key") && s.Contains("basis=total/baseWeight density=748")),
                "wrong species or incorrect fallback density");
            p.OnBack();

            var cooked=new GameObject("GEAR_CookedMeatDeer");
            cooked.AddComponent<GearItem>();
            cooked.AddComponent<FoodItem>().m_CaloriesTotal=100;
            cooked.AddComponent<FoodWeight>().m_CaloriesPerKG=100;
            p=GroundMenu();
            p.m_BodyHarvest.m_MeatPrefab=cooked;
            deer.gameObject.components.Remove(typeof(FoodWeight));
            deer.WeightKG=new(1.5f);
            p.m_MenuItem_Meat.HarvestAmount=new(.25f);
            p.OnHarvest();
            Check(work?.Loot[0]==deer && Logger.messages.Any(s=>s.Contains("wrong-meat") && s.Contains(cooked.name)) &&
                Logger.messages.Any(s=>s.Contains("source=species-key") && s.Contains("basis=total/WeightKG density=374")),
                "cooked food accepted or wrong calories/weight ratio");
            p.OnBack();
            deer.gameObject.components[typeof(FoodWeight)]=weight;
            // A species-specific authored reference can have a non-catalog name (e.g. DLC).
            var custom=new GameObject("AuthoredVenison");
            var gear=custom.AddComponent<GearItem>();
            custom.AddComponent<FoodItem>().m_IsRawMeat=true;
            custom.AddComponent<FoodWeight>().m_CaloriesPerKG=887;
            p=GroundMenu();
            p.m_BodyHarvest.m_MeatPrefab=custom;
            p.m_MenuItem_Meat.HarvestAmount=new(.25f);
            p.OnHarvest();
            Check(work?.Loot[0]==gear && Logger.messages.Any(s=>s.Contains("source=panel.m_MeatPrefab") &&
                s.Contains("prefab=AuthoredVenison") && s.Contains("density=887")),"lost actual raw meat reference");
            p.OnBack();
            corpse.m_MeatPrefab=deer.gameObject;
            food.m_CaloriesTotal=0;
            deer.WeightKG=default;
            deer.m_GearItemData=null;
            Console.WriteLine("GREEN actual panel meat, rejected wolf/cooked references, validated deer catalog fallback, authored and runtime weight ratios");
        }

        static void MeatStock(string saves,GearItem deer)
        {
            Fixture("WILDLIFE_Stag");
            SkyCoopServer.FilesManager.SetSavesFolder(saves);
            var server=Baseline.World();
            var wire=new Regression.MemoryWire(server);
            ModMain.scene="Fixture";
            Enter(ModMain.scene);
            GameManager.location.position=new(1,2,2);
            wire.ClientReceive=(type,reader)=>Receive(type,reader);
            ModMain.Client.wire=w=>wire.Raw(0,w);
            var scene=server.m_ScenesData.GetSceneData(ModMain.scene);
            var stag=Baseline.Animal(scene,"WILDLIFE_Stag");
            stag.Damage(server,scene,20);
            var p=GroundMenu();
            var knife=p.selectedTool=new GearItem{name="GEAR_Knife"};
            var food=deer.gameObject.GetComponent<FoodItem>();
            var weight=deer.gameObject.GetComponent<FoodWeight>();
            var gut=AssetManager.GetAssetFromGame<GameObject>("GEAR_Gut");
            var gutGear=gut.GetComponent<GearItem>();
            var other=wire.Views[1].State;
            void Reject(string reason) {
                p.OnHarvest();
                Check(notice?.Contains(reason)==true && work==null && Sent.Count==0 && p.IsEnabled() &&
                    knife.wear==0 && GameManager.player.inventory.Count==0 && GameManager.hunger.charged==0 &&
                    other.Bodies[stag.m_GUID].Version==1 && other.Bodies[stag.m_GUID].Left.SequenceEqual(new[]{32,1,2,0,0}),
                    "invalid metadata reserved stock or charged player: "+notice);
            }
            p.m_MenuItem_Meat.HarvestAmount=new(4.5f);
            p.m_MenuItem_Hide.HarvestUnits=1;
            p.m_MenuItem_Gut.HarvestUnits=2;
            foreach(var bad in new[]{0f,-1f,float.NaN,float.PositiveInfinity}) {
                weight.m_CaloriesPerKG=bad;
                Reject("калорийность");
            }
            deer.gameObject.components.Remove(typeof(FoodItem)); Reject("пище");
            deer.gameObject.components[typeof(FoodItem)]=food;
            food.m_IsRawMeat=false; Reject("не подходит");
            food.m_IsRawMeat=true;
            deer.gameObject.components.Remove(typeof(GearItem)); Reject("Не найдено сырое мясо");
            deer.gameObject.components[typeof(GearItem)]=deer;
            weight.m_CaloriesPerKG=713;
            gut.components.Remove(typeof(GearItem)); Reject("GEAR_Gut");
            gut.components[typeof(GearItem)]=gutGear;
            void Finish() {
                p.OnHarvest();
                Check(Pending!=null && Pending.Token!=Guid.Empty,"host did not start");
                wire.Clock+=Pending.Seconds*1000;
                Time.realtimeSinceStartup+=Pending.Seconds+.2f;
                Tick();
            }
            weight.m_CaloriesPerKG=0;
            p.m_MenuItem_Meat.HarvestAmount=default;
            Finish();
            Check(other.Bodies[stag.m_GUID].Left.SequenceEqual(new[]{32,0,0,0,0}) && knife.wear==1 &&
                GameManager.player.inventory.Count(item=>item.name=="GEAR_Gut")==2 &&
                GameManager.player.inventory.Count(item=>item.name=="GEAR_LeatherHide")==1,"hide/gut control");
            p=GroundMenu();
            weight.m_CaloriesPerKG=713;
            p.selectedTool=knife;
            p.m_MenuItem_Meat.HarvestAmount=new(.25f);
            Finish();
            var portion=GameManager.player.inventory.Last();
            Check(knife.wear==2 && other.Bodies[stag.m_GUID].Left.SequenceEqual(new[]{31,0,0,0,0}) &&
                portion.name==deer.name && portion.WeightKG.Kg==.25f &&
                portion.gameObject.GetComponent<FoodItem>().m_CaloriesRemaining==178.25f,"meat-only reopen failed");
            Check(Logger.messages.Any(s=>s.StartsWith("Carcass meat invalid-density") && s.Contains("foodCached=False") &&
                s.Contains("weightCached=False") && s.Contains("foodComponent=True") && s.Contains("weightComponent=True")),
                "missing component diagnostics");
            p=GroundMenu();
            p.m_MenuItem_Meat.HarvestAmount=new(.25f);
            weight.m_CaloriesPerKG=0;
            int packetCount=Sent.Count;
            for(int i=0;i<100;i++) p.OnHarvest();
            Check(Logger.messages.Count(s=>s.StartsWith("Carcass meat "))<=64 && Sent.Count==packetCount,
                "repeated invalid confirmations were unbounded");
            p.OnBack();
            foreach(var prefix in new[]{"Carcass meat ok","Carcass meat invalid-density","Carcass meat missing-food"})
                Console.WriteLine(Logger.messages.First(s=>s.StartsWith(prefix)));
            Console.WriteLine("GREEN mixed negative controls: absent gear/food/gut, invalid densities, zero packets/stock change/wear; bounded diagnostics");
            Console.WriteLine("GREEN same Stag via production client/host packets: hide and two guts, reopen 32 meat only, knife grants 0.25 kg, remaining 31 units");
        }
    }
}
