using PurrNet;
using PurrNet.Packing;

namespace Project.Match
{
public enum RaidOutcome : byte
{
    None,
    Extracted,
    NobodyExtracted,
    Wiped,
    TimedOut
}

public struct RaidPlayerResult : IPackedAuto
{
    public PlayerID Player;
    public bool Extracted;
    // Each peer deposits its own share into its own save profile.
    public int Share;
}

public struct RaidResults : IPackedAuto
{
    public int RunId;
    public RaidOutcome Outcome;
    public RaidPlayerResult[] Players;

    // Secured bags plus bags carried out by extracted players.
    public string[] HaulItemIds;
    public int[] HaulItemQuantities;
    public float[] HaulItemDamage;
    public int HaulValue;
    public int BagsSecured;
    public int BagsLost;

    public int StealthBonus;
    public int CivilianPenalty;
    public int CrewPayout;

    public bool Stealth;
    // Project.AI AlarmReason as a byte; Project.Core.Raid.ThreatStatus.NoAlarmReason when stealth.
    public byte AlarmReason;
    public int CivilianKills;
    public int AssaultsReached;

    public bool IsValid => Outcome != RaidOutcome.None;

    public bool TryGetPlayer(PlayerID player, out RaidPlayerResult result)
    {
        if (Players != null)
        {
            for (int i = 0; i < Players.Length; i++)
            {
                if (Players[i].Player == player)
                {
                    result = Players[i];
                    return true;
                }
            }
        }

        result = default;
        return false;
    }

    public bool TryGetLocalPlayer(out RaidPlayerResult result)
    {
        var net = NetworkManager.main;
        if (net && !net.isOffline)
            return TryGetPlayer(net.localPlayer, out result);

        if (TryGetPlayer(PlayerID.Server, out result))
            return true;

        if (net && TryGetPlayer(net.localPlayer, out result))
            return true;

        return TryGetPlayer(default, out result);
    }
}
}
