using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.Serialization;
using System.Text.Json;
using LiteNetLib;
using LiteNetLib.Utils;
using SkyCoopServer;
using static SkyCoopServer.DataStr;
using Kind = SkyCoopServer.Packet.Type;

class Persist36
{
    const string A = "Workshop", B = "Cabin", Drawer = "shared-drawer", Other = "lower-drawer";
    const int Seed = 36;
    static readonly Vector3 Position = new(-1.25f, 4.5f, 19.75f);
    static readonly Quaternion Rotation = new(.5f, -.5f, .5f, .5f);
    readonly Server server;
    readonly NetPeer peer;
    readonly Queue<NetDataReader> replies = new();
    readonly Dictionary<string, string> floorIds;
    readonly string root;
    string room;

    record Item(string Tag, string Gear, int Units, float HP, string Detail);
    static Item Gear(string tag) => new(tag, tag == "from drawer" ? "GEAR_Hatchet" : "GEAR_Cloth",
        tag.Length, tag.Length + .375f, "synthetic nested proxy: {\"wear\":[1,2],\"label\":\"é\"}");
    static string Proxy(Item item) => JsonSerializer.Serialize(item);
    static string Contents(params Item[] items) => JsonSerializer.Serialize(new { items });
    static void Check(bool valid, string message)
    {
        if (!valid) throw new InvalidDataException(message);
    }

    Persist36(string root, bool loadClock)
    {
        this.root = root;
        FilesManager.SetSavesFolder(root);
        // Server's constructor starts network services. Supply its offline dependencies
        // using the same unstarted-manager boundary as tests/Baseline.cs.
        server = (Server)FormatterServices.GetUninitializedObject(typeof(Server));
        server.m_Config = new ServerConfig { m_Seed = Seed, m_ExperienceMode = "Stalker", m_ServerName = "Fixture" };
        server.m_Instance = new NetManager(new EventBasedNetListener());
        server.m_Rules = new GameRules();
        server.m_ScenesData = new ScenesDataManager(server);
        server.m_PlayersData = new PlayersDataManager(server);
        server.m_PlayersData.InitilizePlayers(1);
        server.m_IsReady = true;
        if (loadClock) {
            var data = FilesManager.LoadServerFromFile(Seed);
            Check(data?.Timeline != null && data.ServerName == "Fixture", "missing server save");
            server.m_Timeline = new Timeline(server, data.Timeline);
        } else server.m_Timeline = new Timeline(server) { m_ElapsedInGameHours = 31.5f };
        Check(server.m_Timeline.m_ElapsedInGameHours == 31.5f, "timeline mismatch");
        var peers = new List<NetPeer>();
        LanternMemory.Connect(peers, server, (reader, delivery) => {
            Check(delivery == DeliveryMethod.ReliableOrdered, "unexpected delivery method");
            replies.Enqueue(reader);
        }, 0);
        peer = peers.Single();
        server.GetPlayerDataByNetPeer(peer).m_GamePlayState = PlayerData.GamePlayState.Alive;
        string ledger = Path.Combine(root, "fixture-ids.json");
        floorIds = File.Exists(ledger) ? JsonSerializer.Deserialize<Dictionary<string,string>>(File.ReadAllText(ledger)) : new();
    }

    void Enter(string scene)
    {
        room = scene;
        server.GetPlayerDataByNetPeer(peer).m_Scene = scene;
    }

    void Send(Kind type, Action<NetDataWriter> body)
    {
        var w = new NetDataWriter();
        w.Put((int)type);
        body(w);
        var r = new NetDataReader(w.CopyData());
        server.ExecutePacketEvent(r.GetInt(), peer, r);
        Check(r.AvailableBytes == 0, "handler left unread bytes: " + type);
    }

    void Reply(Kind type, Action<NetDataReader> read)
    {
        LanternMemory.Deliver();
        var r = replies.Dequeue();
        Check(r.GetInt() == (int)type, "expected reply " + type);
        read(r);
        Check(r.AvailableBytes == 0, "trailing reply bytes: " + type);
    }

