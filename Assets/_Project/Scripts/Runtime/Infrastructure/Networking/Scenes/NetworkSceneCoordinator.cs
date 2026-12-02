using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Cysharp.Threading.Tasks;
using PurrNet;
using PurrNet.Modules;
using UnityEngine;
using UnityEngine.SceneManagement;
using Project.Logging;

namespace Project.Networking.Scenes
{
    [DisallowMultipleComponent]
    public class NetworkSceneCoordinator : NetworkBehaviour
    {
        public static NetworkSceneCoordinator Instance { get; private set; }

        public static event Action<string> OnLoadingScreenRequested;
        public static event Action<float> OnLoadingProgress;
        public static event Action OnLoadingScreenReleased;
        public static event Action<string, bool> OnTransitionFinished;

        /// <summary>
        /// How long the loading screen needs to cover the view. Whoever shows the screen sets this while handling
        /// <see cref="OnLoadingScreenRequested"/>; the host waits this long before it starts loading the scene.
        /// </summary>
        public static float LoadingScreenFadeInSeconds { get; set; }

        [Tooltip("Host gives up waiting for the other players to load the scene after this long.")]
        [SerializeField, Min(5f)] private float _loadTimeoutSeconds = 60f;

        [Tooltip("Extra wait on top of the loading screen's fade-in, so clients (who hear about the load slightly later) are covered too.")]
        [SerializeField, Min(0f)] private float _loadingScreenBufferSeconds = 0.15f;

        private readonly HashSet<PlayerID> _expectedClients = new();
        private readonly HashSet<PlayerID> _readyClients = new();
        private UniTaskCompletionSource<bool> _pending;
        private string _targetSceneName;
        private bool _isTransitioning;
        private bool _completing;
        public bool IsTransitioning => _isTransitioning;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Instance = null;
            LoadingScreenFadeInSeconds = 0f;
            OnLoadingScreenRequested = null;
            OnLoadingProgress = null;
            OnLoadingScreenReleased = null;
            OnTransitionFinished = null;
        }

        private void Awake() => RegisterInstance();

        protected override void OnSpawned()
        {
            base.OnSpawned();
            RegisterInstance();
        }

        private void RegisterInstance()
        {
            if (!Instance)
            {
                Instance = this;
            }
            else if (Instance != this)
            {
                Destroy(gameObject);
                return;
            }
        }

        protected override void OnDestroy()
        {
            base.OnDestroy();
            UnsubscribeServerEvents();

            if (Instance == this)
            {
                Instance = null;
            }
        }

        public void TransitionToScene(string sceneName)
        {
            TransitionToSceneAsync(sceneName).Forget();
        }

        public async UniTask<bool> TransitionToSceneAsync(string sceneName)
        {
            bool isOffline = !networkManager || networkManager.isOffline;
            if (!isServer && !isOffline)
            {
                AppLog.LogWarning(LogChannel.Network, "Only the Host can initiate scene transitions!", this);
                return false;
            }

            if (_isTransitioning)
            {
                AppLog.LogWarning(LogChannel.Network, "Scene transition already in progress.", this);
                return false;
            }

            _targetSceneName = Path.GetFileNameWithoutExtension(sceneName);
            var pending = new UniTaskCompletionSource<bool>();
            _pending = pending;

            if (isOffline)
            {
                _isTransitioning = true;
                OnLoadingScreenRequested?.Invoke(sceneName);
                if (!await WaitForLoadingScreen())
                {
                    _isTransitioning = false;
                    _pending = null;
                    OnLoadingScreenReleased?.Invoke();
                    OnTransitionFinished?.Invoke(SceneManager.GetActiveScene().name, false);
                    return false;
                }
                StartCoroutine(LoadSceneAsyncRoutineOffline(sceneName, pending));
            }
            else if (!await BeginOnlineTransitionAsync(sceneName, pending))
            {
                _pending = null;
                return false;
            }

            var (timedOut, success) = await pending.Task.TimeoutWithoutException(TimeSpan.FromSeconds(_loadTimeoutSeconds));
            if (timedOut)
            {
                AppLog.LogError(LogChannel.Network,
                    $"Timed out loading '{_targetSceneName}'. Still waiting for {DescribeMissing()}.", this);
                AbortTransition();
                return false;
            }

            _pending = null;
            return success;
        }

        // Lets the loading screen become fully opaque before the old scene is replaced.
        private async UniTask<bool> WaitForLoadingScreen()
        {
            float wait = LoadingScreenFadeInSeconds + _loadingScreenBufferSeconds;
            if (wait <= 0f) return true;

            bool cancelled = await UniTask.Delay(TimeSpan.FromSeconds(wait), ignoreTimeScale: true,
                cancellationToken: destroyCancellationToken).SuppressCancellationThrow();
            return !cancelled;
        }

