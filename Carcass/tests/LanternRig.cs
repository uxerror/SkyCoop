// Managed test boundary for TLD interop. TransformPoint and its inverse use
// System.Numerics affine matrices, including scale at every ancestor.
using System;
using System.Collections.Generic;
using System.Linq;
using N = System.Numerics;
using UnityEngine;
using LiteNetLib.Utils;
using Carcass.ClientSide;

namespace UnityEngine
{
    public record struct Vector3(float x, float y, float z)
    {
        public override string ToString()=>$"({x}, {y}, {z})";
        public static implicit operator N.Vector3(Vector3 v) => new(v.x,v.y,v.z);
        public static implicit operator Vector3(N.Vector3 v) => new(v.X,v.Y,v.Z);
        public static Vector3 zero => default;
        public static Vector3 forward => N.Vector3.UnitZ;
        public static Vector3 up => N.Vector3.UnitY;
        public static Vector3 operator +(Vector3 a,Vector3 b) => (N.Vector3)a+(N.Vector3)b;
        public static Vector3 operator -(Vector3 a,Vector3 b) => (N.Vector3)a-(N.Vector3)b;
        public static Vector3 operator *(Vector3 v,float n) => (N.Vector3)v*n;
        public float sqrMagnitude => ((N.Vector3)this).LengthSquared();
        public Vector3 normalized => N.Vector3.Normalize(this);
        public static Vector3 Cross(Vector3 a,Vector3 b) => N.Vector3.Cross(a,b);
        public static Vector3 Scale(Vector3 a,Vector3 b) => (N.Vector3)a*(N.Vector3)b;
        public static Vector3 ProjectOnPlane(Vector3 v,Vector3 n) => v - n * (N.Vector3.Dot(v,n)/n.sqrMagnitude);
    }
    public record struct Quaternion(N.Quaternion value)
    {
        public static Vector3 operator *(Quaternion q,Vector3 v) => N.Vector3.Transform(v,q.value);
        public static Quaternion LookRotation(Vector3 f,Vector3 up)
        {
            N.Vector3 z = f.normalized, x = N.Vector3.Normalize(N.Vector3.Cross(up,z)), y = N.Vector3.Cross(z,x);
            return new(N.Quaternion.CreateFromRotationMatrix(new(x.X,x.Y,x.Z,0,y.X,y.Y,y.Z,0,z.X,z.Y,z.Z,0,0,0,0,1)));
        }
    }
    public struct Bounds
    {
        public Vector3 min,max;
        public Vector3 size => max-min;
        public Vector3 center => (max+min)*0.5f;
        public Bounds(Vector3 c,Vector3 s) { min=c-s*0.5f; max=c+s*0.5f; }
        public void Encapsulate(Vector3 p) { min=N.Vector3.Min(min,p); max=N.Vector3.Max(max,p); }
        public void Encapsulate(Bounds b) { Encapsulate(b.min); Encapsulate(b.max); }
    }
    public class Object
    {
        public string name;
        public int GetInstanceID() => GetHashCode();
        public static implicit operator bool(Object o) => o != null;
        public static void Destroy(Object o) { if(o is GameObject go) go.SetActive(false); }
    }
    public class Component : Object
    {
        public GameObject gameObject;
        public Transform transform => gameObject.transform;
        public T GetComponent<T>() where T:Component => gameObject.GetComponent<T>();
    }
    public static class Mathf { public static float Max(float a,float b)=>MathF.Max(a,b); }
    public record struct Matrix4x4(N.Matrix4x4 value) { public Vector3 MultiplyPoint3x4(Vector3 p)=>N.Vector3.Transform(p,value); }
    public class Transform : Object
    {
        public GameObject gameObject;
        public Transform parent;
        public List<Transform> children = new();
        public Vector3 localPosition,localScale = N.Vector3.One;
        public Quaternion localRotation = new(N.Quaternion.Identity);
        N.Matrix4x4 Matrix => N.Matrix4x4.CreateScale(localScale)*N.Matrix4x4.CreateFromQuaternion(localRotation.value)*
            N.Matrix4x4.CreateTranslation(localPosition)*(parent?.Matrix ?? N.Matrix4x4.Identity);
        public Matrix4x4 localToWorldMatrix=>new(Matrix);
        N.Matrix4x4 Inverse { get { if (!N.Matrix4x4.Invert(Matrix,out var m)) throw new Exception("singular transform"); return m; } }
        public Vector3 position => TransformPoint(Vector3.zero);
        public Vector3 forward => N.Vector3.Normalize(N.Vector3.TransformNormal(N.Vector3.UnitZ, Matrix));
        public Vector3 TransformPoint(Vector3 p) => N.Vector3.Transform(p,Matrix);
        public Vector3 InverseTransformPoint(Vector3 p) => N.Vector3.Transform(p,Inverse);
        public Vector3 InverseTransformVector(Vector3 v) => N.Vector3.TransformNormal(v,Inverse);
        public bool IsChildOf(Transform t) => this==t || parent?.IsChildOf(t)==true;
        public Transform Find(string path)
        {
            var node=this;
            foreach(var part in path.Split('/')) node=node?.children.FirstOrDefault(t=>t.name==part);
            return node;
        }
        public void SetParent(Transform p,bool world)
        {
            var matrix=Matrix;
            parent?.children.Remove(this); parent=p; parent.children.Add(this);
            if(world && N.Matrix4x4.Decompose(matrix*p.Inverse,out var scale,out var rot,out var pos)) {
                localScale=scale; localPosition=pos; localRotation=new(rot);
            }
        }
    }
    public class GameObject : Object
    {
        public Transform transform;
        public bool activeSelf=true;
        public bool activeInHierarchy => activeSelf && (transform.parent?.gameObject.activeInHierarchy ?? true);
        readonly List<Component> components=new();
        public GameObject(string n) { name=n; transform=new(){name=n,gameObject=this}; }
        public void SetActive(bool value) => activeSelf=value;
        public T AddComponent<T>() where T:Component,new() { var c=new T {gameObject=this,name=name}; components.Add(c); return c; }
        public T GetComponent<T>() where T:Component => components.OfType<T>().FirstOrDefault();
        public T[] GetComponentsInChildren<T>(bool inactive) where T:Component =>
            components.OfType<T>().Concat(transform.children.SelectMany(n=>n.gameObject.GetComponentsInChildren<T>(inactive))).ToArray();
        public T GetComponentInChildren<T>(bool inactive) where T:Component => GetComponentsInChildren<T>(inactive).FirstOrDefault();
    }
    public class Mesh : Object {
        public Bounds bounds;
        Vector3[] points;
        public Vector3[] vertices { get=>isReadable?points:throw new Exception("CPU-stripped mesh"); set=>points=value; }
        public int[] triangles;
        public int vertexCount=>points.Length;
        public bool isReadable=true;
        public void RecalculateNormals() {}
        public void RecalculateBounds() {
            bounds=new Bounds(vertices[0],Vector3.zero);
            foreach(var p in vertices) bounds.Encapsulate(p);
        }
    }
    public class MeshFilter : Component { public Mesh sharedMesh; }
    public class Material : Object {}
    public class MeshRenderer : Component {
        public bool enabled=true;
        public Material[] sharedMaterials=new[]{new Material()};
        public Material sharedMaterial { get=>sharedMaterials.FirstOrDefault(); set=>sharedMaterials=new[]{value}; }
    }
    public class LOD { public MeshRenderer[] renderers; }
    public class LODGroup : Component { public LOD[] levels; public LOD[] GetLODs()=>levels; }
    public class Light : Component {
        public bool enabled; public LightType type; public Color color; public float range,intensity;
        public LightRenderMode renderMode; public int cullingMask;
    }
    public enum LightType { Spot,Point }
    public enum LightRenderMode { Auto,ForcePixel }
    public record struct Color(float r,float g,float b);
    public enum HumanBodyBones { RightHand,RightMiddleProximal,RightMiddleDistal,RightRingProximal,RightIndexProximal }
    public class Animator : Component {
        public Transform hand;
        public Transform GetBoneTransform(HumanBodyBones b)=>b==HumanBodyBones.RightHand?hand:null;
    }
    public static class Time { public static float realtimeSinceStartup; }
}
namespace Il2CppTLD.Gear
{
    public class KeroseneLampItem : Component {
        public static bool m_InfiniteLampOn; public Light m_LightIndoorCore;
        public bool on,paused,m_TurningOff; public float fuel=1;
        public bool IsOn()=>on;
        public bool IsPaused()=>paused;
        public float GetPercentFuelRemaining()=>fuel;
    }
}
namespace Il2Cpp
{
    public class GearItem : Component {
        public Il2CppTLD.Gear.KeroseneLampItem m_KeroseneLampItem;
        public bool unequipping;
        public bool IsUnequipInProgress()=>unequipping;
    }
    public class Condition : Component { public bool dead; public bool IsConsideredDead()=>dead; }
    public static class GameManager { public static Condition condition=new(); public static Condition GetConditionComponent()=>condition; }
    public class KeroseneLampIntensity : Component { public GameObject m_LitGlass,m_Glass,m_FlameParticles,m_RadialGradient; }
}
namespace SkyCoopClient { public static class Minimalizer { public static bool s_LoadingFlag; } }
namespace SkyCoop
{
    static class Logger { public static void Log(ConsoleColor c,string msg)=>Console.WriteLine(msg); }
    public static class AssetManager {
        public static GameObject asset;
        public static int lookups;
        public static T GetAssetFromGame<T>(string name) where T:class { lookups++; return asset as T; }
    }
    public class Client { public int id; public bool m_IsReady=true; public int GetMyId()=>id; }
    public static class ModMain { public static Client Client=new(); }
    public static class ClientSend {
        public static Action<NetDataWriter> SendToHostAction;
        public static void SendToHost(NetDataWriter writer)=>SendToHostAction(writer);
        public static void SendHoldingGear(string gear,int variant)=>throw new NotSupportedException();
    }
    public static class ClientHandle {
        public static void ClientHoldingGear(NetDataReader reader)=>throw new NotSupportedException();
    }
    public static class PlayersManager {
        public class LocalPlayerData { public string m_GearName=""; public int m_GearVariant; }
        public static LocalPlayerData m_LocalPlayerData=new();
        public static List<Comps.NetworkPlayer> s_Players=new();
        public static Comps.NetworkPlayer GetPlayer(int id)=>s_Players.Single(p=>p.m_PlayerID==id);
        public static void Sample(string current,Il2Cpp.GearItem item)=>throw new NotSupportedException();
    }
    public static class Comps {
        public class NetworkPlayer : Component {
            public enum GearHandPose { Lantern=3 }
            public Animator m_Animator;
            public int m_PlayerID;
            public SkyCoopServer.DataStr.PlayerVisualData m_VisualData=new();
            public GameObject lamp;
            public bool failStow, failLampPose;
            public int registeredLampPoseCalls;
            public bool lanternHandPose;
            public static Transform GetBone(Animator a, HumanBodyBones b)=>a.GetBoneTransform(b);
            public static void AddVisualGear(string name,GameObject obj,GearHandPose pose,NetworkPlayer p) {
                if(p.lamp!=null) throw new Exception("duplicate visual"); p.lamp=obj;
            }
            public static Action<NetworkPlayer> AfterSetGear;
            public void SetGear(string name,int variant) {
                if(failStow && name=="") throw new Exception("fixture SetGear unavailable");
                m_VisualData.m_GearInHands=name; m_VisualData.m_GearVariant=variant;
                if(lamp!=null && name==LanternSender.Gear) {
                    registeredLampPoseCalls++;
                    if(failLampPose) throw new Exception("fixture lamp hand pose unavailable");
                }
                lanternHandPose=lamp!=null && name==LanternSender.Gear;
                lamp?.SetActive(name==LanternSender.Gear);
                AfterSetGear?.Invoke(this);
            }
        }
    }
}
namespace Carcass.ClientSide {
    public static partial class Harvest {
        static partial void ResetLanterns();
        public static void ResetForScene()=>ResetLanterns();
    }
}
