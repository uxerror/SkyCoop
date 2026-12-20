using LiteNetLib;
using SkyCoopServer;
using static SkyCoopServer.DataStr;

namespace Carcass.ServerSide
{
    public static partial class Rules
    {
        public static bool CurrentGearSender(NetPeer peer, Server server) =>
            peer != null && peer.ConnectionState == ConnectionState.Connected && ReferenceEquals(server?.GetClient(peer.Id), peer);

        public static bool AcceptGear(PlayersDataManager players, int id, string gear, int variant)
        {
            if (gear != HeldLantern.Gear) return true;
            var player = players.GetPlayer(id);
            return variant is 0 or HeldLantern.Lit && player?.m_GamePlayState == PlayerData.GamePlayState.Alive &&
                !string.IsNullOrEmpty(player.m_Scene) && player.m_Scene != "Empty" && player.m_Scene != "Boot" &&
                !player.m_Scene.StartsWith("MainMenu", System.StringComparison.Ordinal);
        }

        public static void ClearSceneLamp(PlayersDataManager players, int id, bool broadcast)
        {
            if (players.GetPlayer(id)?.m_VisualData.m_GearInHands == HeldLantern.Gear)
                players.PlayerChangeGear(id, "", 0, broadcast);
        }

        public static void ClearInactiveLamp(PlayerData player, PlayerData.GamePlayState state, Server server)
        {
            if (state != PlayerData.GamePlayState.Alive && player.m_VisualData.m_GearInHands == HeldLantern.Gear)
                ClearSceneLamp(server.m_PlayersData, player.m_PlayerID, true);
        }
    }
}
