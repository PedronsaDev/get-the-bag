using System;
using Project.Core.Persistence;
using Project.Logging;
using Project.Persistence;
using UnityEngine;

namespace Project.Player.Profile
{
public class PlayerProfileManager : MonoBehaviour, IDataPersistence
{
    public const string DefaultPlayerName = "PLAYER_NAME";

    public static PlayerProfileManager Instance { get; private set; }

    [Header("Profile Limits")]
    [SerializeField, Min(1)] private int _maxScrip = 999999;

    public string Name { get; private set; } = DefaultPlayerName;
    public int Scrip { get; private set; }

    public event Action<string> OnNameChanged;
    public event Action<int, int> OnScripChanged;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        Instance = null;
    }

    private void Awake()
    {
        if (Instance && Instance != this)
        {
            AppLog.LogWarning(LogChannel.Player,
                "[PlayerProfileManager] Duplicate instance detected. Destroying duplicate.", this);
            Destroy(gameObject);
            return;
        }

        Instance = this;
    }

    private void OnEnable()
    {
        if (DataPersistenceManager.Instance)
            DataPersistenceManager.Instance.Register(this);
    }

    private void OnDisable()
    {
        if (DataPersistenceManager.HasInstance)
            DataPersistenceManager.Instance.Unregister(this);
    }

    private void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
    }

    public void LoadData(GameData data)
    {
        if (data?.Player == null)
            return;

        Name = string.IsNullOrWhiteSpace(data.Player.Name) ? DefaultPlayerName : data.Player.Name;
        Scrip = Mathf.Clamp(data.Player.Scrip, 0, _maxScrip);

        OnNameChanged?.Invoke(Name);
        OnScripChanged?.Invoke(Scrip, 0);
    }

    public void SaveData(GameData data)
    {
        if (data?.Player == null)
            return;

        data.Player.Name = Name;
        data.Player.Scrip = Scrip;
    }

    public void ChangePlayerName(string newName)
    {
        if (string.IsNullOrWhiteSpace(newName))
        {
            AppLog.LogWarning(LogChannel.Player,
                "[PlayerProfileManager] Attempted to set player name to an empty or whitespace string.", this);
            return;
        }

        Name = newName.Trim();
        OnNameChanged?.Invoke(Name);
    }

    public void AddScrip(int amount)
    {
        if (amount <= 0)
            return;

        long sum = (long)Scrip + amount;
        int targetAmount = (int)Math.Min(sum, _maxScrip);
        int delta = targetAmount - Scrip;
        if (delta <= 0)
            return;

        Scrip = targetAmount;
        OnScripChanged?.Invoke(Scrip, delta);
    }
}
}
