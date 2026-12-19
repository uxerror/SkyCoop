using System;
using System.Collections.Generic;
using System.Linq;
using Il2Cpp;
using SkyCoop;
using UnityEngine;
using Object=UnityEngine.Object;

namespace Carcass.ClientSide
{
    internal sealed class BodyView : IDisposable
    {
        public readonly GameObject Root;
        public Bounds Bounds;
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
            var corpse=Asset(key);
            if (corpse) return corpse;
            var ai=wildlife ? wildlife.GetComponent<BaseAi>() : null;
            return ai ? ai.m_CarcassPrefab : null;
        }
        // Copy only rendering geometry. No wildlife, harvest, pickup, save or AI component
        // ever awakes on the visual, including in the frame it is created.
        public static BodyView Create(Body b)
        {
            var view=new BodyView(b.Id);
            try {
                var wildlife=Asset(b.Prefab);
                var corpse=Corpse(b,wildlife);
                bool distinctCoat=b.Prefab.Contains("aurora",StringComparison.OrdinalIgnoreCase) ||
                    (Species.Group(b.Prefab)=="wolf" && b.Prefab!="WILDLIFE_Wolf");
                bool laidOver=distinctCoat && wildlife && view.CopyMeshes(wildlife);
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
                bounds.Expand(0.18f);
                view.Bounds=bounds;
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
            if (Root) Object.Destroy(Root);
            foreach(var mesh in owned) if(mesh) Object.Destroy(mesh);
        }

        static GearItem Gear(GameObject obj) => obj ? obj.GetComponent<GearItem>() : null;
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
        // Resolve DLC loot from the game's BodyHarvest references before trying standalone keys.
        internal static GearItem[] ResolveLoot(Body b,int[] take)
        {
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
            string suffix=group switch { "deer"=>"Deer","wolf"=>"Wolf","bear"=>"Bear","moose"=>"Moose",
                "rabbit"=>"Rabbit","bird"=>"Ptarmigan","cougar"=>"Cougar",_=>throw new ArgumentException() };
            for(int i=0;i<loot.Length;i++) {
                if(take[i]==0) continue;
                loot[i]=Part(bh,i);
                if (!loot[i] && corpseHarvest!=bh) loot[i]=Part(corpseHarvest,i);
                if (!loot[i]) {
                    string key=i switch {
                        0=>"GEAR_RawMeat"+suffix, 1=>group switch { "deer"=>"GEAR_LeatherHide","wolf"=>"GEAR_WolfPelt",
                            "rabbit"=>"GEAR_RabbitPelt","bear"=>"GEAR_BearHide","moose"=>"GEAR_MooseHide",_=>"GEAR_CougarHide" },
                        2=>"GEAR_Gut",3=>"GEAR_PtarmiganFeathers",_=>"GEAR_CougarClaw"
                    };
                    loot[i]=Gear(Asset(key));
                }
                if (!loot[i]) return null;
            }
            return loot;
        }
    }
}
