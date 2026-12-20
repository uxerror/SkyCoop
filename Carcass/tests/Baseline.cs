using System;
using System.Linq;
using System.Runtime.Serialization;
using System.Text.Json;
using LiteNetLib;
using SkyCoopServer;
using static SkyCoopServer.DataStr;

class Baseline
{
    internal static Server World(int slots = 3)
    {
        var s = (Server)FormatterServices.GetUninitializedObject(typeof(Server));
        s.m_Config = new ServerConfig { m_ExperienceMode = "Stalker", m_Seed = 17 };
        s.m_Rules = new GameRules();
        s.m_Instance = new NetManager(new EventBasedNetListener());
        s.m_ScenesData = new ScenesDataManager(s);
        s.m_PlayersData = new PlayersDataManager(s);
        s.m_PlayersData.InitilizePlayers(slots);
        var scene = new SceneData { m_SceneName = "Fixture" };
        s.m_ScenesData.m_LoadedScenes.Add("Fixture", scene);
        var spawner = new SpawnRegionInstance { m_Data = new SpawnRegionData { GUID = "region", ChanceActive=100 } };
        spawner.m_Data.AddDifficulty("Stalker", 1, 1, 7);
        scene.m_AnimalSpawners.Add("region", spawner);
        s.m_Rules.m_AnimalSpawns["Fixture"]=new SceneAnimalSpawns {
            SceneName="Fixture", Spawns=new(){spawner.m_Data}, RandomSpawnObjects=new()
        };
        return s;
    }

    internal static AnimalEntity Animal(SceneData scene, string prefab)
    {
        var animal = new AnimalEntity {
            m_GUID = Guid.NewGuid().ToString(), m_Prefab = prefab, m_SpawnerGUID = "region",
            m_Position = new System.Numerics.Vector3(1,2,3), m_Health = 10
        };
        scene.m_Animals.Add(animal.m_GUID, animal);
        return animal;
    }

    static int Main()
    {
        var server = World();
        var scene = server.m_ScenesData.GetSceneData("Fixture");
        var animal = Animal(scene, "WILDLIFE_Stag");
        animal.Damage(server, scene, 11);
        if (scene.m_Animals.Any() || scene.m_Gears.Any()) throw new Exception("unexpected death result");
        if (!JsonSerializer.Serialize(scene.Save()).Contains(animal.m_GUID)) {
            Console.WriteLine("RED: fatal damage removed stag, no persistent carcass in SceneData.Save");
            return 42;
        }
        Console.WriteLine("GREEN: fatal damage persisted carcass GUID without loose gear");
        return 0;
    }
}
