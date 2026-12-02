using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Cysharp.Threading.Tasks;
using Project.Core.Persistence;
using Project.Logging;
using UnityEngine;

namespace Project.Persistence
{
[DefaultExecutionOrder(-1000)]
public class DataPersistenceManager : MonoBehaviour
{
    private static DataPersistenceManager _instance;
    private static bool _isQuitting;

    public static bool HasInstance => _instance && !_isQuitting;

    public static DataPersistenceManager Instance
    {
        get
        {
            if (_isQuitting)
                return null;

            if (!_instance)
            {
                _instance = FindAnyObjectByType<DataPersistenceManager>();
                if (!_instance)
                {
                    if (!Application.isPlaying)
                        return null;

                    var go = new GameObject("[DataPersistenceManager]");
                    _instance = go.AddComponent<DataPersistenceManager>();
                    DontDestroyOnLoad(go);
                }
            }

            return _instance;
        }
    }

    [Header("Debugging")]
    [SerializeField] private bool _disableDataPersistence;
    [SerializeField] private bool _initializeDataIfNull = true;

    [Header("File Storage Config")]
    [SerializeField] private string _fileName = "game.sav";

    private readonly HashSet<IDataPersistence> _persistenceObjects = new();
    private CancellationTokenSource _quitCts;

    private GameData _gameData;
    private FileDataHandler _dataHandler;
    private long _nextSaveVersion;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        _instance = null;
        _isQuitting = false;
    }

    private void Awake()
    {
        if (_instance && _instance != this)
        {
            Destroy(gameObject);
            return;
        }

        _instance = this;
        _quitCts = new CancellationTokenSource();

        Application.quitting -= HandleApplicationQuitting;
        Application.quitting += HandleApplicationQuitting;

        if (_disableDataPersistence)
            AppLog.LogWarning(LogChannel.Persistence, "Data Persistence is currently disabled!", this);

        _dataHandler = new FileDataHandler(Path.Combine(Application.persistentDataPath, "saves"), _fileName);
    }

    // Registered objects receive the data as soon as it loads; ones that register later get it in Register.
    private void Start()
    {
        if (_instance == this)
            LoadGame();
    }

    public void Register(IDataPersistence persistenceObj)
    {
        if (persistenceObj == null)
            return;

        if (_persistenceObjects.Add(persistenceObj) && _gameData != null)
            persistenceObj.LoadData(_gameData);
    }

    public void Unregister(IDataPersistence persistenceObj)
    {
        if (persistenceObj != null)
            _persistenceObjects.Remove(persistenceObj);
    }

    public void NewGame()
    {
        _gameData = new GameData();
    }

    public void LoadGame()
    {
        if (_disableDataPersistence)
            return;

        _gameData = _dataHandler.Load();

        if (_gameData == null && _initializeDataIfNull)
            NewGame();

        if (_gameData == null)
        {
            AppLog.LogWarning(LogChannel.Persistence,
                "[DataPersistenceManager] No save data found. Initialize data before loading.", this);
            return;
        }

        foreach (var persistenceObj in _persistenceObjects)
            persistenceObj.LoadData(_gameData);

        AppLog.Log(LogChannel.Persistence, $"Loaded save file '{_fileName}' successfully.", this);
    }

    public void SaveGame()
    {
        SaveGameAsync().Forget(exception => AppLog.LogException(LogChannel.Persistence, exception, this));
    }

    public async UniTask SaveGameAsync(CancellationToken cancellationToken = default)
    {
        if (_disableDataPersistence || _isQuitting)
            return;

        if (!TryCaptureSaveSnapshot(out string json, out long version))
            return;

        using var linkedCts = _quitCts != null
            ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _quitCts.Token)
            : CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        bool saved = await _dataHandler.SaveSerializedAsync(json, version, linkedCts.Token);
        if (saved)
            AppLog.Log(LogChannel.Persistence, $"Saved '{_fileName}' successfully.", this);
    }

    private static void HandleApplicationQuitting()
    {
        _isQuitting = true;
    }

    private void OnApplicationQuit()
    {
        _isQuitting = true;
        CancelPendingAsyncSaves();
        SaveGameBlocking();
    }

    private void OnDestroy()
    {
        Application.quitting -= HandleApplicationQuitting;
        CancelPendingAsyncSaves();
        _quitCts?.Dispose();
        _quitCts = null;

        if (_instance == this)
            _instance = null;
    }

    public bool HasGameData() => _gameData != null;

    public GameData GetCurrentGameData() => _gameData;

    private bool TryCaptureSaveSnapshot(out string json, out long version)
    {
        json = null;
        version = 0;

        if (_gameData == null)
        {
            AppLog.LogWarning(LogChannel.Persistence,
                "[DataPersistenceManager] No data to save. Initialize data before saving.", this);
            return false;
        }

        foreach (var persistenceObj in _persistenceObjects)
            persistenceObj.SaveData(_gameData);

        _gameData.LastUpdated = DateTime.UtcNow.ToBinary();
        json = FileDataHandler.Serialize(_gameData);
        version = Interlocked.Increment(ref _nextSaveVersion);
        return true;
    }

    private void SaveGameBlocking()
    {
        if (_disableDataPersistence || _dataHandler == null)
            return;

        if (!TryCaptureSaveSnapshot(out string json, out long version))
            return;

        _dataHandler.SaveSerialized(json, version);
    }

    private void CancelPendingAsyncSaves()
    {
        if (_quitCts == null || _quitCts.IsCancellationRequested)
            return;

        try
        {
            _quitCts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Already disposed during shutdown.
        }
    }
}
}
