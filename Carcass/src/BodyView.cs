using System;
using System.Collections.Generic;
using System.Linq;
using Il2Cpp;
using Il2CppTLD.IntBackedUnit;
using SkyCoop;
using UnityEngine;
using Object=UnityEngine.Object;

namespace Carcass.ClientSide
{
    internal sealed class BodyView : IDisposable
    {
        public readonly GameObject Root;
        public BoxCollider Collider;
        // A live-stun "hidden" message can retire the view a frame before
        // "held" validates the hand transfer against its last visible geometry.
        Bounds retiredBounds;
        public Bounds Bounds => Collider ? Collider.bounds : retiredBounds;
        public Bounds RabbitAim {
            get {
                var aim=Bounds;
                aim.Expand(0.28f);
                return aim;
            }
        }
        public bool IsRabbit;
        internal string LastAim, LastRay;
        public Il2CppTLD.Interactions.SimpleInteraction Interaction;
        readonly List<Mesh> owned = new();
        BodyView(string id) { Root=new GameObject("SkyCoop carcass "+id); }
        internal static Vector3 Position(Body b) => new Vector3(b.Pose[0],b.Pose[1],b.Pose[2]);

        static readonly Dictionary<string,GameObject> assets = new();
        static GameObject Asset(string key)
        {
            if (key==null) return null;
            if (assets.TryGetValue(key,out var found) && found) return found;
            var prefab=AssetManager.GetAssetFromGame<GameObject>(key);
            if (prefab) assets[key]=prefab;
            return prefab;
        }
        static GameObject Corpse(Body b, GameObject wildlife)
        {
            string key = Species.Group(b.Prefab) switch {
                "deer" => b.Prefab=="WILDLIFE_Doe" ? "CORPSE_Doe" : "CORPSE_Deer",
                "wolf" => "CORPSE_Wolf", "moose" => "CORPSE_Moose",
                "rabbit" => "GEAR_RabbitCarcass", "bird" => "GEAR_PtarmiganCarcass", _ => null
            };
            GameObject corpse;
            try { corpse=Asset(key); }
            catch(Exception e) when (b.Prefab=="WILDLIFE_Rabbit") {
                Harvest.RabbitLog("corpse-asset",b.Id,e.Message);
                corpse=null;
            }
            if (corpse) return corpse;
            var ai=wildlife ? wildlife.GetComponent<BaseAi>() : null;
            return ai ? ai.m_CarcassPrefab : null;
        }
        // Copy only rendering geometry. No wildlife, harvest, pickup, save or AI component
        // ever awakes on the visual, including in the frame it is created.
        public static BodyView Create(Body b,bool stunned=false)
        {
            var view=new BodyView(b.Id);
            try {
                var wildlife=Asset(b.Prefab);
                var corpse=Corpse(b,wildlife);
                bool distinctCoat=b.Prefab.Contains("aurora",StringComparison.OrdinalIgnoreCase) ||
                    (Species.Group(b.Prefab)=="wolf" && b.Prefab!="WILDLIFE_Wolf");
                bool laidOver=(stunned || distinctCoat) && wildlife && view.CopyMeshes(wildlife);
                if(stunned && !laidOver) throw new InvalidOperationException("missing stunned rabbit mesh");
                if (!laidOver && (!corpse || !view.CopyMeshes(corpse))) {
                    if (distinctCoat || !wildlife || !view.CopyMeshes(wildlife))
                        throw new InvalidOperationException("Нет видимой модели "+b.Prefab);
                    laidOver=true;
                }
                var p=b.Pose;
                var rotation=new Quaternion(p[3],p[4],p[5],p[6]);
                if (laidOver) rotation *= Quaternion.Euler(0,0,85);
                view.Root.transform.SetPositionAndRotation(Position(b),rotation);
                var renderers=view.Root.GetComponentsInChildren<MeshRenderer>();
                var bounds=renderers[0].bounds;
                foreach (var renderer in renderers) bounds.Encapsulate(renderer.bounds);
                var offset=new Vector3(p[0]-bounds.center.x,p[1]-bounds.min.y,p[2]-bounds.center.z);
                view.Root.transform.position+=offset;
                bounds.center+=offset;
                view.IsRabbit=b.Prefab=="WILDLIFE_Rabbit";
                bounds.Expand(0.18f);
                var hit=new GameObject("Carcass interaction");
                hit.transform.position=bounds.center;
                hit.transform.SetParent(view.Root.transform,true);
                hit.layer=vp_Layer.Gear;
                view.Collider=hit.AddComponent<BoxCollider>();
                view.Collider.size=bounds.size;
                view.Interaction=hit.AddComponent<Il2CppTLD.Interactions.SimpleInteraction>();
                var label=Species.Group(b.Prefab) switch {
                    "deer"=>b.Prefab=="WILDLIFE_Doe"?"Лань":"Олень","wolf"=>"Волк","bear"=>"Медведь","moose"=>"Лось",
                    "rabbit"=>"Заяц","bird"=>"Куропатка","cougar"=>"Пума",_=>"Туша"
                };
                view.Interaction.m_DefaultHoverText=new LocalizedString{m_LocalizationID=label};
                view.Interaction.HoverText=label;
                view.Interaction.m_CanInteract=true;
                if(view.IsRabbit) Harvest.RabbitLog("view",b.Id,$"stunned={stunned} pose={Position(b)} center={bounds.center} collider={bounds.size} aim={view.RabbitAim.size} layer={hit.layer}");
                return view;
            } catch { view.Dispose(); throw; }
        }
        bool CopyMeshes(GameObject template)
        {
            var skip=new HashSet<int>();
            foreach (var group in template.GetComponentsInChildren<LODGroup>(true)) {
                var levels=group.GetLODs();
                for(int i=1;i<levels.Length;i++)
                    foreach(var r in levels[i].renderers) if (r) skip.Add(r.GetInstanceID());
                if (levels.Length>0) foreach(var r in levels[0].renderers) if (r) skip.Remove(r.GetInstanceID());
            }
            int count=0;
            foreach(var r in template.GetComponentsInChildren<Renderer>(true)) {
                if (!r.enabled || skip.Contains(r.GetInstanceID())) continue;
                var node=r.transform;
                while(node && node!=template.transform && node.gameObject.activeSelf) node=node.parent;
                if(node!=template.transform) continue;
                var skin=r.TryCast<SkinnedMeshRenderer>();
                Mesh mesh;
                if(skin && skin.sharedMesh) {
                    mesh=new Mesh(); owned.Add(mesh); skin.BakeMesh(mesh,false);
                } else {
                    var filter=r.GetComponent<MeshFilter>();
                    if (!filter) continue;
                    mesh=filter.sharedMesh;
                }
                if (!mesh || mesh.vertexCount==0) continue;
                var part=new GameObject(r.name);
                part.transform.SetParent(Root.transform,false);
                part.transform.localPosition=template.transform.InverseTransformPoint(r.transform.position);
                part.transform.localRotation=Quaternion.Inverse(template.transform.rotation)*r.transform.rotation;
                part.transform.localScale=r.transform.lossyScale;
                part.AddComponent<MeshFilter>().sharedMesh=mesh;
                part.AddComponent<MeshRenderer>().sharedMaterials=r.sharedMaterials;
                count++;
            }
            return count!=0;
        }
        public void Dispose()
        {
            if(Collider) retiredBounds=Collider.bounds;
            if (Root) Object.Destroy(Root);
            foreach(var mesh in owned) if(mesh) Object.Destroy(mesh);
        }

