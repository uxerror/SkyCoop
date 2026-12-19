using System;
using System.Collections.Generic;
using System.Linq;

namespace Carcass
{
    // One instance per client connection. Unity only receives validated, consumed grants.
    public sealed class ClientSession
    {
        public readonly Dictionary<string,Body> Bodies = new();
        readonly HashSet<string> removed = new();
        public readonly string Scene;
        public Message Pending { get; private set; }
        public string Prefab { get; private set; }
        public bool Finishing { get; private set; }
        public ClientSession(string scene) { Scene=scene; }
        public Message Start(Body body, int[] take)
        {
            if (Pending != null || !Bodies.TryGetValue(body.Id,out var b) || b != body || !Species.Fits(take,b.Left)) return null;
            Prefab=b.Prefab;
            return Pending=new Message { Op="start",Scene=Scene,Id=b.Id,Version=b.Version,
                Action=Guid.NewGuid(),Take=(int[])take.Clone() };
        }
        static Message Command(Message m,string op) => new Message { Op=op, Scene=m.Scene,Id=m.Id,
            Version=m.Version,Token=m.Token,Action=m.Action };
        public Message Finish()
        {
            if (Pending == null || Pending.Token == Guid.Empty || Finishing) return null;
            Finishing=true;
            return Command(Pending,"finish");
        }
        public Message Cancel()
        {
            var p=Pending;
            Pending=null;
            Finishing=false;
            return p != null && p.Token != Guid.Empty ? Command(p,"cancel") : null;
        }
        public void Receive(Message m, Action<Message> send, Action<string,int[]> reward)
        {
            if (m?.Scene != Scene) return;
            switch (m.Op) {
            case "reset":
                Cancel(); Bodies.Clear(); removed.Clear(); return;
            case "body":
                if (m.Body?.Valid()==true && !removed.Contains(m.Body.Id) && (!Bodies.TryGetValue(m.Body.Id,out var old) ||
                    (old.Prefab==m.Body.Prefab && old.Version < m.Body.Version))) Bodies[m.Body.Id]=m.Body;
                return;
            case "remove":
                if (m.Id != null) { removed.Add(m.Id); Bodies.Remove(m.Id); }
                if (m.Id == Pending?.Id) Cancel();
                return;
            }
            var p=Pending;
            if (p==null || p.Id!=m.Id || p.Action!=m.Action) {
                if (m.Op=="started" && m.Token!=Guid.Empty) send(Command(m,"cancel"));
                return;
            }
            if (m.Op=="denied") { Cancel(); return; }
            if (m.Op=="started" && p.Token==Guid.Empty && m.Token!=Guid.Empty &&
                m.Version==p.Version+1 && m.Seconds==Species.Seconds(p.Take)) {
                p.Token=m.Token; p.Version=m.Version; p.Seconds=m.Seconds;
            }
            if (m.Op=="grant" && Finishing && m.Token==p.Token && m.Version==p.Version &&
                m.Take!=null && p.Take.SequenceEqual(m.Take)) {
                Cancel();
                reward(Prefab,m.Take);
            }
        }
    }
}
