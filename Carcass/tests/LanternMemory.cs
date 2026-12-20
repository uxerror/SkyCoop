using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using LiteNetLib;
using LiteNetLib.Utils;
using SkyCoopServer;

public static class LanternMemory
{
    static List<NetPeer> connections;
    static readonly Queue<Action> queue=new();
    static readonly Dictionary<LiteNetPeer,Action<NetDataReader,DeliveryMethod>> routes=new(ReferenceEqualityComparer.Instance);

    public static void Peers(NetManager host,List<NetPeer> peers) { peers.Clear(); peers.AddRange(connections); }
    public static void Send(LiteNetPeer endpoint,NetDataWriter w,DeliveryMethod method)
    {
        var reader=new NetDataReader(w.CopyData());
        var receive=routes[endpoint];
        queue.Enqueue(()=>receive(reader,method));
    }
    internal static void Deliver()
    {
        if(queue.Count==0) throw new Exception("in-memory transport stalled");
        queue.Dequeue()();
    }
    internal static NetPeer Connect(List<NetPeer> peers,Server server,Action<NetDataReader,DeliveryMethod> receive,int id)
    {
        connections=peers;
        NetPeer Peer(int localId,int remoteId) {
            var p=(NetPeer)FormatterServices.GetUninitializedObject(typeof(NetPeer));
            var flags=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
            typeof(LiteNetPeer).GetField("Id",flags).SetValue(p,localId);
            typeof(LiteNetPeer).GetField("<RemoteId>k__BackingField",flags).SetValue(p,remoteId);
            typeof(LiteNetPeer).GetField("_connectionState",flags).SetValue(p,ConnectionState.Connected);
            return p;
        }
        var remote=Peer(id,0); var local=Peer(0,id);
        peers.Add(remote);
        routes[remote]=receive;
        routes[local]=(r,d)=>server.ExecutePacketEvent(r.GetInt(),remote,r);
        return local;
    }
}
