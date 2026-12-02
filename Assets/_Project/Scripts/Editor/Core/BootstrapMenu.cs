using UnityEditor;

namespace Project.Core.Editor
{
public static class BootstrapMenu
{
    private const string AutoBootstrapMenuPath = "Tools/Core/Auto-Bootstrap On Play";
    private const string SkipIntroMenuPath = "Tools/Core/Skip Intro In Editor";

    [MenuItem(AutoBootstrapMenuPath)]
    private static void ToggleAutoBootstrap()
    {
        bool current = EditorPrefs.GetBool("AutoBootstrap_Enabled", true);
        EditorPrefs.SetBool("AutoBootstrap_Enabled", !current);
    }

    [MenuItem(AutoBootstrapMenuPath, true)]
    private static bool ValidateToggleAutoBootstrap()
    {
        Menu.SetChecked(AutoBootstrapMenuPath, EditorPrefs.GetBool("AutoBootstrap_Enabled", true));
        return true;
    }

    [MenuItem(SkipIntroMenuPath)]
    private static void ToggleSkipIntro()
    {
        bool current = EditorPrefs.GetBool("SkipIntroInEditor", false);
        EditorPrefs.SetBool("SkipIntroInEditor", !current);
    }

    [MenuItem(SkipIntroMenuPath, true)]
    private static bool ValidateToggleSkipIntro()
    {
        Menu.SetChecked(SkipIntroMenuPath, EditorPrefs.GetBool("SkipIntroInEditor", false));
        return true;
    }
}
}
