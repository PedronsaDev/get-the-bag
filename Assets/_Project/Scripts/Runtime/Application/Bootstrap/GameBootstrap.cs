using System;
using Cysharp.Threading.Tasks;
using Project.Content;
using Project.Logging;
using Project.Networking.Bootstrapping;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Project.Bootstrap
{
public static class GameBootstrap
{
    public static bool IsReady { get; private set; }
    private static bool _initialSessionStarted;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        IsReady = false;
        _initialSessionStarted = false;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void OnStartBootstrap()
    {
        if (SceneBootstrapper.IsTestRunnerScene)
            return;

        if (!GameLifetime.Instance)
            new GameObject("GameLifetime").AddComponent<GameLifetime>();

        try
        {
            bool directPlay = SceneBootstrapper.IsDirectPlayScene;
            if (!directPlay || SceneBootstrapper.AutoBootstrapEnabled)
                SceneBootstrapper.EnsureCoreServices();

            GameLifetime.Instance.ConfigureSessionShutdown(StopSessionAsync);
            IsReady = GameContent.Initialize();
        }
        catch (Exception exception)
        {
            IsReady = false;
            AppLog.LogException(LogChannel.General, exception);
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void OnAfterInitialSceneLoad()
    {
        if (SceneBootstrapper.IsTestRunnerScene || !IsReady || _initialSessionStarted)
            return;

        _initialSessionStarted = true;
        StartInitialFlow();
    }

    private static void StartInitialFlow()
    {
        var manager = PurrNet.NetworkManager.main;
        if (!manager || !manager.TryGetComponent<ConnectionStarter>(out var starter))
            return;

        string activeScene = SceneManager.GetActiveScene().name;

        // Cold boot from Scene_Bootstrap: bypass intro for Steam launch invites or Editor fast-boot.
        if (activeScene == SceneBootstrapper.BootstrapSceneName)
        {
            if (starter.TryStartFromLaunchInvite())
                return;

            if (SceneBootstrapper.SkipIntroInEditor ||
                !Application.CanStreamedLevelBeLoaded(SceneBootstrapper.IntroSceneName))
            {
                starter.HostSolo();
                return;
            }

            SceneManager.LoadScene(SceneBootstrapper.IntroSceneName);
            return;
        }

        // Direct Play on Scene_Intro: wait on the title screen unless launched via Steam invite.
        if (activeScene == SceneBootstrapper.IntroSceneName)
        {
            starter.TryStartFromLaunchInvite();
            return;
        }

        // Direct Play on a gameplay/hub scene in Editor: host or join over local UDP immediately.
        if (SceneBootstrapper.AutoBootstrapEnabled)
            starter.StartEditorSession();
    }

    private static async UniTask StopSessionAsync()
    {
        IsReady = false;
        var manager = PurrNet.NetworkManager.main;
        if (!manager) return;
        if (manager.TryGetComponent<ConnectionStarter>(out var starter)) starter.StopPendingConnection();
        if (manager.isClient) manager.StopClient();
        if (manager.isServer) manager.StopServer();
        UnityEngine.Object.Destroy(manager.transform.root.gameObject);
        await UniTask.Yield(PlayerLoopTiming.LastPostLateUpdate);
    }
}
}
