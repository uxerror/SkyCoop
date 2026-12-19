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
    record struct Vector3(float x,float y,float z)
    {
        public static Vector3 zero=>default;
        public static float Distance(Vector3 a,Vector3 b)=>MathF.Sqrt(
            MathF.Pow(a.x-b.x,2)+MathF.Pow(a.y-b.y,2)+MathF.Pow(a.z-b.z,2));
    }
    struct Quaternion {}
    record struct Ray(Vector3 origin,Vector3 direction);
    enum QueryTriggerInteraction { Ignore }
    static class Physics {
        public const int DefaultRaycastLayers=1;
        public static bool obstruction;
        public static bool Raycast(Ray r,float d,int mask,QueryTriggerInteraction q)=>obstruction;
    }
    class Component : Object { public Transform transform=new(); public T GetComponentInParent<T>() where T:class=>null; }
    class Transform : Object { public Vector3 position,forward; public Quaternion rotation=>default; }
    class Bounds { public bool IntersectRay(Ray r,out float hit) {hit=1;return r.direction.z>=0;} }
}
namespace HarmonyLib
{
    class HarmonyPatch : Attribute {
        public readonly Type Type; public readonly string Name;
        public HarmonyPatch(Type type,string name)=>(Type,Name)=(type,name);
    }
    class Harmony {
        public Harmony(string id) {}
        public void PatchAll(Assembly assembly) {
            foreach(var t in assembly.GetTypes()) {
                var patch=t.GetCustomAttribute<HarmonyPatch>();
                if(patch?.Type==typeof(SkyCoopClient.CanvasUI) && patch.Name=="ToggleChat")
                    SkyCoopClient.CanvasUI.prefix=t.GetMethod("Prefix",BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public)
                        .CreateDelegate<Func<bool>>();
            }
        }
    }
}
namespace Il2CppTLD.IntBackedUnit
{
    record struct ItemWeight(float Kg) {
        public static ItemWeight FromKilograms(float kg)=>new(kg);
        public static float operator /(ItemWeight a,ItemWeight b)=>a.Kg/b.Kg;
    }
}
namespace Il2Cpp
{
    enum PlayerControlMode { Normal, Locked, Inspect }
    class PlayerManager : Component {
        public enum InventoryInstantiateFlags { DoNotStack,EnableNotificationFlag }
        public PlayerControlMode mode;
        public int modeWrites;
        public bool inspecting, controller=true;
        public GearItem m_Gear=new(){name="GEAR_Stone"};
        public readonly List<GearItem> inventory=new();
        public PlayerControlMode GetControlMode()=>mode;
        public void SetControlMode(PlayerControlMode next) {modeWrites++; mode=next;}
        public bool IsInspectModeActive()=>inspecting;
        public bool IsCharacterControllerEnabled()=>controller;
        public GearItem InstantiateItemInPlayerInventory(GearItem p,int count,float condition,InventoryInstantiateFlags f) {
            if(!SkyCoopClient.GearsSync.s_NoSyncFlag) throw new Exception("synchronized local grant");
            var item=new GearItem {name=p.name}; inventory.Add(item); return item;
        }
    }
    class GearItem : Component {
        public bool worn,m_InPlayerInventory=true;
        public FoodItem m_FoodItem=new();
        public FoodWeight m_FoodWeight=new();
        public Tool m_BodyHarvestItem=new();
        public ItemWeight WeightKG;
        public bool IsWornOut()=>worn;
        public void Degrade(float n) {}
        public void DegradeOnUse() {}
    }
    class FoodItem : Component {public float m_CaloriesTotal,m_CaloriesRemaining;}
    class FoodWeight : Component {public float m_CaloriesPerKG=500;}
    class Tool : Component {public float m_HPDecreasePerHourUse=>0;}
    class Hunger {public float charged; public void RemoveReserveCalories(float n)=>charged+=n;}
    class Inventory : Component {public GearItem tool; public GearItem GetHighestConditionGearThatMatchesName(string n)=>tool;}
    class Condition : Component {public bool dead; public bool IsConsideredDead()=>dead;}
    static class InterfaceManager {
        public static bool immediate,cached;
        public static bool IsOverlayActiveImmediate()=>immediate;
        public static bool IsOverlayActiveCached()=>cached;
    }
    static class InputManager { public static Component m_CurrentContext=new(){name="HUD"}; }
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
    enum AiMode { Dead }
    class BaseAi : Component {
        public float m_CurrentHP; public Component m_Animator=>null; public Component m_NavMeshAgent=>null;
        public AiMode m_PreviousMode=>AiMode.Dead;
        public void EnterDead() {} public void ProcessDead() {} public void SpawnCarcassPickup() {} public void MaybeSpawnCarcassSiteIfFarEnough() {}
    }
    class WildlifeItemInteraction : Component {public void PerformInteraction() {}}
    class WildlifeItem : Component {public void PickupWildlifeItem() {} public void SpawnCarcass() {}}
    class BodyHarvest : Component {public void InteractWithBodyHarvest() {}}
}
namespace SkyCoop
{
    public class Comps {
        public class NetworkPlayer {public enum Actions {None,Harvesting}}
        internal class BaseAiHook : Component {public bool m_IsActor=>false; public string m_GUID=>"";}
    }
    static class ClientSend {public static void SendAnimalSync(params object[] args) {}}
    class Endpoint {public ConnectionState ConnectionState=ConnectionState.Connected;}
    class Client {
        public bool m_IsReady=true;
        public Endpoint m_HostEndPoint=new();
        public List<Message> sent=new();
        public void SendToHost(NetDataWriter w) {
            var r=new NetDataReader(w.CopyData());
            if(r.GetInt()!=Message.Request) throw new Exception("wrong request channel");
            sent.Add(Message.Read(r));
        }
    }
    static class ModMain {
        public static Client Client=new();
        public static bool IsMultiplayer()=>true;
        public static string GetCurrentSceneName()=>"Lake";
    }
}
namespace SkyCoopClient
{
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
    class BodyView {
        public Bounds Bounds=new();
        public static Vector3 Position(Body b)=>new(b.Pose[0],b.Pose[1],b.Pose[2]);
        public static BodyView Create(Body b)=>new();
        public void Dispose() {}
        public static Il2Cpp.GearItem[] ResolveLoot(Body b,int[] take)=>
            take.Select((n,i)=>n==0?null:new Il2Cpp.GearItem{name="resource"+i}).ToArray();
    }
}
