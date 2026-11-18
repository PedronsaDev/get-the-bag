using System;
using Cysharp.Threading.Tasks;
using Project.Content;
using Project.Logging;
using Project.Networking.Bootstrapping;
using UnityEngine;
using Project.Game;

namespace Project.Bootstrap
{
public static class GameBootstrap
{
    private static UniTaskCompletionSource _ready;
    public static bool IsReady { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        _ready = new UniTaskCompletionSource();
        IsReady = false;
    }

    public static UniTask WaitUntilReadyAsync() => _ready.Task;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static async UniTaskVoid OnStartBootstrap()
    {
        NetworkStartupGate.Configure(WaitUntilReadyAsync,
            () => IsReady && GameLifetime.Instance && !GameLifetime.Instance.IsStopping && GameContent.IsLoaded);
        if (!GameLifetime.Instance)
            new GameObject("GameLifetime").AddComponent<GameLifetime>();
        try
        {
            if (!GameLifetime.Instance || GameLifetime.Instance.IsStopping)
                throw new OperationCanceledException("Startup interrupted by shutdown.");
            bool directPlay = SceneBootstrapper.IsDirectPlayScene;
            if (!directPlay || SceneBootstrapper.AutoBootstrapEnabled)
                SceneBootstrapper.EnsureCoreServices();

            GameLifetime.Instance.ConfigureSessionShutdown(StopSessionAsync);
            await UniTask.Yield();
            await GameContent.InitializeRegistriesAsync();
            if (!GameLifetime.Instance || GameLifetime.Instance.IsStopping)
                throw new OperationCanceledException("Startup interrupted by shutdown.");
            IsReady = true;
            _ready.TrySetResult();

            StartNetworkSession(directPlay);
        }
        catch (OperationCanceledException)
        {
            _ready.TrySetCanceled();
        }
        catch (Exception exception)
        {
            IsReady = false;
            _ready.TrySetException(exception);
            AppLog.LogException(LogChannel.General, exception);
        }
    }

    private static void StartNetworkSession(bool directPlay)
    {
        var manager = PurrNet.NetworkManager.main;
        if (!manager || !manager.TryGetComponent<ConnectionStarter>(out var starter)) return;

        if (!directPlay)
        {
            starter.StartSession();
            return;
        }

        if (!SceneBootstrapper.AutoBootstrapEnabled) return;

        var quickPlay = UnityEngine.Object.FindAnyObjectByType<QuickPlayBootstrapper>();
        if (quickPlay) quickPlay.StartConfiguredMode();
        else starter.StartEditorSession();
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
