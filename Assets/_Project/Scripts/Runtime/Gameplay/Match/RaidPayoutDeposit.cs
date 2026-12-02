using Project.Logging;
using Project.Persistence;
using Project.Player.Profile;

namespace Project.Match
{
// Money lives in each player's own save profile, so every peer deposits only its own share.
internal static class RaidPayoutDeposit
{
    public static void DepositForLocalPlayer(RaidResults results)
    {
        if (!results.TryGetLocalPlayer(out var me) || me.Share <= 0)
            return;

        var profile = PlayerProfileManager.Instance;
        if (!profile)
        {
            AppLog.LogWarning(LogChannel.Match, $"[RaidPayoutDeposit] No player profile; ${me.Share:N0} share was not banked.");
            return;
        }

        profile.AddScrip(me.Share);

        if (DataPersistenceManager.HasInstance)
            DataPersistenceManager.Instance.SaveGame();
    }
}
}