    void Drop(Item item)
    {
        Send(Kind.ClientSendGear, w => {
            w.Put(item.Gear); w.Put(Position); w.Put(Rotation); w.Put(Proxy(item)); w.Put(.625f);
            w.Put(3); w.Put(""); w.Put(false); w.Put(false); w.Put(45.25f);
        });
        Reply(Kind.ClientSendGear, r => {
            var visual = r.GetGearVisual();
            Check(visual.m_GearName == item.Gear && Guid.TryParse(visual.m_GUID, out _), "drop visual");
            floorIds.Add(item.Tag, visual.m_GUID);
        });
    }

    Item Pick(string tag)
    {
        string id = floorIds[tag];
        Item grant = null;
        Send(Kind.ClientPickUpGear, w => w.Put(id));
        Reply(Kind.ClientPickUpGear, r => {
            Check(r.GetBool() && r.GetString() == Gear(tag).Gear, "pickup rejected");
            grant = JsonSerializer.Deserialize<Item>(r.GetString());
            Check(grant == Gear(tag) && !r.GetBool() && r.GetFloat() == 0 && r.GetString() == "" &&
                  r.GetFloat() == 0 && r.GetInt() == 3 && r.GetString() == id, "pickup grant changed");
        });
        Reply(Kind.ClientRemoveGear, r => Check(r.GetString() == id, "removed GUID"));
        return grant;
    }

    void Close(string drawer, params Item[] items)
    {
        int state = items.Length == 0 ? 2 : 1;
        Send(Kind.ClientContainerStateUpdated, w => { w.Put(drawer); w.Put(state); });
        Reply(Kind.ClientContainerStateUpdated, r => Check(r.GetString() == drawer && r.GetInt() == state, "drawer state"));
        string blob = CompressString(Contents(items));
        Send(Kind.ClientUpdateContainerData, w => { w.Put(drawer); w.Put(blob); });
        Reply(Kind.ServerContainerDataArrived, r => Check(r.GetBool(), "drawer ack"));
        Console.WriteLine($"ACK {room}/{drawer} state={state} items=[{string.Join(", ", items.Select(x => x.Tag))}]");
    }

    Item[] Open(string drawer, params string[] tags)
    {
        string blob = null;
        Send(Kind.ClientContainerOpen, w => w.Put(drawer));
        Reply(Kind.ClientContainerOpen, r => blob = r.GetString());
        string expected = Contents(tags.Select(Gear).ToArray());
        Check(blob == CompressString(expected), $"stored compressed payload differs in {room}/{drawer}");
        string json = DecompressString(blob);
        Check(json == expected, $"contents differ in {room}/{drawer}");
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.GetProperty("items").Deserialize<Item[]>();
    }

    void SeedWorld()
    {
        foreach (string scene in new[]{A, B}) server.m_ScenesData.LoadScene(scene);
        Enter(B);
        Drop(Gear("cabin floor"));
        Close(Drawer, Gear("cabin drawer"));
        Enter(A);
        Drop(Gear("retained floor"));
        Drop(Gear("to drawer"));
        Drop(Gear("picked away"));
        Close(Drawer, Gear("retained drawer"), Gear("withdrawn"));
        Close(Other, Gear("from drawer"));
        server.SaveToFile(); // The previous disk generation has different contents.
        var old = FilesManager.LoadSceneFromFile(A, server);
        Check(old.Gears.Count == 3 && old.Gears.Any(g => g.GUID == floorIds["picked away"]) &&
              old.Containers[Drawer] == CompressString(Contents(Gear("retained drawer"), Gear("withdrawn"))) &&
              old.ContainersStats[Other] == 1, "stale disk generation not established");
        Console.WriteLine("PRIOR DISK contains the subsequently picked-up floor item and old drawer contents");
        var moved = Pick("to drawer");
        Pick("picked away");
        Item withdrawn = Open(Other, "from drawer").Single();
        Close(Other);
        Drop(withdrawn);
        var kept = Open(Drawer, "retained drawer", "withdrawn").First();
        Check(floorIds.Values.Distinct().Count() == floorIds.Count, "server reused a floor GUID");
        File.WriteAllText(Path.Combine(root, "fixture-ids.json"), JsonSerializer.Serialize(floorIds));
        Close(Drawer, kept, moved);
        Stop(false); // Immediately after the content ack. No tick, sleep, or autosave.
    }

