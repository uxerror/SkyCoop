using System;
using System.Linq;
using Mono.Cecil;

// Inspect metadata without loading the game or running client initializers.
class Persist36Trace
{
    static bool Select(MethodDefinition m)
    {
        string type = m.DeclaringType.Name;
        return m.Name switch {
            "OnApplicationQuit" or "OnShutdownConfirmed" or "OnDisconnectConfirmed" or
            "StopServer" or "DisconnectAllPlayers" or "HandleContainerClose" or
            "HandleClosePanel" or "HandleContainerOpen" or "HandleStateUpdated" or
            "SendContainerData" or "SendContainerState" or
            "RequestContainerContent" or "ServerContainerDataArrived" or
            "ClientUpdateContainerData" or "ClientContainerStateUpdated" or
            "ClientContainerOpen" or "SendToHost" or "UnloadAllScenes" or
            "UnloadScene" or "SaveAllToFile" or "SaveSceneToFile" or "LoadSceneFromFile" => true,
            "LoadScene" => type == "ScenesDataManager",
            "SaveToFile" => type == "Server" || type == "SceneData",
            "Dispose" => type == "Server",
            "SendGear" => type == "ClientSend",
            "ClientSendGear" or "ClientPickUpGear" => type == "ServerHandle",
            "Prefix" or "Postfix" => type.Contains("Transfer", StringComparison.OrdinalIgnoreCase) ||
                type == "Panel_Container_Close" || type == "SaveGameSystem_SaveCompletedInternal" ||
                type == "Panel_PauseMenu_OnQuitGame",
            _ => false
        };
    }

    static void Main(string[] args)
    {
        if (args[0] == "bind") {
            LanternBinding.MemoryTransport(args[1], args[2], args[3]);
            return;
        }
        foreach (var path in args) {
            using var mod = ModuleDefinition.ReadModule(path);
            Console.WriteLine($"ASSEMBLY {mod.Name} MVID {mod.Mvid}");
            if (mod.Name == "Assembly-CSharp.dll") {
                var panel = mod.GetType("Il2Cpp.Panel_Container");
                string[] actions = { "Transfer", "Move", "Take", "Deposit", "Drop", "OnDone" };
                foreach (var m in panel.Methods.Where(m => m.HasBody && actions.Any(m.Name.Contains) &&
                             !m.IsGetter && !m.IsSetter)) {
                    Console.WriteLine(m.FullName);
                    foreach (var ins in m.Body.Instructions.Where(i => i.Operand is MethodReference r &&
                             r.Name == "il2cpp_runtime_invoke")) Console.WriteLine("  " + ins);
                }
                continue;
            }
            foreach (var type in mod.GetTypes()) {
                foreach (var m in type.Methods.Where(m => m.HasBody)) {
                    if (Select(m)) {
                        Console.WriteLine(m.FullName);
                        foreach (var attr in type.CustomAttributes.Where(a => a.AttributeType.Name == "HarmonyPatch"))
                            Console.WriteLine("  patch " + string.Join(" ", attr.ConstructorArguments.Select(a => a.Value)));
                        foreach (var ins in m.Body.Instructions) Console.WriteLine("  " + ins);
                    }
                    foreach (var ins in m.Body.Instructions) {
                        if (ins.Operand is MethodReference target && (target.Name == "SendContainerData" ||
                            target.Name == "StopServer" || target.Name == "DisconnectAllPlayers" ||
                            target.Name.Contains("Transfer", StringComparison.OrdinalIgnoreCase)))
                            Console.WriteLine($"EDGE {m.FullName} -> {ins}");
                    }
                }
            }
        }
    }
}
