using System.Reflection;
using NUnit.Framework;
using Project.Content;
using Project.Core.Player;
using Project.Core.UI;
using Project.Match;
using Project.Networking.Scenes;

namespace Project.Match.Tests
{
public class Track2CoreTests
{
    [Test]
    public void GameContent_InitializesSynchronouslyWithDirectRegistriesAndLevels()
    {
        Assert.That(GameContent.Initialize(), Is.True);
        Assert.That(GameContent.IsLoaded, Is.True);
        Assert.That(GameContent.LootRegistry, Is.Not.Null);
        Assert.That(GameContent.WeaponRegistry, Is.Not.Null);
        Assert.That(GameContent.WeaponAttachmentRegistry, Is.Not.Null);
        Assert.That(GameContent.Levels.Count, Is.GreaterThanOrEqualTo(2));

        var bank = GameContent.FindLevel("Scene_Bank");
        var hub = GameContent.FindLevel("scene_hub");
        Assert.That(bank, Is.Not.Null);
        Assert.That(bank.DisplayName, Is.EqualTo("The Bank"));
        Assert.That(hub, Is.Not.Null);
        Assert.That(hub.DisplayName, Is.EqualTo("Hideout"));
    }

    [Test]
    public void LevelLaunchController_DisplayName_UsesLevelDefinitionAndFallsBackCleanly()
    {
        GameContent.Initialize();

        Assert.That(LevelLaunchController.DisplayName("Scene_Bank"), Is.EqualTo("The Bank"));
        Assert.That(LevelLaunchController.DisplayName("Scene_Hub"), Is.EqualTo("Hideout"));
        Assert.That(LevelLaunchController.DisplayName("Scene_Custom_Vault"), Is.EqualTo("CUSTOM VAULT"));
        Assert.That(LevelLaunchController.DisplayName(string.Empty), Is.EqualTo(string.Empty));
    }

    [Test]
    public void StaticSubsystemResets_ClearEventsAndStateCleanly()
    {
        bool cancelCalled = false;
        UIInput.OnCancel += () => cancelCalled = true;
        InvokeResetStatics(typeof(UIInput));
        UIInput.TriggerCancel();
        Assert.That(cancelCalled, Is.False);

        bool consoleInteracted = false;
        LevelSelectorConsole.OnConsoleInteracted += _ => consoleInteracted = true;
        InvokeResetStatics(typeof(LevelSelectorConsole));
        Assert.That(consoleInteracted, Is.False);

        bool loadingShown = false;
        LevelLoadingStatus.OnShown += () => loadingShown = true;
        LevelLoadingStatus.FadeInSeconds = 2f;
        InvokeResetStatics(typeof(LevelLoadingStatus));
        Assert.That(LevelLoadingStatus.FadeInSeconds, Is.EqualTo(0f));
        Assert.That(LevelLoadingStatus.IsShowing, Is.False);
        Assert.That(loadingShown, Is.False);

        InvokeResetStatics(typeof(UIBlockerSystem));
        Assert.That(UIBlockerSystem.HasActiveBlocker, Is.False);

        InvokeResetStatics(typeof(PlayerIdentifier));
        Assert.That(PlayerIdentifier.ActivePlayers.Count, Is.EqualTo(0));

        InvokeResetStatics(typeof(NetworkSceneCoordinator));
        Assert.That(NetworkSceneCoordinator.Instance, Is.Null);
    }

    private static void InvokeResetStatics(System.Type type)
    {
        var method = type.GetMethod("ResetStatics", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        Assert.That(method, Is.Not.Null, $"Expected ResetStatics() on {type.Name} for Enter Play Mode domain-reload safety.");
        method.Invoke(null, null);
    }
}
}
