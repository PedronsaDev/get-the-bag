using System;
using PurrNet;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Project.Bootstrap
{
    public static class SceneBootstrapper
    {
        public const string BootstrapSceneName = "Scene_Bootstrap";
        public const string IntroSceneName = "Scene_Intro";
        public const string AutoBootstrapPrefKey = "AutoBootstrap_Enabled";
        public const string SkipIntroPrefKey = "SkipIntroInEditor";

        private const string CoreServicesPrefabPath = "Core/[CORE_SERVICES]";

#if UNITY_EDITOR
        public static bool AutoBootstrapEnabled => UnityEditor.EditorPrefs.GetBool(AutoBootstrapPrefKey, true);
        public static bool SkipIntroInEditor => UnityEditor.EditorPrefs.GetBool(SkipIntroPrefKey, false);
#else
        public static bool AutoBootstrapEnabled => false;
        public static bool SkipIntroInEditor => false;
#endif

        // Unity Test Runner creates a temporary "InitTestScene..." scene for isolated PlayMode tests.
        public static bool IsTestRunnerScene =>
            SceneManager.GetActiveScene().name.StartsWith("InitTestScene", StringComparison.Ordinal);

        // Pressing Play on a level or intro scene in the Editor, instead of starting from Scene_Bootstrap like a build.
        public static bool IsDirectPlayScene => Application.isEditor &&
            SceneManager.GetActiveScene().name != BootstrapSceneName;

        public static GameObject EnsureCoreServices()
        {
            var existing = NetworkManager.main ? NetworkManager.main : UnityEngine.Object.FindAnyObjectByType<NetworkManager>();
            if (existing)
            {
                UnityEngine.Object.DontDestroyOnLoad(existing.transform.root.gameObject);
                return existing.transform.root.gameObject;
            }

            var prefab = Resources.Load<GameObject>(CoreServicesPrefabPath);
            if (!prefab)
                throw new InvalidOperationException($"Missing Resources/{CoreServicesPrefabPath}.");
            var instance = UnityEngine.Object.Instantiate(prefab);
            instance.name = "[CORE_SERVICES_RUNTIME]";
            UnityEngine.Object.DontDestroyOnLoad(instance);
            return instance;
        }
    }
}
