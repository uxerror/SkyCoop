using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using LiteNetLib;
using LiteNetLib.Utils;
using SkyCoopServer;
using static SkyCoopServer.DataStr;

[assembly: InternalsVisibleTo("Regression")]
namespace Carcass.ServerSide
{
    internal class Transport
    {
        internal virtual long Now => Environment.TickCount64;
        internal virtual List<NetPeer> Peers(Server s)
        {
            var peers = new List<NetPeer>();
            s.m_Instance.GetConnectedPeers(peers);
            return peers;
        }
        internal virtual bool Connected(Server s, NetPeer p) => p.ConnectionState==ConnectionState.Connected && s.GetClient(p.Id)==p;
        internal virtual void Send(NetPeer peer, Message message) =>
            peer.Send(message.Packet(Message.Response), DeliveryMethod.ReliableOrdered);
        internal virtual void RemoveLive(NetPeer peer, string id) => ServerSend.SendAnimalRemoved(peer, id);
    }
    public static partial class Rules
    {
        sealed class Lease
        {
            public NetPeer Peer;
            public SceneData Scene;
            public Body Body;
            public Guid Action, Token;
            public int[] Take;
            public long Due;
        }
        sealed class Session
        {
            public Dictionary<string,Stun> Rabbits=new();
            public Transport Net = new();
            public Dictionary<int,Lease> Jobs = new();
        }
        static readonly object Gate = new();
        static readonly ConditionalWeakTable<Server,Session> Sessions = new();
        static readonly ConditionalWeakTable<SceneData,Dictionary<string,Body>> Bodies = new();
        internal static void SetTransport(Server s, Transport net) => Sessions.GetOrCreateValue(s).Net = net;
        static Dictionary<string,Body> Table(SceneData scene) => Bodies.GetOrCreateValue(scene);
        static bool Current(Server s, SceneData sc) => sc != null && !string.IsNullOrEmpty(sc.m_SceneName) &&
            s.m_ScenesData.m_LoadedScenes.TryGetValue(sc.m_SceneName,out var current) && current == sc;

