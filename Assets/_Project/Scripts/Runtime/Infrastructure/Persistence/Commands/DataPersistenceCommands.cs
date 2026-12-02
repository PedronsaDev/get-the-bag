using PedronsaDev.Console;

namespace Project.Persistence
{
[CommandGroup("DataPersistence")]
public static class DataPersistenceCommands
{
    [Command("dp_save_game", "Saves the current game state.")]
    public static void SaveGame()
    {
        var manager = DataPersistenceManager.Instance;
        if (!manager)
        {
            Console.LogWarning("[DataPersistence] DataPersistenceManager is not active.");
            return;
        }

        manager.SaveGame();
    }

    [Command("dp_load_game", "Loads the game state.")]
    public static void LoadGame()
    {
        var manager = DataPersistenceManager.Instance;
        if (!manager)
        {
            Console.LogWarning("[DataPersistence] DataPersistenceManager is not active.");
            return;
        }

        manager.LoadGame();
    }
}
}
