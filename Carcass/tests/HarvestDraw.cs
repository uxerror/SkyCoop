using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Carcass;
using UnityEngine;

// Keep legacy GUI boundary types for source-tree comparisons with pre-3.6 clients.
namespace UnityEngine
{
    struct Rect { public readonly float x,y,width,height; public Rect(float x,float y,float w,float h) =>
        (this.x,this.y,width,height)=(x,y,w,h); }
    static class Screen { public static int width=1280, height=720; }
    enum EventType { Layout, Repaint }
    class Event { public static Event current=new(); public EventType type=EventType.Repaint; }
    enum KeyCode { UpArrow,DownArrow,Home,End,LeftArrow,RightArrow,LeftShift,RightShift,G,Backspace,Escape,Return,KeypadEnter }
    static class Input
    {
        public static KeyCode? key;
        public static bool shift,mouse,mouseUp;
        public static bool GetMouseButton(int n)=>mouse;
        public static bool GetMouseButtonUp(int n)=>mouseUp;
        public static bool GetKeyDown(KeyCode k)=>k==key;
        public static bool GetKey(KeyCode k)=>k==key || (shift && k==KeyCode.LeftShift);
    }
    static class Mathf
    {
        public static float Min(float a,float b)=>Math.Min(a,b);
        public static float Max(float a,float b)=>Math.Max(a,b);
        public static int CeilToInt(float n)=>(int)Math.Ceiling(n);
    }
    struct Color32
    {
        public byte r,g,b,a;
        public Color32(byte r,byte g,byte b,byte a)=>(this.r,this.g,this.b,this.a)=(r,g,b,a);
    }
    record struct Color(int value) { public static Color white=>new(1); }
    record struct Matrix4x4(int value) { public static Matrix4x4 identity=>new(1); }
    enum TextureFormat { RGBA32 }
    enum FilterMode { Bilinear, Point }
    enum TextureWrapMode { Repeat, Clamp }
    enum ScaleMode { StretchToFill }
    public class Object
    {
        public string name;
        bool destroyed;
        public static implicit operator bool(Object o)=>o!=null && !o.destroyed;
        public int GetInstanceID()=>GetHashCode();
        public static void Destroy(Object o) {
            o.destroyed=true;
            if(o is GameObject go)
                foreach(var child in go.transform.children) Destroy(child.gameObject);
        }
        public static GameObject Instantiate(GameObject prefab,Transform parent,bool world) {
            var copy=new GameObject(prefab.name+"(Clone)");
            copy.transform.SetParent(parent,world);
            if(prefab.GetComponent<Il2Cpp.BodyHarvest>()) copy.AddComponent<Il2Cpp.BodyHarvest>();
            return copy;
        }
    }
    class Texture2D : Object
    {
        public int width,height;
        public Color32[] pixels;
        public FilterMode filterMode;
        public TextureWrapMode wrapMode;
        public static int created,uploads;
        public Texture2D(int w,int h,TextureFormat format,bool mipmaps) { created++; Reinitialize(w,h); }
        public bool Reinitialize(int w,int h) { width=w; height=h; return true; }
        public void SetPixels32(Color32[] p) { pixels=p; }
        public void Apply(bool mipmaps,bool discard) { uploads++; }
    }
    static class GUI
    {
        public static int boxes;
        public static Color color;
        public static Matrix4x4 matrix;
        public static bool enabled,failDraw;
        public static int depth=37;
        public static readonly List<Texture2D> images=new();
        public static void Box(Rect r,string s) { boxes++; } // background, no visible text
        public static void Label(Rect r,string s) { }        // missing font
        public static void DrawTexture(Rect r,Texture2D t,ScaleMode mode,bool alpha)
        {
            if(failDraw) throw new Exception("injected texture draw failure");
            if(!enabled || color!=Color.white || matrix!=Matrix4x4.identity) return;
            if(r.x<0 || r.y<0 || r.width<=0 || r.height<=0 || r.x+r.width>Screen.width || r.y+r.height>Screen.height)
                throw new Exception("texture outside viewport");
            if(t.filterMode!=FilterMode.Point || t.wrapMode!=TextureWrapMode.Clamp || t.pixels.Length!=t.width*t.height)
                throw new Exception("invalid pixel surface");
            images.Add(t);
        }
    }
}

namespace SkyCoop
{
    static class Logger
    {
        public static readonly List<string> messages=new();
        public static readonly List<string> errors=new();
        public static void Log(ConsoleColor color,string s) {
            messages.Add(s);
            if(color==ConsoleColor.Red) errors.Add(s);
        }
    }
}

namespace Carcass.ClientSide
{
    public static partial class Harvest
    {
        static void Check(bool ok,string message) { if(!ok) throw new Exception(message); }

        internal static int ClientMain(string[] args)
        {
            if(args.Contains("--meat")) return MeatTests(args[1]);
            if(args.Contains("--ground")) return GroundProbe();
            if(args.Contains("--native")) return NativeTests(args[1]);
            if(args.Contains("--input")) return InputTests();
            if(args.Contains("--aim36")) return Aim36Tests();
            return Native36Tests();
        }
    }
}