        private async UniTask<bool> BeginOnlineTransitionAsync(string sceneName, UniTaskCompletionSource<bool> pending)
        {
            var nm = networkManager ? networkManager : NetworkManager.main;

            _isTransitioning = true;
            _completing = false;
            _readyClients.Clear();
            _expectedClients.Clear();
            if (nm && nm.playerModule != null)
            {
                foreach (var p in nm.playerModule.players)
                    _expectedClients.Add(p);
            }

            AppLog.Log(LogChannel.Network,
                $"Host initiating PurrNet transition to '{sceneName}' for {_expectedClients.Count} player(s).", this);
            OnLoadingScreenRequested?.Invoke(sceneName);

            RpcInstructTransitionStarted(sceneName);
            SubscribeServerEvents(nm);

            if (!await WaitForLoadingScreen() || !nm)
            {
                UnsubscribeServerEvents();
                _isTransitioning = false;
                OnLoadingScreenReleased?.Invoke();
                OnTransitionFinished?.Invoke(SceneManager.GetActiveScene().name, false);
                pending.TrySetResult(false);
                return false;
            }

            var asyncOp = nm.sceneModule.LoadSceneAsync(sceneName, new PurrSceneSettings
            {
                mode = LoadSceneMode.Single,
                isPublic = true,
                physicsMode = LocalPhysicsMode.None
            });

            if (asyncOp == null)
            {
                AppLog.LogError(LogChannel.Network, $"Failed to initiate PurrNet scene load for {sceneName}!", this);
                UnsubscribeServerEvents();
                _isTransitioning = false;
                OnLoadingScreenReleased?.Invoke();
                OnTransitionFinished?.Invoke(SceneManager.GetActiveScene().name, false);
                pending.TrySetResult(false);
                return false;
            }

            StartCoroutine(TrackLocalLoadProgress(asyncOp));
            return true;
        }

        public void CancelClientTransition()
        {
            if (!_isTransitioning) return;

            StopAllCoroutines();
            UnsubscribeServerEvents();
            _isTransitioning = false;
            _completing = false;
            _pending?.TrySetResult(false);
            _pending = null;
            OnLoadingScreenReleased?.Invoke();
            OnTransitionFinished?.Invoke(SceneManager.GetActiveScene().name, false);
        }

        private void AbortTransition()
        {
            StopAllCoroutines();
            UnsubscribeServerEvents();
            _isTransitioning = false;
            _completing = false;
            _pending?.TrySetResult(false);
            _pending = null;
            OnLoadingScreenReleased?.Invoke();
            OnTransitionFinished?.Invoke(SceneManager.GetActiveScene().name, false);
        }

        private string DescribeMissing()
        {
            var sb = new System.Text.StringBuilder();
            foreach (var p in _expectedClients)
            {
                if (_readyClients.Contains(p)) continue;
                if (sb.Length > 0) sb.Append(", ");
                sb.Append(p);
            }
            return sb.Length == 0 ? "nobody" : sb.ToString();
        }

        [ObserversRpc(runLocally: false)]
        private void RpcInstructTransitionStarted(string sceneName)
        {
            // The host is also an observer. It already tracks its own load, and running the client tracker here
            // would clear _isTransitioning before the host's own "finished loading" message reaches the server,
            // so the server would ignore it and time out waiting for the host.
            if (isServer)
                return;

            AppLog.Log(LogChannel.Network, $"Received scene transition notice from Host: {sceneName}", this);
            StopAllCoroutines();
            _isTransitioning = true;
            OnLoadingScreenRequested?.Invoke(sceneName);
            StartCoroutine(TrackClientLoadProgress(Path.GetFileNameWithoutExtension(sceneName), SceneManager.GetActiveScene()));
        }

        private IEnumerator TrackLocalLoadProgress(AsyncOperation asyncOp)
        {
            while (!asyncOp.isDone)
            {
                ReportProgress(asyncOp.progress);
                yield return null;
            }

            ReportProgress(1f);
            OnLoadingScreenReleased?.Invoke();
            AppLog.Log(LogChannel.Network, "Local scene load completed via PurrNet.", this);
        }

