using UnityEngine;

namespace Project.Match
{
public static class RaidPayout
{
    public readonly struct Breakdown
    {
        public readonly int StealthBonus;
        public readonly int CivilianPenalty;
        public readonly int CrewPayout;
        public readonly int Share;

        public Breakdown(int stealthBonus, int civilianPenalty, int crewPayout, int share)
        {
            StealthBonus = stealthBonus;
            CivilianPenalty = civilianPenalty;
            CrewPayout = crewPayout;
            Share = share;
        }
    }

    // Nobody extracting means nobody is paid, including for secured bags.
    public static Breakdown Calculate(int haulValue, int extractedPlayers, bool stealth, int civilianKills,
        int stealthBonusPercent, int penaltyPerCivilian)
    {
        if (extractedPlayers <= 0)
            return new Breakdown(0, 0, 0, 0);

        int bonus = stealth ? Mathf.RoundToInt(haulValue * stealthBonusPercent / 100f) : 0;
        int penalty = Mathf.Max(0, civilianKills) * penaltyPerCivilian;
        int crewPayout = Mathf.Max(0, haulValue + bonus - penalty);
        return new Breakdown(bonus, penalty, crewPayout, crewPayout / extractedPlayers);
    }
}
}
