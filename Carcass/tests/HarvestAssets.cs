using System;
using System.Collections.Generic;
using Il2Cpp;
using UnityEngine;

// Unity asset boundary. Compile BodyView itself so lookup, row binding and reward
// validation all see the same prefab, including when probing an older source tree.
namespace UnityEngine
{
    public class Behaviour : Component { public bool enabled=true; }
    class Mesh : Object { public int vertexCount=3; }
    class Renderer : Behaviour { public Bounds bounds=new(); public object sharedMaterials; }
    class MeshRenderer : Renderer {
        public static Bounds fixtureBounds;
        public MeshRenderer() { bounds=fixtureBounds; }
    }
    class SkinnedMeshRenderer : Renderer { public Mesh sharedMesh=null; public void BakeMesh(Mesh mesh,bool scale) {} }
    class MeshFilter : Component { public Mesh sharedMesh; }
    class LOD { public Renderer[] renderers=Array.Empty<Renderer>(); }
    class LODGroup : Component { public LOD[] GetLODs()=>Array.Empty<LOD>(); }
    class Collider : Behaviour {}
    class BoxCollider : Collider {
        public Vector3 size;
        public Bounds bounds=>this ? new(){center=transform.position,size=size} :
            throw new InvalidOperationException("bounds of destroyed collider");
    }
}
namespace Il2Cpp
{
    class vp_Layer { public const int Gear=1; }
    public class LocalizedString { public string m_LocalizationID; }
    public class AssetReference {
        public GameObject asset;
        public bool RuntimeKeyIsValid()=>asset;
        public GameObject GetOrLoadAsset()=>asset;
    }
}
namespace SkyCoop
{
    static class AssetManager
    {
        static readonly Dictionary<string,GameObject> assets=new();
        public static GameObject RawDeer=>GetAssetFromGame<GameObject>("GEAR_RawMeatDeer");
        public static T GetAssetFromGame<T>(string key) where T:UnityEngine.Object {
            if(!assets.TryGetValue(key,out var obj)) {
                assets[key]=obj=new GameObject(key);
                if(key.StartsWith("GEAR_")) {
                    var gear=obj.AddComponent<GearItem>();
                    if(key.StartsWith("GEAR_RawMeat")) {
                        gear.m_FoodItem=obj.AddComponent<FoodItem>();
                        gear.m_FoodItem.m_IsRawMeat=true;
                        gear.m_FoodWeight=obj.AddComponent<FoodWeight>();
                    }
                    if(key=="GEAR_RabbitCarcass") gear.m_BodyHarvest=obj.AddComponent<BodyHarvest>();
                }
                if(key.StartsWith("CORPSE_") || key.StartsWith("WILDLIFE_")) {
                    obj.AddComponent<BodyHarvest>().m_CanQuarter=true;
                    if(key=="CORPSE_Deer") obj.GetComponent<BodyHarvest>().m_MeatPrefab=RawDeer;
                }
                obj.AddComponent<MeshRenderer>();
                obj.AddComponent<MeshFilter>().sharedMesh=new();
            }
            return obj as T;
        }
    }
}
