// Headless boundary for the native serializer and Unity scene. Packet bodies
// are rebound from the selected client DLL by GroundLampBinding.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using LiteNetLib.Utils;
using UnityEngine;
using Il2Cpp;
using Il2CppTLD.Gear;
using SkyCoopServer;
using static SkyCoopServer.DataStr;

namespace UnityEngine {
    public class Object {
        public string name {get;set;}
        static int nextId;
        readonly int instanceId=--nextId;
        public static implicit operator bool(Object obj)=>obj is not null && !obj.destroyed;
        public static bool operator ==(Object a,Object b) {
            if(a is null) return !b;
            if(b is null) return !a;
            return a.instanceId==b.instanceId;
        }
        public static bool operator !=(Object a,Object b)=>!(a==b);
        public override bool Equals(object obj)=>obj is Object other && this==other;
        public override int GetHashCode()=>instanceId;
        public bool destroyed;
        public int GetInstanceID()=>instanceId;
        public static void Destroy(Object obj) { obj.destroyed=true; }
    }
    public struct Vector3 { public float x,y,z; public Vector3(float x,float y,float z){this.x=x;this.y=y;this.z=z;} }
    public struct Quaternion { public float x,y,z,w; }
    public class Component:Object { public GameObject gameObject; public Transform transform=>gameObject.transform;
        public T GetComponent<T>() where T:Component=>gameObject.GetComponent<T>(); }
    public class Transform:Component {
        public Transform parent; public List<Transform> children=new(); public Vector3 localPosition;
        public void SetParent(Transform p,bool world) {parent=p;p.children.Add(this);}
        public Transform Find(string path)=>path.Split('/').Aggregate(this,(node,n)=>node?.children.Find(c=>c.gameObject.name==n));
        public Vector3 TransformPoint(Vector3 v)=>new(v.x+localPosition.x,v.y+localPosition.y,v.z+localPosition.z);
        public Vector3 position=>parent==null?localPosition:parent.TransformPoint(localPosition);
        public Vector3 InverseTransformPoint(Vector3 v)=>new(v.x-position.x,v.y-position.y,v.z-position.z);
    }
    public class GameObject:Object {
        public bool activeSelf=true; public Transform transform;
        List<Component> components=new();
        public GameObject(string n){name=n;transform=AddComponent<Transform>();}
        public bool activeInHierarchy=>!destroyed && activeSelf && (transform.parent==null || transform.parent.gameObject.activeInHierarchy);
        public void SetActive(bool value)=>activeSelf=value;
        public T AddComponent<T>() where T:Component,new(){var c=new T {gameObject=this,name=name};components.Add(c);return c;}
        public T GetComponent<T>() where T:Component=>components.OfType<T>().FirstOrDefault();
        public T[] GetComponentsInChildren<T>(bool inactive) where T:Component=>components.OfType<T>()
            .Concat(transform.children.SelectMany(c=>c.gameObject.GetComponentsInChildren<T>(inactive))).ToArray();
    }
    public static class Time {public static float realtimeSinceStartup;}
    public class Light:Component { public bool enabled; public LightType type; public LightRenderMode renderMode;
        public float range,intensity; public int cullingMask; public Color color; }
    public enum LightType {Spot,Point} public enum LightRenderMode {Auto,ForcePixel}
    public record struct Color(float r,float g,float b);
}
namespace Il2CppSystem {public class Object {}}
namespace Il2CppTLD.IntBackedUnit {
    public struct ItemLiquidVolume {public long m_Units; public ItemLiquidVolume(long units){m_Units=units;} }
}
namespace Il2CppTLD.Gear {
    using Il2CppTLD.IntBackedUnit;
    public class KeroseneLampItem:Component {
        public bool on,paused,m_TurningOff; public ItemLiquidVolume m_CurrentFuelLiters,rate;
        public bool badClock;
        public string Serialize()=>badClock ? "{}invalid" : Il2Cpp.Utils.SerializeObject(new KeroseneLampItemSaveDataProxy{
            m_OnProxy=on,m_CurrentFuelLitersProxy=m_CurrentFuelLiters,m_HoursPlayed=700});
        public int switches;
        public void TurnOn(bool silent){on=true;switches++;}
        public void TurnOff(bool audio){on=false;switches++;}
        public bool IsOn()=>on; public bool IsPaused()=>paused;
        public ItemLiquidVolume GetModifiedFuelBurnLitersPerHour()=>rate;
    }
    public class KeroseneLampItemSaveDataProxy:Il2CppSystem.Object {
        public ItemLiquidVolume m_CurrentFuelLitersProxy; public bool m_OnProxy; public float m_HoursPlayed;
    }
}
namespace Il2Cpp {
    using Il2CppTLD.Gear;
    public class GearItem:Component {
        public KeroseneLampItem m_KeroseneLampItem; public GearItemSaveDataProxy save;
        public GearItem Rewrap()=>(GearItem)MemberwiseClone();
        public static float nativeHours=700;
        public GearItemSaveDataProxy Serialize(bool omit) {if(omit)throw new Exception("incomplete proxy");return save;}
        public void Deserialize(GearItemSaveDataProxy proxy,bool original) {
            if(!original)throw new Exception("unexpected native pickup mode");
            save=proxy;
            var inner=Utils.DeserializeObject<KeroseneLampItemSaveDataProxy>(proxy.m_KeroseneLampItemSerialized);
            var elapsed=inner.m_OnProxy?Math.Max(0,nativeHours-inner.m_HoursPlayed):0;
            m_KeroseneLampItem.m_CurrentFuelLiters=new(Math.Max(0,inner.m_CurrentFuelLitersProxy.m_Units-(long)(elapsed*m_KeroseneLampItem.rate.m_Units)));
            m_KeroseneLampItem.on=inner.m_OnProxy && m_KeroseneLampItem.m_CurrentFuelLiters.m_Units>0;
        }
    }
    public class GearItemSaveDataProxy:Il2CppSystem.Object {public string m_KeroseneLampItemSerialized; public float m_CurrentHPProxy=43.25f; public string m_Other="opaque:42";}
    public static class Utils {
        static JsonSerializerOptions options=new(){IncludeFields=true};
        // The installed ItemLiquidVolumeConverter has native ReadJson/WriteJson
        // thunks. Exercise an integer converter independently of field serialization.
        sealed class UnitsConverter:System.Text.Json.Serialization.JsonConverter<Il2CppTLD.IntBackedUnit.ItemLiquidVolume> {
            public override Il2CppTLD.IntBackedUnit.ItemLiquidVolume Read(ref Utf8JsonReader r,Type t,JsonSerializerOptions o)=>new(r.GetInt64());
            public override void Write(Utf8JsonWriter w,Il2CppTLD.IntBackedUnit.ItemLiquidVolume v,JsonSerializerOptions o)=>w.WriteNumberValue(v.m_Units);
        }
        static JsonSerializerOptions converted=new(options){Converters={new UnitsConverter()}};
        public static bool scalarVolume;
        public static string SerializeObject(Il2CppSystem.Object o)=>JsonSerializer.Serialize(o,o.GetType(),scalarVolume?converted:options);
        public static T DeserializeObject<T>(string text)=>JsonSerializer.Deserialize<T>(text,scalarVolume?converted:options);
    }
    public static class GameManager {public static TimeOfDay GetTimeOfDayComponent()=>new(); public static UniStormWeatherSystem GetUniStorm()=>null;}
    public class UniStormWeatherSystem:Component { public void SetElapsedHours(float h){} public void SetNormalizedTime(float h){} }
    public class TimeOfDay {public static float hours=700; public float GetHoursPlayedNotPaused()=>hours;}
    public class PlayerManager:Component {public GearItem m_ItemInHands; public GameObject m_ObjectToPlace;}
}
namespace SkyCoop {
    public class Client { public bool m_IsReady=true; public float m_LastServerTime; public GameRules m_Rules=new(); }
    public static class ModMain {public static Client Client=new();public static bool IsMultiplayer()=>true;
        public static string room; public static string GetCurrentSceneName()=>room;}
    public static class Logger {public static void Log(ConsoleColor color,string s)=>Console.WriteLine(s);}
    public static class MenuHook {public static void RemovePleaseWait(){}}
    public static class Extensions {
        public static void Put(NetDataWriter w,Vector3 v){w.Put(v.x);w.Put(v.y);w.Put(v.z);}
        public static void Put(NetDataWriter w,Quaternion q){w.Put(q.x);w.Put(q.y);w.Put(q.z);w.Put(q.w);}
    }
    public static class ClientSend {
        public static Action<NetDataWriter> Sink;
        public static void SendToHost(NetDataWriter w)=>Sink(w);
        public static void SendGear(string name,Vector3 pos,Quaternion rot,string json,float hp,int style,string fire,int slot,string recipe,float volume,float cooking,string pot,float finish)=>throw new Exception();
    }
    public static class ClientHandle {
        public static void ClientSendGear(NetDataReader r)=>throw new Exception();
        public static void ClientPickUpGear(NetDataReader r)=>throw new Exception();
    }
}
namespace SkyCoopClient {
    public static class Minimalizer {public static bool s_LoadingFlag;}
    public static class FireHook {public static void FinishCookingAction(string a,string b){}}
    public static class GearsSync {
        public class GearPickedElement {
            public string m_GearName,m_JSON,m_CookingResult,m_GUID; public float m_Volume,m_TimeBeingCooked; public int m_Style;
            public GearPickedElement(string name,string json,bool around,bool loaded,float cooking,string recipe,float volume,int style,string guid){
                m_GearName=name;m_JSON=json;m_TimeBeingCooked=cooking;m_CookingResult=recipe;m_Volume=volume;m_Style=style;m_GUID=guid;
            }
        }
        public static Action<GearDataVisual> Visual;
        public static GearPickedElement picked;
        public static void HandleGearDropped(GearDataVisual data)=>Visual(data);
        public static void HandleGearPickUp(GearPickedElement data)=>picked=data;
        public static void PickUpFailed()=>picked=null;
    }
}
static class GroundBridge {
    public static void Pause(KeroseneLampItem lamp){}
    public static void Preview(GearItem gear){}
    public static void StartPreview(GearItem gear){}
    public static void Stowed(){}
    public static void SwitchOff(KeroseneLampItem lamp){}
    public static void Cancel(){}
    public static void CancelPrefix(){}
    public static void Exit(){}
    public static void Capture(GearItem gear){}
    public static void Deposit(GearItem gear,float hp,int style,string recipe,float volume,float cooking,float finish){}
    public static void Place(GearItem gear){}
    public static void Visual(GameObject root,GearDataVisual data){}
    public static void Factory(GameObject root,GearDataVisual data){}
    public static void TimePacket(NetDataReader r){}
    public static void Restore(SkyCoopClient.GearsSync.GearPickedElement data,GearItem gear,GearItemSaveDataProxy proxy){}
    public static void Remove(string guid){}
}

namespace Carcass.ClientSide { public static partial class Harvest {
    static partial void ResetGroundLamps();
    static partial void EnterGroundScene(string scene);
    public static void ResetScene()=>ResetGroundLamps();
    public static void EnterRoom(string scene)=>EnterGroundScene(scene);
} }