        public static void Death(AnimalEntity a, Server s, SceneData sc)
        {
            lock (Gate) {
                if (SuspendedRabbit(a) || !Current(s,sc) || a.m_GUID == null || !sc.m_Animals.TryGetValue(a.m_GUID,out var live) ||
                    live != a || !(a.m_Health <= 0)) return;
                sc.m_Animals.Remove(a.m_GUID);
                if (!a.m_Summoned && a.m_SpawnerGUID != null && sc.m_AnimalSpawners.TryGetValue(a.m_SpawnerGUID,out var sp))
                    sp.OnAnimalDied(s.m_Timeline?.m_ElapsedInGameHours ?? 0,s.m_Config.m_ExperienceMode);
                var p = a.m_Position;
                var r = Quaternion.Normalize(a.m_Rotation);
                var prefab = a.GetPrefabName(s.m_Weather?.IsAurora() ?? false);
                var body = new Body {
                    Id=a.m_GUID, Prefab=prefab, Version=1, Left=Species.Stock(prefab),
                    Pose=new[]{p.X,p.Y,p.Z,r.X,r.Y,r.Z,r.W}
                };
                bool added = !a.m_Summoned && float.IsFinite(a.m_Health) && body.Valid() &&
                    Species.Group(a.m_Prefab) == Species.Group(prefab) && Table(sc).TryAdd(body.Id,body);
                var net = Sessions.GetOrCreateValue(s).Net;
                foreach (var peer in net.Peers(s)) {
                    if (s.GetPlayerDataByNetPeer(peer)?.m_Scene != sc.m_SceneName) continue;
                    net.RemoveLive(peer,a.m_GUID);
                    if (added) net.Send(peer, State(sc,body));
                }
            }
        }
        static Message State(SceneData sc, Body b) => new Message { Op="body",Scene=sc.m_SceneName,Body=b };
        public static string Save(SceneData sc)
        {
            lock (Gate) return JsonSerializer.Serialize(Table(sc).Values);
        }
        public static void Load(SceneData sc, string json)
        {
            lock (Gate) {
                var store = Table(sc);
                store.Clear();
                if (string.IsNullOrEmpty(json)) return;
                try {
                    var rows = JsonSerializer.Deserialize<List<Body>>(json);
                    if (rows == null || rows.Any(b=>b == null || !b.Valid() || sc.m_Animals.ContainsKey(b.Id)) ||
                        rows.Select(b=>b.Id).Distinct().Count()!=rows.Count) {
                        Logger.Log("Invalid carcass data in " + sc.m_SceneName);
                        return;
                    }
                    foreach (var body in rows) store.Add(body.Id,body);
                } catch (JsonException) { Logger.Log("Invalid carcass JSON in " + sc.m_SceneName); }
            }
        }
        public static void Replay(ScenesDataManager manager, string name, NetPeer peer)
        {
            var s = manager.m_ServerInstance;
            lock (Gate) {
                if (peer == null || s.GetPlayerDataByNetPeer(peer)?.m_Scene != name ||
                    !manager.m_LoadedScenes.TryGetValue(name,out var sc)) return;
                var net = Sessions.GetOrCreateValue(s).Net;
                net.Send(peer,new Message { Op="reset",Scene=name });
                foreach (var b in Table(sc).Values) net.Send(peer,State(sc,b));
                foreach(var stun in Sessions.GetOrCreateValue(s).Rabbits.Values)
                    if(stun.Scene==sc && stun.Holder==null) net.Send(peer,stun.Show);
            }
        }
        static bool Allowed(Server s, NetPeer peer, SceneData sc, Body b,float reach=3f)
        {
            var p = s.GetPlayerDataByNetPeer(peer);
            if (!Sessions.GetOrCreateValue(s).Net.Connected(s,peer) || p == null || p.m_PlayerID != peer.Id || p.m_Scene != sc.m_SceneName ||
                p.m_GamePlayState != PlayerData.GamePlayState.Alive || p.m_VisualData == null ||
                p.m_IsWorking || p.m_VisualData.m_LastAction is 4 or 5 or 6 or 7 ||
                p.m_VisualData.m_InVehicle || !string.IsNullOrEmpty(p.m_CarSeat) ||
                !string.IsNullOrEmpty(p.m_InteractionGUID) || !Current(s,sc)) return false;
            return Vector3.DistanceSquared(p.m_Position,new Vector3(b.Pose[0],b.Pose[1],b.Pose[2])) <= reach*reach;
        }
        public static void Leave(Server server, int player)
        {
            lock (Gate) {
                if (server != null && Sessions.TryGetValue(server,out var session)) {
                    session.Jobs.Remove(player);
                    foreach(var stun in session.Rabbits.Values.Where(x=>x.Holder?.Id==player).ToArray())
                        EndStun(server,session,stun);
                }
            }
        }
        static void Sweep(Server s, Session session)
        {
            SweepRabbits(s,session);
            if (session.Jobs.Count == 0) return;
            foreach (var job in session.Jobs.Values.ToArray())
                if (session.Net.Now > job.Due + 15000 || !Allowed(s,job.Peer,job.Scene,job.Body) ||
                    !Table(job.Scene).TryGetValue(job.Body.Id,out var b) || b != job.Body)
                    session.Jobs.Remove(job.Peer.Id);
        }
        public static void Tick(Server s)
        {
            lock (Gate) if (Sessions.TryGetValue(s,out var session)) Sweep(s,session);
        }
        // A client may save its inventory before the next stock server autosave. Publish
        // the debited scene in the normal Reborn save format before emitting the grant.
        static bool Checkpoint(Server s, SceneData sc)
        {
            string temporary=null;
            try {
                var name=sc.m_SceneName;
                if (name=="." || name==".." || name.IndexOfAny(new[]{'/', (char)92, ':'})>=0 ||
                    string.IsNullOrEmpty(FilesManager.s_SaveDirectory)) return false;
                string dir=Path.Combine(FilesManager.s_SaveDirectory,s.m_Config.m_Seed.ToString(),"Scenes");
                Directory.CreateDirectory(dir);
                temporary=Path.Combine(dir,"."+Guid.NewGuid().ToString("N")+".tmp");
                using(var file=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
                    JsonSerializer.Serialize(file,sc.Save());
                    file.Flush(true);
                }
                File.Move(temporary,Path.Combine(dir,name),true);
                temporary=null;
                return true;
            } catch(Exception e) {
                Logger.Log("Carcass checkpoint failed: "+e.Message);
                return false;
            } finally {
                if(temporary!=null) {
                    try { File.Delete(temporary); } catch(IOException) {} catch(UnauthorizedAccessException) {}
                }
            }
        }
        public static bool Receive(Server s, int type, NetPeer peer, NetDataReader reader)
        {
            if (type != Message.Request) return false;
            var req = Message.Read(reader);
            if (peer == null || req?.Scene == null || !Guid.TryParseExact(req.Id,"D",out _) ||
                req.Body!=null || req.Seconds!=0 || req.Action == Guid.Empty || req.Version < 1) return true;
            lock (Gate) {
                var session = Sessions.GetOrCreateValue(s);
                Sweep(s,session);
                if(RabbitRequest(s,session,peer,req)) return true;
                if(req.Op is not ("start" or "finish" or "cancel")) return true;
                var player = s.GetPlayerDataByNetPeer(peer);
                var reply = new Message { Op="denied",Scene=req.Scene,Id=req.Id,Action=req.Action };
                if (player?.m_Scene == req.Scene && s.m_ScenesData.m_LoadedScenes.TryGetValue(req.Scene,out var sc) &&
                    Table(sc).TryGetValue(req.Id,out var b) && Allowed(s,peer,sc,b) && b.Version == req.Version) {
                    session.Jobs.TryGetValue(peer.Id,out var job);
                    if (req.Op == "start" && job == null && !session.Rabbits.Values.Any(x=>x.Holder==peer) && b.Version<int.MaxValue-5 && req.Token == Guid.Empty && Species.Fits(req.Take,b.Left) &&
                        !session.Jobs.Values.Any(j=>j.Body == b)) {
                        b.Version++;
                        var seconds = Species.Seconds(req.Take);
                        job = new Lease { Peer=peer,Scene=sc,Body=b,Action=req.Action,Token=Guid.NewGuid(),
                            Take=req.Take,Due=session.Net.Now + seconds*1000L };
                        session.Jobs.Add(peer.Id,job);
                        reply.Op="started";
                        reply.Seconds=seconds;
                        reply.Token=job.Token;
                        reply.Version=b.Version;
                        Broadcast(s,session,sc,State(sc,b));
                    } else if (job != null && job.Peer == peer && job.Scene == sc && job.Body == b &&
                        job.Token == req.Token && job.Action == req.Action && req.Take == null) {
                        if (req.Op == "cancel") session.Jobs.Remove(peer.Id);
                        if (req.Op == "finish" && session.Net.Now >= job.Due && Species.Fits(job.Take,b.Left)) {
                            session.Jobs.Remove(peer.Id);
                            for (int i=0;i<Species.Slots;i++) b.Left[i] -= job.Take[i];
                            b.Version++;
                            var update = State(sc,b);
                            if (!b.Left.Any(n=>n>0)) {
                                Table(sc).Remove(b.Id);
                                update = new Message { Op="remove", Scene=req.Scene, Id=b.Id };
                            }
                            if (!Checkpoint(s,sc)) {
                                for (int i=0;i<Species.Slots;i++) b.Left[i]+=job.Take[i];
                                b.Version--;
                                Table(sc)[b.Id]=b;
                                session.Net.Send(peer,reply);
                                return true;
                            }
                            reply.Op="grant";
                            reply.Token=job.Token;
                            reply.Version=req.Version;
                            reply.Take=job.Take;
                            session.Net.Send(peer,reply);
                            Broadcast(s,session,sc,update);
                            return true;
                        }
                    }
                }
                session.Net.Send(peer,reply);
            }
            return true;
        }
        static void Broadcast(Server s, Session session, SceneData sc, Message message)
        {
            foreach (var peer in session.Net.Peers(s))
                if (s.GetPlayerDataByNetPeer(peer)?.m_Scene == sc.m_SceneName) session.Net.Send(peer,message);
        }
    }
}