        private IEnumerator TrackClientLoadProgress(string targetSceneName, Scene initialScene)
        {
            var nm = networkManager ? networkManager : NetworkManager.main;
            float deadline = Time.unscaledTime + _loadTimeoutSeconds + 5f;

            while (SceneManager.GetActiveScene() == initialScene || SceneManager.GetActiveScene().name != targetSceneName)
            {
                if (Time.unscaledTime > deadline)
                {
                    AppLog.LogError(LogChannel.Network, $"Gave up waiting to load '{targetSceneName}'.", this);
                    _isTransitioning = false;
                    OnLoadingScreenReleased?.Invoke();
                    OnTransitionFinished?.Invoke(SceneManager.GetActiveScene().name, false);
                    yield break;
                }

                if (nm && nm.sceneModule != null)
                {
                    var ops = nm.sceneModule.GetPendingOperations();
                    if (ops.Count > 0 && ops[0].operation != null)
                    {
                        ReportProgress(ops[0].operation.progress);
                    }
                }
                yield return null;
            }

            ReportProgress(1f);
            OnLoadingScreenReleased?.Invoke();
            _isTransitioning = false;
            OnTransitionFinished?.Invoke(SceneManager.GetActiveScene().name, true);
        }

        private void ReportProgress(float progress)
        {
            OnLoadingProgress?.Invoke(progress);
        }

        private void SubscribeServerEvents(NetworkManager nm)
        {
            if (!nm) return;
            if (nm.TryGetModule(out ScenePlayersModule scenePlayers, true))
            {
                scenePlayers.onPlayerLoadedScene -= HandlePlayerLoadedScene;
                scenePlayers.onPlayerLoadedScene += HandlePlayerLoadedScene;
            }

            if (nm.playerModule != null)
            {
                nm.playerModule.onPlayerLeft -= HandlePlayerLeft;
                nm.playerModule.onPlayerLeft += HandlePlayerLeft;
            }
        }

        private void UnsubscribeServerEvents()
        {
            var nm = networkManager ? networkManager : NetworkManager.main;
            if (!nm) return;

            if (nm.TryGetModule(out ScenePlayersModule scenePlayers, true))
                scenePlayers.onPlayerLoadedScene -= HandlePlayerLoadedScene;

            if (nm.playerModule != null)
                nm.playerModule.onPlayerLeft -= HandlePlayerLeft;
        }

        private void HandlePlayerLoadedScene(PlayerID player, SceneID scene, bool asServer)
        {
            if (!isServer || !asServer || !_isTransitioning) return;

            // Only a callback for the requested scene counts.
            var nm = networkManager ? networkManager : NetworkManager.main;
            if (!nm || !nm.sceneModule.TryGetSceneState(scene, out var state) || state.scene.name != _targetSceneName)
                return;

            _readyClients.Add(player);
            AppLog.Log(LogChannel.Network,
                $"Player {player} loaded '{_targetSceneName}'. ({_readyClients.Count}/{_expectedClients.Count})", this);

            TryComplete();
        }

        private void HandlePlayerLeft(PlayerID player, bool asServer)
        {
            if (!asServer || !_isTransitioning) return;

            _expectedClients.Remove(player);
            _readyClients.Remove(player);
            AppLog.LogWarning(LogChannel.Network, $"Player {player} left during the scene load; no longer waiting for them.", this);

            TryComplete();
        }

        private void TryComplete()
        {
            if (_completing) return;

            foreach (var p in _expectedClients)
                if (!_readyClients.Contains(p)) return;

            _completing = true;
            UnsubscribeServerEvents();
            StartCoroutine(CompleteTransitionRoutine());
        }

        private IEnumerator CompleteTransitionRoutine()
        {
            yield return null;

            _isTransitioning = false;
            Scene activeScene = SceneManager.GetActiveScene();
            AppLog.Log(LogChannel.Network, $"All players loaded scene '{activeScene.name}'. Transition complete.", this);

            OnTransitionFinished?.Invoke(activeScene.name, true);
            _pending?.TrySetResult(true);
        }

        private IEnumerator LoadSceneAsyncRoutineOffline(string sceneName, UniTaskCompletionSource<bool> pending)
        {
            var asyncOp = SceneManager.LoadSceneAsync(sceneName);
            if (asyncOp == null)
            {
                AppLog.LogError(LogChannel.Network, $"Failed to load scene offline: {sceneName}!", this);
                _isTransitioning = false;
                OnLoadingScreenReleased?.Invoke();
                OnTransitionFinished?.Invoke(SceneManager.GetActiveScene().name, false);
                pending.TrySetResult(false);
                yield break;
            }

            while (!asyncOp.isDone)
            {
                ReportProgress(asyncOp.progress);
                yield return null;
            }

            ReportProgress(1f);
            yield return null;

            _isTransitioning = false;
            OnLoadingScreenReleased?.Invoke();
            Scene activeScene = SceneManager.GetActiveScene();
            OnTransitionFinished?.Invoke(activeScene.name, true);
            pending.TrySetResult(true);
        }
    }
}
