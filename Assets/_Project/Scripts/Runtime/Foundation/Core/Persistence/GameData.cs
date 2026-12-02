using System;

namespace Project.Core.Persistence
{
[Serializable]
public class PlayerProfileSaveData
{
    public string Name = "PLAYER_NAME";
    public int Scrip;
}

[Serializable]
public class SettingsSaveData
{
    public float MasterVolume = 1f;
    public float MusicVolume = 0.8f;
    public float SfxVolume = 1f;
    public float MouseSensitivity = 1f;
    public bool InvertY = false;
}

[Serializable]
public class GameData
{
    public long LastUpdated;
    public PlayerProfileSaveData Player = new();
    public SettingsSaveData Settings = new();
}
}
