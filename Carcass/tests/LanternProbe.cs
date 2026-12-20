using System;
using System.Linq;
using System.IO;
using LiteNetLib;
using Mono.Cecil;
using Mono.Cecil.Cil;
using SkyCoopServer;
using static SkyCoopServer.DataStr;

class LanternProbe
{
    const string Lamp = "GEAR_KeroseneLampB";
    static int failures;
    static void Check(bool success, string scenario)
    {
        if (!success) failures++;
        Console.WriteLine((success ? "GREEN " : "RED ") + scenario);
    }
    static MethodDefinition Method(ModuleDefinition m, string type, string name, int count = -1) =>
        m.GetTypes().Single(t => t.Name == type).Methods.Single(d => d.Name == name && (count < 0 || count == d.Parameters.Count));
    static bool Calls(MethodDefinition d, string name) =>
        d.Body.Instructions.Any(i => i.Operand is MethodReference r && r.Name == name);

    static int Main(string[] args)
    {
        using var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(Path.GetDirectoryName(args[0]));
        foreach (var sub in new[]{"Mods","UserLibs","MelonLoader/net6","MelonLoader/Il2CppAssemblies"})
            resolver.AddSearchDirectory(Path.Combine(Environment.GetEnvironmentVariable("TLD_DIR"),sub));
        resolver.AddSearchDirectory(Environment.GetEnvironmentVariable("NET6_REF"));
        var reader = new ReaderParameters{AssemblyResolver=resolver};
        using var client = ModuleDefinition.ReadModule(args[0],reader);
        var local = Method(client, "PlayersManager", "UpdateLocalPlayer");
        var gate = local.Body.Instructions.Single(i => i.OpCode == OpCodes.Ldfld && i.Operand is FieldReference f && f.Name == "m_GearName");
        // The shipping conditional compares two names and branches past the only send.
        // On -> off while still held takes the false branch ("GEAR_KeroseneLampB" twice).
        var compare = gate.Next.Next;
        bool nameOnly = compare.Operand is MethodReference eq && eq.FullName == "System.Boolean System.String::op_Inequality(System.String,System.String)"
            && compare.Next.Next.Next.Operand is Instruction skip && skip.Offset > local.Body.Instructions.Single(i =>
                i.Operand is MethodReference r && r.Name == "SendHoldingGear").Offset;
        Check(!nameOnly, "held lamp toggle reaches the sender (stock same-name branch skips SendHoldingGear)");
        var equip = Method(client, "NetworkPlayer", "LoadEquipment");
        var create = equip.Body.Instructions.Single(i => Equals(i.Operand, Lamp)).Next.Next.Next;
        var defaults = Method(client, "NetworkPlayer", "AddPlaceholderHoldingGear", 4);
        var attach = Method(client, "NetworkPlayer", "AddPlaceholderHoldingGear", 6);
        bool wristPivot = create.Operand is MethodReference f && f.Name == defaults.Name && Calls(defaults, "get_zero")
            && Calls(attach, "CreateBogusGear") && Calls(attach, "set_localPosition") && !Calls(Method(client,"NetworkPlayer","LateUpdate"),"PoseLantern");
        Check(!wristPivot, "handle follows the animated grip (stock puts model origin on wrist with zero rotation)");
        using var view = ModuleDefinition.ReadModule(args[1],reader);
        Check(view.GetTypes().SelectMany(t => t.Methods).Where(d => d.HasBody).SelectMany(d => d.Body.Instructions)
            .Any(i => i.Operand is GenericInstanceMethod g && g.Name == "AddComponent" && g.GenericArguments.Any(a => a.FullName == "UnityEngine.Light")),
            "remote visual supplies a world light");

        using var host = ModuleDefinition.ReadModule(Path.Combine(Path.GetDirectoryName(args[0]),"SkyCoopServer.dll"),reader);
        void Hook(ModuleDefinition module,string type,string method,string hook) {
            var calls=Method(module,type,method).Body.Instructions.Select(i=>i.Operand).OfType<MethodReference>();
            Check(calls.Any(r=>r.Name==hook && r.Resolve()?.FullName==r.FullName),type+"."+method+" calls "+hook);
        }
        void Ordered(MethodDefinition d) {
            var send=d.Body.Instructions.Single(i=>i.Operand is MethodReference r && r.DeclaringType.Name=="LiteNetPeer" && r.Name=="Send");
            Check(send.Previous.OpCode==OpCodes.Ldc_I4_2 && (int)DeliveryMethod.ReliableOrdered==2,
                  d.DeclaringType.Name+"."+d.Name+" uses reliable ordered delivery");
        }
        Ordered(Method(client,"Client","SendToHost"));
        Ordered(Method(host,"ServerSend","SendPlayerChangeGear"));
        // Check the real patched entry points in addition to exercising the
        // hooks with a rig. A missing LateUpdate must fail even if Place is correct.
        foreach (var row in new[]{("LoadEquipment","AddLantern"),("LateUpdate","PoseLantern"),
                                  ("SetVisibile","LanternVisibility"),("SetGear","RefreshLantern")})
            Hook(client,"NetworkPlayer",row.Item1,row.Item2);
        Hook(client,"PlayersManager","UpdateLocalPlayer","HeldGearChanged");
        Hook(client,"PlayersManager","UpdateLocalPlayer","PublishHeldGear");
        Hook(view,"Harvest","Reset","ResetLanterns");
        Hook(host,"ServerHandle","ClientHoldingGear","CurrentGearSender");
        var handler=Method(host,"ServerHandle","ClientHoldingGear").Body.Instructions;
        var guard=handler.FirstOrDefault(i=>i.Operand is MethodReference r && r.Name=="CurrentGearSender");
        Check(guard!=null && guard.Offset<handler.First(i=>i.Operand is MethodReference r && r.Name=="GetString").Offset,
            "authenticate the held-gear sender before reading gear or variant");
        Hook(host,"PlayersDataManager","PlayerChangeScene","ClearSceneLamp");
        Hook(host,"PlayerData","SetGameplayState","ClearInactiveLamp");
        if (view.GetTypes().Any(t=>t.Name=="LanternView")) {
            Hook(view,"Harvest","AddLantern","AddVisualGear");
            Hook(view,"Harvest","HeldGearChanged","IsOn");
            Hook(view,"Harvest","HeldGearChanged","GetPercentFuelRemaining");
            Hook(view,"Harvest","HeldGearChanged","IsConsideredDead");
            var creation=Method(view,"LanternView",".ctor");
            var added=creation.Body.Instructions.Select(i=>i.Operand).OfType<GenericInstanceMethod>()
                .Where(m=>m.Name=="AddComponent").Select(m=>m.GenericArguments.Single().Name).ToHashSet();
            Check(added.SetEquals(new[]{"MeshFilter","MeshRenderer","Light"}),"render-only components");
            foreach(var member in view.GetTypes().Where(t=>t.Name=="LanternView" || t.DeclaringType?.Name=="LanternView")
                .SelectMany(t=>t.Methods).Where(m=>m.HasBody).SelectMany(m=>m.Body.Instructions)
                .Select(i=>i.Operand).OfType<MemberReference>().Where(r=>r.DeclaringType?.Namespace.StartsWith("Unity")==true ||
                    r.DeclaringType?.Namespace.StartsWith("Il2Cpp")==true))
                if (member.Resolve()==null) throw new Exception("unresolved "+member);
            using var stock=ModuleDefinition.ReadModule(Path.Combine(Environment.GetEnvironmentVariable("TLD_DIR"),"Mods/SkyCoopClient.dll"));
            var old=Method(stock,"NetworkPlayer","LoadEquipment").Body.Instructions;
            var current=equip.Body.Instructions;
            Check(old.Count==current.Count && old.Zip(current).All(pair=>pair.First.OpCode==pair.Second.OpCode &&
                  (pair.Second==create || pair.First.Operand?.ToString()==pair.Second.Operand?.ToString())),
                  "every other held gear keeps its stock factory, pose and offsets");
        }
        var server = Baseline.World();
        var players = server.m_PlayersData;
        var alice = players.GetPlayer(0);
        var bob = players.GetPlayer(1);
        alice.m_GamePlayState = bob.m_GamePlayState = PlayerData.GamePlayState.Alive;
        alice.m_Scene = bob.m_Scene = "Fixture";
        players.PlayerChangeGear(0,Lamp,1,false);
        players.PlayerChangeGear(1,Lamp,1,false);
        players.PlayerChangeGear(1,Lamp,42,false);
        Check(bob.m_VisualData.m_GearVariant==1,"out-of-range lamp state cannot overwrite the snapshot");
        players.PlayerChangeScene(0,"Other",false);
        Check(alice.m_VisualData.m_GearInHands != Lamp && bob.m_VisualData.m_GearInHands == Lamp,
            "scene transition clears only the departing owner's held lamp before snapshot");
        alice.m_GamePlayState = PlayerData.GamePlayState.Dead;
        players.PlayerChangeGear(0,Lamp,1,false);
        Check(alice.m_VisualData.m_GearInHands != Lamp, "a dead owner's update cannot repopulate the late-observer snapshot");
        players.PlayerChangeGear(1,"GEAR_Torch",17,false);
        Check(bob.m_VisualData.m_GearInHands == "GEAR_Torch" && bob.m_VisualData.m_GearVariant == 17, "other gear variant passes through");
        if (args.Length >= 4) LanternBinding.Bind(client,args[2],args[3]);
        if (args.Length == 6) {
            LanternBinding.MemoryTransport(args[4],args[3],args[5]);
        }
        return failures == 0 ? 0 : 1;
    }
}