        static GearItem Gear(GameObject obj) => obj ? obj.GetComponent<GearItem>() : null;
        internal static BodyHarvest HarvestTemplate(Body b)
        {
            var wildlife=Asset(b.Prefab);
            var corpse=Corpse(b,wildlife);
            var template=corpse ? corpse.GetComponentInChildren<BodyHarvest>(true) : null;
            if(template || !wildlife) return template;
            template=wildlife.GetComponentInChildren<BodyHarvest>(true);
            return template ? template : wildlife.GetComponent<BaseAi>()?.m_BodyHarvest;
        }
        internal static GearItem RabbitGear() => Gear(Asset("GEAR_RabbitCarcass"));

        internal static BodyHarvest InstantiateHarvest(Body b,GameObject staging)
        {
            var corpse=Corpse(b,Asset(b.Prefab));
            // Use an authored ground carcass hierarchy. An AI or a carryable gear prefab
            // would run an independent wildlife/pickup lifecycle on activation.
            if(!corpse || corpse.GetComponentInChildren<BaseAi>(true) || corpse.GetComponentInChildren<GearItem>(true) ||
                !corpse.GetComponentInChildren<BodyHarvest>(true)) corpse=Asset("CORPSE_Deer");
            var instance=Object.Instantiate(corpse,staging.transform,false);
            var target=instance.GetComponentInChildren<BodyHarvest>(true);
            if(!target) throw new InvalidOperationException("corpse lacks BodyHarvest");
            foreach(var renderer in instance.GetComponentsInChildren<Renderer>(true)) renderer.enabled=false;
            foreach(var col in instance.GetComponentsInChildren<Collider>(true)) col.enabled=false;
            foreach(var script in instance.GetComponentsInChildren<Behaviour>(true)) script.enabled=script==target;
            instance.SetActive(true);
            return target;
        }

