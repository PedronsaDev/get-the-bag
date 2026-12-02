using PedronsaDev.Console;
using Project.Player.Profile;

namespace Project.Player.Commands
{
[CommandGroup("PlayerProfile")]
public static class PlayerProfileCommands
{
    [Command("pp_change_name", "Changes the player's name to the specified value. Usage: pp_change_name <newName>")]
    public static void ChangePlayerName(string newName)
    {
        var profile = PlayerProfileManager.Instance;
        if (!profile)
        {
            Console.LogWarning("[PlayerProfile] PlayerProfileManager is not active.");
            return;
        }

        profile.ChangePlayerName(newName);
        Console.Log($"[PlayerProfile] Player name changed to {profile.Name}.");
    }

    [Command("pp_add_scrip", "Adds the specified amount of scrip to the player. Usage: pp_add_scrip <amount>")]
    public static void AddScrip(int amount)
    {
        var profile = PlayerProfileManager.Instance;
        if (!profile)
        {
            Console.LogWarning("[PlayerProfile] PlayerProfileManager is not active.");
            return;
        }

        profile.AddScrip(amount);
        Console.Log($"[PlayerProfile] Added {amount} scrip (total: {profile.Scrip}).");
    }
}
}
