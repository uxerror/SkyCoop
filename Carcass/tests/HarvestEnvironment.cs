using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Carcass;
using Il2CppTLD.IntBackedUnit;
using LiteNetLib;
using LiteNetLib.Utils;
using UnityEngine;

// Boundaries used by the real Harvest client in an offline process.
namespace UnityEngine
{
    static class Time { public static float realtimeSinceStartup; public static int frameCount; }
    public record struct Vector3(float x,float y,float z)
    {
        public static Vector3 zero=>default;
        public static Vector3 operator +(Vector3 a,Vector3 b)=>new(a.x+b.x,a.y+b.y,a.z+b.z);
        public static Vector3 operator -(Vector3 a,Vector3 b)=>new(a.x-b.x,a.y-b.y,a.z-b.z);
        public static float Dot(Vector3 a,Vector3 b)=>a.x*b.x+a.y*b.y+a.z*b.z;
        public static float Distance(Vector3 a,Vector3 b)=>MathF.Sqrt(
            MathF.Pow(a.x-b.x,2)+MathF.Pow(a.y-b.y,2)+MathF.Pow(a.z-b.z,2));
    }
    public struct Quaternion {
        public static Quaternion identity=>default;
        public Quaternion(float x,float y,float z,float w) {}
        public static Quaternion Euler(float x,float y,float z)=>default;
        public static Quaternion Inverse(Quaternion q)=>q;
        public static Quaternion operator *(Quaternion a,Quaternion b)=>default;
    }
    // Unity's Ray constructor normalizes nonzero directions.
    record struct Ray {
        public Vector3 origin,direction;
        public Ray(Vector3 origin,Vector3 direction) {
            this.origin=origin;
            float length=Vector3.Distance(direction,default);
            this.direction=length>0 ? new(direction.x/length,direction.y/length,direction.z/length) : default;
        }
    }
    enum QueryTriggerInteraction { Ignore }
    static class Physics {
        public const int DefaultRaycastLayers=1;
        public static bool obstruction;
        public static Component[] centerHits=Array.Empty<Component>();
        public static Func<Ray,float,RaycastHit[]> surfaces;
        public static bool Raycast(Ray r,float d,int mask,QueryTriggerInteraction q)=>
            obstruction || surfaces?.Invoke(r,d).Length>0;
        public static bool Raycast(Ray ray,out RaycastHit hit,float distance,int mask,QueryTriggerInteraction triggers) {
            hit=obstruction ? new RaycastHit{collider=wall} : (surfaces?.Invoke(ray,distance)??Array.Empty<RaycastHit>())
                .OrderBy(h=>Vector3.Distance(ray.origin,h.point)).FirstOrDefault();
            return hit.collider;
        }
        public static int RaycastNonAlloc(Ray ray,Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<RaycastHit> hits,
            float distance,int mask,QueryTriggerInteraction triggers) {
            if(obstruction) {hits[0]=new RaycastHit{collider=wall}; return 1;}
            int count=Math.Min(hits.Length,centerHits.Length);
            for(int i=0;i<count;i++) hits[i]=new RaycastHit{collider=centerHits[i]};
            if(surfaces!=null) foreach(var hit in surfaces(ray,distance)) {
                if(count==hits.Length) break;
                hits[count++]=hit;
            }
            return count;
        }
        static readonly Component wall=new GameObject("wall").AddComponent<BoxCollider>();
    }
    public class Component : Object {
        public Transform transform=new();
        public GameObject gameObject=new();
        public Component parentHook;
        public T GetComponent<T>() where T:Component=>gameObject.GetComponent<T>();
        public T TryCast<T>() where T:class=>this as T;
        public T GetComponentInParent<T>() where T:class {
            if(parentHook is T hook) return hook;
            for(var node=gameObject.transform;node!=null;node=node.parent)
                if(node.gameObject.components.Values.OfType<T>().FirstOrDefault() is T match) return match;
            return null;
        }
    }
    public class GameObject : Object {
        public GameObject(string key=""){name=key; transform.gameObject=this;}
        public Transform transform=new();
        public readonly Dictionary<Type,Component> components=new();
        public T GetComponent<T>() where T:Component => components.GetValueOrDefault(typeof(T)) as T;
        public T GetComponentInChildren<T>(bool inactive) where T:Component=>GetComponentsInChildren<T>(inactive).FirstOrDefault();
        public T[] GetComponentsInChildren<T>(bool inactive=false) where T:Component =>
            components.Values.OfType<T>().Concat(transform.children.SelectMany(c=>c.gameObject.GetComponentsInChildren<T>(inactive))).ToArray();
        public bool activeInHierarchy=>activeSelf;
        public bool activeSelf=true;
        public void SetActive(bool active)=>activeSelf=active;
        public T AddComponent<T>() where T:Component,new() {
            if(activeSelf && name.StartsWith("SkyCoop harvest selection ")) throw new Exception("component added to an active proxy");
            var component=new T{gameObject=this,transform=transform,name=name};
            components[typeof(T)]=component;
            return component;
        }
        public int layer;
    }
    public class Transform : Object {
        public Vector3 position,forward,localPosition,localScale,lossyScale;
        public Quaternion rotation,localRotation;
        public GameObject gameObject;
        public Transform parent;
        public List<Transform> children=new();
        public void SetParent(Transform p,bool world) {parent=p; p.children.Add(this);}
        public void SetPositionAndRotation(Vector3 p,Quaternion q) {(position,rotation)=(p,q);}
        public Vector3 InverseTransformPoint(Vector3 p)=>p;
    }
    public struct RaycastHit {public Component collider; public Vector3 point,normal;}
    struct Bounds {
        public Vector3 center,size;
        public Vector3 min=>new(center.x-size.x/2, center.y-size.y/2, center.z-size.z/2);
        public void Expand(float n) {size+=new Vector3(n,n,n);}
        public float SqrDistance(Vector3 p) {
            float dx=Math.Max(0,Math.Abs(p.x-center.x)-size.x/2);
            float dy=Math.Max(0,Math.Abs(p.y-center.y)-size.y/2);
            float dz=Math.Max(0,Math.Abs(p.z-center.z)-size.z/2);
            return dx*dx+dy*dy+dz*dz;
        }
        public void Encapsulate(Bounds b) {}
        public bool IntersectRay(Ray r,out float hit) {
            // Legacy control/settlement fixtures use a synthetic always-hit ray.
            if(r.direction==default) {hit=1;return true;}
            float near=0,far=float.PositiveInfinity;
            bool Axis(float origin,float direction,float center,float size) {
                if(direction==0) return Math.Abs(origin-center)<=size/2;
                var a=(center-size/2-origin)/direction;
                var b=(center+size/2-origin)/direction;
                near=Math.Max(near,Math.Min(a,b)); far=Math.Min(far,Math.Max(a,b));
                return near<=far;
            }
            bool intersects=Axis(r.origin.x,r.direction.x,center.x,size.x) &&
                Axis(r.origin.y,r.direction.y,center.y,size.y) && Axis(r.origin.z,r.direction.z,center.z,size.z);
            hit=near; return intersects;
        }
    }
}
namespace Il2CppTLD.Interactions
{
    class BaseInteraction : UnityEngine.Component {
        public UnityEngine.GameObject GetInteractiveObject()=>gameObject;
    }
    class SimpleInteraction : BaseInteraction {
        public Il2Cpp.LocalizedString m_DefaultHoverText;
        public string HoverText;
        public bool m_CanInteract;
        public int vanillaCalls;
        public bool PerformInteraction() {
            if(HarmonyLib.Harmony.Interact(this,out var result)) return result;
            vanillaCalls++; return false;
        }
    }
}
namespace HarmonyLib
{
    class HarmonyPatch : Attribute {
        public readonly Type Type; public readonly string Name;
        public HarmonyPatch(){}
        public HarmonyPatch(Type type,string name,params Type[] signature)=>(Type,Name)=(type,name);
    }
    class Harmony {
        public Harmony(string id) {}
        static readonly Dictionary<string,MethodInfo> panelPrefixes=new();
        public static bool Run(string method,object instance,params object[] args) {
            if(!panelPrefixes.TryGetValue(method,out var prefix)) return true;
            var inputs=prefix.GetParameters().Select(p=>p.Name=="__instance"?instance:args[int.Parse(p.Name.Substring(2))]).ToArray();
            return (bool)prefix.Invoke(null,inputs);
        }
        static MethodInfo interact;
        public static Action<Il2Cpp.Panel_Inventory> inventoryHarvest;
        public static bool Interact(Il2CppTLD.Interactions.SimpleInteraction target,out bool result) {
            result=false;
            if(interact==null) return false;
            object[] args={target,false};
            bool intercepted=!(bool)interact.Invoke(null,args);
            result=(bool)args[1];
            return intercepted;
        }
        public void PatchAll(Assembly assembly) {
            foreach(var t in assembly.GetTypes()) {
                var patch=t.GetCustomAttribute<HarmonyPatch>();
                if(patch==null) continue;
                var prefix=t.GetMethod("Prefix",BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public);
                if(patch.Type==typeof(Il2CppTLD.Interactions.SimpleInteraction)) interact=prefix;
                if(patch.Type==typeof(Il2Cpp.Panel_Inventory) && patch.Name=="OnHarvest")
                    inventoryHarvest=prefix.CreateDelegate<Action<Il2Cpp.Panel_Inventory>>();
                if(prefix!=null && (patch.Type==typeof(Il2Cpp.Panel_BodyHarvest) || patch.Type==typeof(Il2Cpp.WildlifeItem))) panelPrefixes[patch.Name]=prefix;
                if(patch.Type==null) {
                    var targets=(IEnumerable<MethodBase>)t.GetMethod("TargetMethods",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,null);
                    foreach(var method in targets) panelPrefixes[method.Name]=prefix;
                }
                if(patch?.Type==typeof(SkyCoopClient.CanvasUI) && patch.Name=="ToggleChat")
                    SkyCoopClient.CanvasUI.prefix=t.GetMethod("Prefix",BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public)
                        .CreateDelegate<Func<bool>>();
            }
        }
    }
}
namespace Il2CppTLD.IntBackedUnit
{
    public record struct ItemWeight(float Kg) {
        public static ItemWeight FromKilograms(float kg)=>new(kg);
        public static float operator /(ItemWeight a,ItemWeight b)=>a.Kg/b.Kg;
        public static ItemWeight operator *(ItemWeight a,int n)=>new(a.Kg*n);
    }
}
namespace Il2Cpp
{
    static class HUDMessage {
        internal static string Last;
        internal static int Count;
        public static void AddMessage(string message,bool highPriority,bool ignoreOverlayActive) { Last=message; Count++; }
    }
    enum PlayerControlMode { Normal, Locked, Inspect }
    class PlayerManager : Component {
        public enum InventoryInstantiateFlags { DoNotStack,EnableNotificationFlag }
        public PlayerControlMode mode;
        public int modeWrites;
        public bool allowInteraction=true;
        public Il2CppTLD.Interactions.SimpleInteraction ActiveInteraction;
        public bool aiming,zooming;
        public bool PlayerIsZooming()=>zooming;
        public bool IsStaminaAiming()=>aiming;
        public bool AllowInteractionWithObjects()=>allowInteraction;
        public bool IsHoldingWildlifeItem()=>m_ItemInHands && m_ItemInHands.m_WildlifeItem;
        public bool inspecting, controller=true;
        public GearItem m_ItemInHands;
        public GearItem m_Gear=new(){name="GEAR_Stone"};
        public readonly List<GearItem> inventory=new();
        public PlayerControlMode GetControlMode()=>mode;
        public void SetControlMode(PlayerControlMode next) {modeWrites++; mode=next;}
        public bool IsInspectModeActive()=>inspecting;
        public bool IsCharacterControllerEnabled()=>controller;
        public GearItem InstantiateItemInPlayerInventory(GearItem p,int count,float condition,InventoryInstantiateFlags f) {
            if(!SkyCoopClient.GearsSync.s_NoSyncFlag) throw new Exception("synchronized local grant");
            var item=new GameObject(p.name).AddComponent<GearItem>();
            if(p.GetComponent<BodyHarvest>()) {
                var target=item.gameObject.AddComponent<BodyHarvest>();
                target.enabled=false;
                item.m_BodyHarvest=uncachedInstance ? null : target;
            }
            var food=p.gameObject.GetComponent<FoodItem>();
            if(food) {
                var instance=item.gameObject.AddComponent<FoodItem>();
                instance.m_IsRawMeat=food.m_IsRawMeat;
                instance.m_CaloriesTotal=food.m_CaloriesTotal;
                item.m_FoodItem=p.m_FoodItem ? instance : null;
            }
            inventory.Add(item);
            return inventoryResult==null ? item : inventoryResult(item);
        }
        public bool uncachedInstance;
        public Func<GearItem,GearItem> inventoryResult;
    }
    public class GearItem : Component {
        public BodyHarvest m_BodyHarvest;
        public WildlifeItem m_WildlifeItem;
        public bool worn,m_InPlayerInventory=true;
        public FoodItem m_FoodItem=new();
        public FoodWeight m_FoodWeight=new();
        public Tool m_BodyHarvestItem=new();
        public ItemWeight WeightKG;
        public GearItemData m_GearItemData;
        public bool IsWornOut()=>worn;
        public int wear;
        public float m_CurrentHP=100;
        public bool ignoreWear,throwAfterWear;
        public void Degrade(float n) {
            wear++;
            if(!ignoreWear) m_CurrentHP=Math.Max(0,m_CurrentHP-n);
            if(throwAfterWear) throw new InvalidOperationException("injected wear failure");
        }
        public void DegradeOnUse()=>Degrade(1);
    }
    public class FoodItem : Component {public float m_CaloriesTotal,m_CaloriesRemaining; public bool m_IsRawMeat;}
    public class FoodWeight : Component {public float m_CaloriesPerKG=500;}
    public class Tool : Component {public float m_HPDecreasePerHourUse;}
    public class GearItemData : UnityEngine.Object {public ItemWeight m_BaseWeight; public LocalizedString m_LocalizedName;}
    class Hunger {public float charged; public void RemoveReserveCalories(float n)=>charged+=n;}
    class Inventory : Component {public GearItem tool; public GearItem GetHighestConditionGearThatMatchesName(string n)=>tool;}
    public class Condition : Component {public bool dead; public bool IsConsideredDead()=>dead;}
    class InterfaceManager {
        public static Panel_BodyHarvest bodyPanel=new();
        public static InterfaceManager instance=new();
        public Dictionary<Type,Panel_Base> m_PanelCache=new();
        public static InterfaceManager GetInstance()=>instance;
        public static T GetPanel<T>() where T:Panel_Base => bodyPanel as T;
        public static T LoadPanel<T>() where T:Panel_Base => bodyPanel as T;
        public static bool immediate,cached;
        public static bool IsOverlayActiveImmediate()=>immediate;
        public static bool IsOverlayActiveCached()=>cached;
    }
    static class InputManager {
        public enum InputAction { Interact }
        public static Component m_CurrentContext=new(){name="HUD"};
        public static InputSystemRewired m_InputSystem=new();
    }
    class InputSystemRewired {
        public bool GetButton(InputManager.InputAction action)=>Input.mouse;
        public bool GetButtonUnpressed(InputManager.InputAction action)=>Input.mouseUp;
    }
    static class uConsole {public static bool m_On;}
    static class GameManager {
        public static bool s_IsGameplaySuspended,m_IsPaused;
        public static PlayerManager player=new();
        public static Transform location=new();
        public static Component camera=new();
        public static Condition condition=new();
        public static Inventory bag=new();
        public static Hunger hunger=new();
        public static PlayerManager GetPlayerManagerComponent()=>player;
        public static Transform GetPlayerTransform()=>location;
        public static Component GetMainCamera()=>camera;
        public static Condition GetConditionComponent()=>condition;
        public static Inventory GetInventoryComponent()=>bag;
        public static Hunger GetHungerComponent()=>hunger;
    }
    // Targets of the separate wildlife Harmony patches in the compilation unit.
    public enum AiMode { Dead=2, Stunned=20 }
    public class BaseAi : Component {
        public GameObject m_CarcassPrefab;
        public BodyHarvest m_BodyHarvest;
        public Component Rabbit=new();
        public Vector3 m_StunPosition;
        public void ResetStunTimer() {}
        public void SetAiMode(AiMode mode) {}
        public float m_MaxHP=10;
        public float m_CurrentHP; public Component m_Animator=>null; public Component m_NavMeshAgent=>null;
        public AiMode m_PreviousMode=>AiMode.Dead;
        public void EnterDead() {} public void ProcessDead() {} public void SpawnCarcassPickup() {} public void MaybeSpawnCarcassSiteIfFarEnough() {}
    }
    class WildlifeItemInteraction : Component {public void PerformInteraction() {}}
    public class WildlifeItem : Component {
        public BaseAi m_BaseAi;
        public bool enabled,m_PickedUp;
        public static bool separateHand;
        public void PickupWildlifeItem() {
            m_PickedUp=true;
            var hand=separateHand ? new WildlifeItem{m_BaseAi=m_BaseAi,m_PickedUp=true} : this;
            GameManager.player.m_ItemInHands=new(){m_WildlifeItem=hand};
        }
        public bool IsActionAllowed()=>true;
        public void DoImmediateRelease(){}
        public void OnKilled() { if(HarmonyLib.Harmony.Run(nameof(OnKilled),this)) throw new Exception("unscoped native kill"); }
        public void OnReleased() {
            if(!HarmonyLib.Harmony.Run(nameof(OnReleased),this)) return;
            m_PickedUp=false; GameManager.player.m_ItemInHands=null;
        }
        public void SpawnCarcass() {}
    }
    class BodyHarvestManager { public static void AddBodyHarvest(BodyHarvest target){} }
    public class BodyHarvest : Behaviour {
        public static LocalizedString s_DefaultGutLabel=new();
        public GearItem m_GearItem;
        public bool m_HideIsAvailable,m_GutIsAvailable,m_HasInitialized,m_CanQuarter,m_AllowFreezing,m_AllowDecay,m_HaveBonusItemsBeenHarvested;
        public AssetReference[] m_BonusItemsOnHarvestHide;
        public float m_Condition;
        public ItemWeight m_HideWeightKgPerUnit,m_GutWeightKgPerUnit,m_MeatAvailableMax,m_MeatAvailableMin,m_MeatAvailableKG;
        public int m_HideAvailableUnits,m_GutAvailableUnits;
        public LocalizedString m_LocalizedDisplayName,m_MeatLabelOverride,m_HideLabelOverride,m_GutLabelOverride;
        public GameObject m_MeatPrefab,m_HidePrefab,m_GutPrefab;
        public void RefreshInternalReferences() {m_GearItem=GetComponent<GearItem>();}
        public void InitializeResourcesAndConditions() {m_HasInitialized=true;}
        public bool AreResourcesAvailable()=>m_GutAvailableUnits>0 || m_HideAvailableUnits>0 || m_MeatAvailableKG.Kg>0;
        public float GetCondition()=>m_Condition;
        public void InteractWithBodyHarvest() {}
        public void OnHarvestActionSuccess() {}
        public void MaybeSpawnOrRefreshCarcassSite() {}
        public void MaybeRestoreCarcassSite() {}
        public void MaybeSpawnCarcassSite(float hours) {}
        public void RefreshCarcassSite(float hours) {}
    }
}
namespace MelonLoader
{
    public class MelonBase {
        public sealed class UnregisterEvent {
            public Action handler;
            public void Subscribe(Action callback,int priority,bool once)=>handler=callback;
        }
        public UnregisterEvent OnUnregister=new();
    }
}
namespace Il2CppInterop.Runtime.InteropTypes.Arrays
{
    class Il2CppStructArray<T> {
        readonly T[] data;
        public Il2CppStructArray(int length) {data=new T[length];}
        public int Length=>data.Length;
        public T this[int index] {get=>data[index]; set=>data[index]=value;}
    }
}
namespace SkyCoop
{
    public class Comps {
        public class DroppedGearVisual : Component {}
        public class NetworkPlayer {public enum Actions {None,Harvesting}}
        public class BaseAiHook : Component {public bool m_IsActor; public string m_GUID="";}
    }
    static class ClientSend {public static void SendAnimalSync(params object[] args) {}}
    class Endpoint {public ConnectionState ConnectionState=ConnectionState.Connected;}
    class Client {
        public bool m_IsReady=true;
        public Endpoint m_HostEndPoint=new();
        public List<Message> sent=new();
        public Action<NetDataWriter> wire;
        public void SendToHost(NetDataWriter w) {
            var r=new NetDataReader(w.CopyData());
            if(r.GetInt()!=Message.Request) throw new Exception("wrong request channel");
            sent.Add(Message.Read(r));
            wire?.Invoke(w);
        }
    }
    class ModMain : MelonLoader.MelonBase {
        public static ModMain instance=new();
        public static Client Client=new();
        public static bool IsMultiplayer()=>true;
        public static string scene="Lake";
        public static string GetCurrentSceneName()=>scene;
    }
}
namespace SkyCoopClient
{
    static class AnimalsManager {
        public static UnityEngine.GameObject SpawnAnimal(string name,string id,string region,UnityEngine.Vector3 pos,
            UnityEngine.Quaternion rot,int state,int prev,bool actor) {
            var root=new UnityEngine.GameObject(name);
            var hook=new SkyCoop.Comps.BaseAiHook{gameObject=root};
            var ai=new Il2Cpp.BaseAi{gameObject=root,parentHook=hook};
            root.components[typeof(Il2Cpp.BaseAi)]=ai;
            root.components[typeof(Il2Cpp.WildlifeItem)]=new Il2Cpp.WildlifeItem{gameObject=root,m_BaseAi=ai,parentHook=hook};
            return root;
        }
        public static void HandleRemove(UnityEngine.GameObject root,string why)=>UnityEngine.Object.Destroy(root);
    }
    static class Minimalizer {public static bool s_LoadingFlag;}
    static class GearsSync {public static bool s_NoSyncFlag;}
    static class CanvasUI {
        public static Func<bool> prefix;
        public static bool m_ChatIsOpen;
        public static void ToggleChat() {if(prefix?.Invoke()!=false) m_ChatIsOpen=!m_ChatIsOpen;}
    }
}
namespace Carcass.ClientSide
{
    public static partial class Harvest {
        static void Install()=>Install(SkyCoop.ModMain.instance);
    }
}