        static bool Down(GameObject obj) => obj && (obj.name.Contains("Down",StringComparison.OrdinalIgnoreCase) ||
                                                     obj.name.Contains("Feather",StringComparison.OrdinalIgnoreCase));
        static GearItem Part(BodyHarvest harvest,int index)
        {
            if (!harvest) return null;
            if (index==0) return Gear(harvest.m_MeatPrefab);
            if (index==1) return Gear(harvest.m_HidePrefab);
            if (index==2) return Down(harvest.m_GutPrefab) ? null : Gear(harvest.m_GutPrefab);
            if (index==3) {
                if (Down(harvest.m_HidePrefab)) return Gear(harvest.m_HidePrefab);
                if (Down(harvest.m_GutPrefab)) return Gear(harvest.m_GutPrefab);
            }
            if (harvest.m_BonusItemsOnHarvestHide==null) return null;
            foreach(var bonus in harvest.m_BonusItemsOnHarvestHide) {
                if (bonus==null || !bonus.RuntimeKeyIsValid()) continue;
                var obj=bonus.GetOrLoadAsset();
                if (obj && (index==3 ? Down(obj) : obj.name.Contains("Claw",StringComparison.OrdinalIgnoreCase)))
                    return Gear(obj);
            }
            return null;
        }
        // Addressable prefabs need not have run GearItem's instance initialization.
        // Read their authored components without activating or modifying the asset.
        static readonly Dictionary<string,string> RawMeatKeys=new() {
            ["deer"]="GEAR_RawMeatDeer", ["wolf"]="GEAR_RawMeatWolf", ["bear"]="GEAR_RawMeatBear",
            ["moose"]="GEAR_RawMeatMoose", ["rabbit"]="GEAR_RawMeatRabbit",
            ["bird"]="GEAR_RawMeatPtarmigan", ["cougar"]="GEAR_RawMeatCougar"
        };
        static bool Positive(float value) => value>0 && float.IsFinite(value);
        static float MeatDensity(GearItem gear,FoodItem food,FoodWeight weight,out string basis)
        {
            basis="FoodWeight";
            if(weight && Positive(weight.m_CaloriesPerKG)) return weight.m_CaloriesPerKG;
            basis="total/WeightKG";
            var one=ItemWeight.FromKilograms(1);
            float kg=gear.WeightKG/one;
            if(!Positive(kg) && gear.m_GearItemData) {
                basis="total/baseWeight";
                kg=gear.m_GearItemData.m_BaseWeight/one;
            }
            return Positive(kg) ? food.m_CaloriesTotal/kg : 0;
        }

