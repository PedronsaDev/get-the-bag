using System.IO;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Project.Core.Editor
{
// Steam refuses to start a game that was not launched by Steam unless steam_appid.txt sits next to the exe.
// Copies the project's file into standalone builds. Not needed once the game ships through Steam with its own app id.
public class SteamAppIdBuildStep : IPostprocessBuildWithReport
{
    private const string FileName = "steam_appid.txt";

    public int callbackOrder => 0;

    public void OnPostprocessBuild(BuildReport report)
    {
        string source = Path.Combine(Directory.GetParent(Application.dataPath)!.FullName, FileName);
        if (!File.Exists(source)) return;

        string buildFolder = Path.GetDirectoryName(report.summary.outputPath);
        if (string.IsNullOrEmpty(buildFolder)) return;

        File.Copy(source, Path.Combine(buildFolder, FileName), overwrite: true);
    }
}
}