    void VerifyScene(string scene, string[] floors, params (string drawer, string[] tags)[] drawers)
    {
        Enter(scene);
        var data = server.m_ScenesData.GetSceneData(scene);
        Check(data.m_SceneName == scene && data.m_Gears.Count == floors.Length, "unexpected floor rows in " + scene);
        foreach (var tag in floors) {
            var id = floorIds[tag];
            var row = data.m_Gears[id];
            var v = row.m_Visual;
            Check(row.m_Data.m_GUID == id && v.m_GUID == id && v.m_GearName == Gear(tag).Gear &&
                  row.m_Data.m_DroppedByPlayer && row.m_Data.m_JSON == Proxy(Gear(tag)) &&
                  v.m_Position == Position && v.m_Rotation == Rotation && v.m_Style == 3 &&
                  v.m_ConditionNormalized == .625f && v.m_DroppedTime == 31.5f &&
                  v.m_FinishProcessTime == 45.25f, "floor properties differ: " + tag);
            Console.WriteLine($"FLOOR {scene} {id} {tag} properties OK");
        }
        Check(data.m_ContainerStats.Count == drawers.Length && data.m_Containers.Count == drawers.Length,
              "extra or missing drawer in " + scene);
        foreach (var (drawer, tags) in drawers) {
            Open(drawer, tags);
            Check(data.m_ContainerStats[drawer] == (tags.Length == 0 ? 2 : 1), "restored drawer state " + drawer);
            Console.WriteLine($"OPEN {scene}/{drawer} state={data.m_ContainerStats[drawer]} items=[{string.Join(", ", tags)}]");
        }
    }

    void Load(string scene)
    {
        string file = Path.Combine(FilesManager.s_SaveDirectory, Seed.ToString(), "Scenes", scene);
        Check(File.Exists(file) && !server.m_ScenesData.m_LoadedScenes.ContainsKey(scene), "expected a cold scene load");
        server.m_ScenesData.LoadScene(scene);
        Check(server.m_ScenesData.GetSceneData(scene)?.m_SceneName == scene, "restored scene name mismatch");
    }

    void Stop(bool menu)
    {
        Check(server.m_IsReady, "server already stopped");
        server.SaveToFile();
        server.DisconnectAllPlayers("Server shutdown", true);
        if (menu) server.Dispose();
        Check(!server.m_IsReady, "StopServer did not clear ready flag");
        Console.WriteLine($"STOP {(menu ? "shutdown menu" : "application quit")} returned, ready=false");
    }

    static void Main(string[] args)
    {
        string phase = args[0];
        Console.WriteLine($"phase={phase} pid={Environment.ProcessId} runtime={Environment.Version}");
        Server.OnLogEvent += e => {
            Console.WriteLine(e.m_Message);
            if (e.m_Message.Contains("Failed to save") || e.m_Message.Contains("Failed to load"))
                throw new IOException(e.m_Message);
        };
        var test = new Persist36(args[1], phase != "seed" && phase != "copy-in");
        if (phase == "seed") {
            test.SeedWorld();
        } else if (phase == "copy-in" || phase == "copy-reload") {
            test.Load(args[2]);
            var scene = test.server.m_ScenesData.GetSceneData(args[2]);
            Console.WriteLine($"loaded floor={scene.m_Gears.Count} containers={scene.m_Containers.Count} states={scene.m_ContainerStats.Count}");
            test.Stop(true);
        } else if (phase == "reload-1" || phase == "reload-2") {
            test.Load(A);
            test.Load(B);
            test.VerifyScene(A, new[]{"retained floor", "from drawer"},
                             (Drawer, new[]{"retained drawer", "to drawer"}), (Other, Array.Empty<string>()));
            string[] cabinFloor = phase == "reload-1" ? new[]{"cabin floor"} : new[]{"cabin floor", "last drop"};
            test.VerifyScene(B, cabinFloor, (Drawer, new[]{"cabin drawer"}));
            if (phase == "reload-1") test.Drop(Gear("last drop"));
            test.Stop(true);
            if (phase == "reload-1")
                File.WriteAllText(Path.Combine(test.root, "fixture-ids.json"), JsonSerializer.Serialize(test.floorIds));
        } else throw new ArgumentException("unknown phase " + phase);
    }
}