        static int meatLogsLeft=64;
        static void MeatLog(string message)
        {
            if(meatLogsLeft<=0) return;
            meatLogsLeft--;
            SkyCoop.Logger.Log(ConsoleColor.Gray,"Carcass meat "+message);
        }
        static GearItem ResolveMeat(Body b,int units,GameObject panel,BodyHarvest wildlife,BodyHarvest corpse,
            string key,out float density,out string error)
        {
            IEnumerable<(GameObject prefab,string source)> Candidates() {
                if(panel) yield return (panel,"panel.m_MeatPrefab");
                if(wildlife && wildlife.m_MeatPrefab) yield return (wildlife.m_MeatPrefab,"wildlife.m_MeatPrefab");
                if(corpse && corpse.m_MeatPrefab) yield return (corpse.m_MeatPrefab,"corpse.m_MeatPrefab");
                yield return (Asset(key),"species-key");
            }
            var seen=new HashSet<GameObject>();
            density=0;
            error="Не найдено сырое мясо для этой туши. Выберите другую часть.";
            foreach(var (prefab,source) in Candidates()) {
                if(prefab && !seen.Add(prefab)) continue;
                var gear=Gear(prefab);
                var food=prefab ? prefab.GetComponent<FoodItem>() : null;
                var weight=prefab ? prefab.GetComponent<FoodWeight>() : null;
                string basis="-", result;
                density=0;
                if(!gear) result="missing-gear";
                else if(!food) {
                    error="У предмета мяса нет данных о пище. Выберите другую часть.";
                    result="missing-food";
                } else if(!food.m_IsRawMeat || (prefab.name!=key && (source=="species-key" || RawMeatKeys.ContainsValue(prefab.name)))) {
                    error="Предмет не подходит для сырого мяса этой туши. Выберите другую часть.";
                    result="wrong-meat";
                } else {
                    density=MeatDensity(gear,food,weight,out basis);
                    error=Positive(density) ? null : "Не удалось определить калорийность мяса на килограмм. Выберите другую часть.";
                    result=error==null ? "ok" : "invalid-density";
                }
                MeatLog($"{result} body={b.Id} species={b.Prefab} units={units} source={source} key={key} prefab={(prefab?prefab.name:"-")} "+
                    $"foodCached={gear && gear.m_FoodItem} weightCached={gear && gear.m_FoodWeight} foodComponent={(bool)food} "+
                    $"weightComponent={(bool)weight} basis={basis} density={density}");
                if(error==null) return gear;
            }
            return null;
        }

        // The panel needs row prefabs even when the player only wants hide or guts.
        // Validate edible metadata only for meat actually requested at confirmation.
        internal static GearItem[] ResolveLoot(Body b,int[] take,out float density,out string error,
            bool forWork=false,GameObject panelMeat=null)
        {
            density=0;
            error=null;
            var group=Species.Group(b.Prefab);
            var wildlife=Asset(b.Prefab);
            var bh=wildlife ? wildlife.GetComponentInChildren<BodyHarvest>(true) : null;
            if (!bh && wildlife) {
                var ai=wildlife.GetComponent<BaseAi>();
                if (ai) bh=ai.m_BodyHarvest;
            }
            var corpse=Corpse(b,wildlife);
            var corpseHarvest=corpse ? corpse.GetComponentInChildren<BodyHarvest>(true) : null;
            var loot=new GearItem[Species.Slots];
            for(int i=0;i<loot.Length;i++) {
                if(take[i]==0) continue;
                if(i==0 && forWork) {
                    loot[i]=ResolveMeat(b,take[i],panelMeat,bh,corpseHarvest,RawMeatKeys[group],out density,out error);
                    if(!loot[i]) return null;
                    continue;
                }
                loot[i]=Part(bh,i);
                if (!loot[i] && corpseHarvest!=bh) loot[i]=Part(corpseHarvest,i);
                if (!loot[i]) {
                    string key=i switch {
                        0=>RawMeatKeys[group], 1=>group switch { "deer"=>"GEAR_LeatherHide","wolf"=>"GEAR_WolfPelt",
                            "rabbit"=>"GEAR_RabbitPelt","bear"=>"GEAR_BearHide","moose"=>"GEAR_MooseHide",_=>"GEAR_CougarHide" },
                        2=>"GEAR_Gut",3=>"GEAR_PtarmiganFeathers",_=>"GEAR_CougarClaw"
                    };
                    loot[i]=Gear(Asset(key));
                    if(!loot[i]) {
                        error=$"Не найден предмет {key}. Уберите эту часть из выбора.";
                        if(forWork) MeatLog($"missing-loot body={b.Id} species={b.Prefab} slot={i} key={key}");
                        return null;
                    }
                }
            }
            return loot;
        }
    }
}
