using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Carcass;
using UnityEngine;

// Compile the same Harvest.Draw as the client against a fontless, in-memory GUI.
// The same GUI surface is used by the Update/Receive integration fixtures.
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
        static List<string> errors=>SkyCoop.Logger.errors;

        // Independent 5x7 pixel samples. Search the submitted textures, including
        // bottom-up Unity pixel order, rather than asserting the formatted strings.
        static readonly Dictionary<char,string> samples=new() {
            ['З']="0E11010601110E", ['А']="0E11111F111111", ['Я']="0F11110F050911",
            ['Ц']="12121212121F01", ['М']="111B1515111111", ['С']="0E11101010110E",
            ['О']="0E11111111110E", ['Ш']="1515151515151F", ['К']="11121418141211",
            ['У']="1111110F01020C", ['Р']="1E11111E101010", ['И']="11111315191111",
            ['0']="0E11131519110E", ['1']="040C040404040E", [' ']="00000000000000",
            ['▶']="10181C1E1C1810", ['↑']="040E1504040404", ['↓']="04040404150E04",
            ['←']="0004081F080400", ['→']="0004021F020400", ['/']="01010204081010",
            ['S']="0F10100E01011E", ['H']="1111111F111111", ['I']="0E04040404040E",
            ['F']="1F10101E101010", ['T']="1F040404040404", ['E']="1F10101E10101F",
            ['R']="1E11111E141211", ['N']="11191915131311", ['D']="1E11111111111E",
            ['B']="1E11111E11111E", ['G']="0E11101711110E", ['A']="0E11111F111111",
            ['C']="0E11101010110E", ['K']="11121418141211", ['P']="1E11111E101010",
            ['O']="0E11111111110E", ['M']="111B1515111111", ['П']="1F111111111111",
            ['Н']="1111111F111111", ['Ж']="1515150E151515", ['Д']="060A0A0A0A1F11",
            ['Б']="1F10101E11111E", ['Ы']="1111111D15151D", ['Ч']="1111110F010101",
            ['Ё']="0A001F101E101F", ['В']="1E11111E11111E", ['Е']="1F10101E10101F",
            ['Л']="07090909090911", ['…']="00000000000015", [',']="00000000000408",
            ['2']="0E11010204081F", ['3']="1E01010E01011E", ['5']="1F10101E01011E"
        };
        static (int x,int y)? LocateInk(string text,int? atY=null)
        {
            var rows=text.Select(c=>Enumerable.Range(0,7).Select(y=>
                byte.Parse(samples[c].AsSpan(2*y,2),NumberStyles.HexNumber)).ToArray()).ToArray();
            foreach(var t in GUI.images) {
                bool Match(int x,int y) {
                    for(int i=0;i<rows.Length;i++) for(int dy=0;dy<7;dy++) for(int dx=0;dx<5;dx++) {
                        var p=t.pixels[(t.height-1-y-dy)*t.width+x+6*i+dx];
                        bool ink=(rows[i][dy] & (16>>dx))!=0;
                        if(p.a!=255 || (ink ? p.r<190 || p.g<160 : p.r>64 || p.g>64)) return false;
                    }
                    return true;
                }
                for(int y=atY??0;y<=(atY??(t.height-7)) && y<=t.height-7;y++) for(int x=0;x<=t.width-(6*text.Length-1);x++)
                    if(Match(x,y)) return (x,y);
            }
            return null;
        }
        static (int x,int y) FindInk(string text,int? atY=null) => LocateInk(text,atY) ??
            throw new Exception($"No visible '{text}' in Harvest.Draw ({GUI.boxes} boxes, {GUI.images.Count} textured draws)");
        static void Check(bool ok,string message) { if(!ok) throw new Exception(message); }
        static void Paint()
        {
            GUI.boxes=0;
            GUI.images.Clear();
            int before=errors.Count;
            Draw();
            if(!GUI.failDraw && errors.Count!=before) throw new Exception(errors.Last());
            Check(GUI.color==default && GUI.matrix==default && GUI.depth==37 && !GUI.enabled,"foreign GUI state changed");
        }
        static void Key(KeyCode key)
        {
            Tick(key);
            Paint();
        }
        internal static int ClientMain(string[] args)
        {
            if(args.Contains("--meat")) return MeatTests(args[1]);
            if(args.Contains("--ground")) return GroundProbe();
            if(args.Contains("--native")) return NativeTests(args[1]);
            if(args.Contains("--input")) return InputTests();
            Install();
            Fixture();
            OpenRabbit();
            Paint();
            FindInk("ЗАЯЦ");
            var meat=FindInk("МЯСО");
            var pelt=FindInk("ШКУРА");
            var guts=FindInk("КИШКИ");
            Check(meat.y<pelt.y && pelt.y<guts.y,"rabbit resource order");
            FindInk("▶",meat.y);
            foreach(var pos in new[]{meat,pelt,guts}) FindInk("0 ИЗ 1",pos.y);
            foreach(var s in new[]{"РУКАМИ","↑ ↓","← →","SHIFT","HOME / END","ВСЁ","ENTER","BACKSPACE"}) FindInk(s);
            var first=GUI.images.Single();
            int logged=SkyCoop.Logger.messages.Count;
            Paint();
            Check(Texture2D.uploads==1 && SkyCoop.Logger.messages.Count==logged,"unchanged repaint repeated upload or diagnostic");
            Key(KeyCode.UpArrow);   // wrap over the two unavailable slots
            FindInk("▶",guts.y);
            Key(KeyCode.DownArrow);
            FindInk("▶",meat.y);
            Key(KeyCode.RightArrow);
            FindInk("0,25 ИЗ 1",meat.y);
            Key(KeyCode.Home);
            Key(KeyCode.DownArrow);
            Key(KeyCode.End);
            FindInk("▶",pelt.y);
            FindInk("1 ИЗ 1",pelt.y);
            FindInk("НОЖ");

            Il2Cpp.GameManager.bag.tool=new();
            Tick(KeyCode.KeypadEnter);
            Paint(); FindInk("ЗАПРОС");
            var start=Sent.Single();
            var ack=Accept(start);
            Time.realtimeSinceStartup=due-2.1f;
            Paint(); FindInk("РАЗДЕЛКА…  3 С");
            Time.realtimeSinceStartup+=1;
            Paint(); FindInk("РАЗДЕЛКА…  2 С");
            Time.realtimeSinceStartup=due; Tick();
            Paint(); FindInk("ДОБЫЧИ");

            Deliver(new Message {Op="grant",Scene=start.Scene,Id=start.Id,Action=start.Action,
                Version=ack.Version,Token=ack.Token,Take=start.Take});
            Tick();
            Screen.width=360; Screen.height=240;
            Paint(); FindInk("G"); FindInk("ЗАЯЦ"); FindInk("ДОБЫЧ");
            var lastNotice=GUI.images.Last();
            Check(GUI.images.Count==2 && Texture2D.created==2,"card texture ownership");
            Time.realtimeSinceStartup=noticeEnd;
            Paint(); Check(GUI.images.Count==1,"expired notice");
            Event.current.type=EventType.Layout;
            Paint(); Check(GUI.images.Count==0,"layout pass drew a texture");
            Event.current.type=EventType.Repaint;
            GUI.failDraw=true;
            Paint(); Paint();
            Time.realtimeSinceStartup+=6;
            Paint();
            Check(errors.Count==1 && errors[0].ToString().Contains("injected texture draw failure"),"persistent failure diagnostic");
            GUI.failDraw=false;
            Time.realtimeSinceStartup+=6;
            Paint(); FindInk("ЗАЯЦ");
            ReleaseMenu();
            Check(!first && !lastNotice,"reset must destroy both textures");
            Console.WriteLine("GREEN fontless Harvest.Draw pixels: rabbit, zero quantities, key navigation, controls, countdown, prompt and notice");
            Console.WriteLine("GREEN repaint cache, bounded textures, GUI state restoration, error reporting and recovery");
            return 0;
        }
    }
}
