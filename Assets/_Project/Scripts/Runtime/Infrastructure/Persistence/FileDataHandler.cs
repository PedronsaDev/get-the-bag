using System;
using System.IO;
using System.Threading;
using Cysharp.Threading.Tasks;
using Project.Core.Persistence;
using Project.Logging;
using UnityEngine;

namespace Project.Persistence
{
public class FileDataHandler
{
    private const string BackupExtension = ".bak";
    private const string TempExtension = ".tmp";

    private readonly string _dataDirPath;
    private readonly string _fullPath;
    private readonly string _backupPath;
    private readonly object _ioLock = new();

    private long _lastWrittenVersion;

    public string SaveFilePath => _fullPath;
    public string BackupFilePath => _backupPath;

    public FileDataHandler(string dataDirPath, string dataFileName)
    {
        _dataDirPath = dataDirPath;
        _fullPath = Path.Combine(dataDirPath, dataFileName);
        _backupPath = _fullPath + BackupExtension;
    }

    public static string Serialize(GameData data)
    {
        if (data == null)
            throw new ArgumentNullException(nameof(data));

        return JsonUtility.ToJson(data, true);
    }

    public GameData Load(bool allowRestoreFromBackup = true)
    {
        lock (_ioLock)
        {
            if (File.Exists(_fullPath))
            {
                if (TryReadAndDeserialize(_fullPath, out GameData loadedData, out Exception error))
                    return loadedData;

                if (!allowRestoreFromBackup)
                {
                    AppLog.LogError(LogChannel.Persistence,
                        $"[FileDataHandler] Error loading save file '{_fullPath}' (backup restore disabled): {error?.Message}");
                    return null;
                }

                AppLog.LogWarning(LogChannel.Persistence,
                    $"[FileDataHandler] Save file '{_fullPath}' is unreadable ({error?.Message}). Attempting backup restore.");
                return TryRestoreFromBackup();
            }

            if (allowRestoreFromBackup && File.Exists(_backupPath))
            {
                AppLog.LogWarning(LogChannel.Persistence,
                    $"[FileDataHandler] Primary save file '{_fullPath}' missing. Attempting backup restore.");
                return TryRestoreFromBackup();
            }

            return null;
        }
    }

    public bool Save(GameData data, long version = 0)
    {
        if (data == null)
        {
            AppLog.LogWarning(LogChannel.Persistence, "[FileDataHandler] Tried to save null GameData.");
            return false;
        }

        return SaveSerialized(Serialize(data), version);
    }

    public UniTask<bool> SaveAsync(GameData data, long version = 0, CancellationToken cancellationToken = default)
    {
        if (data == null)
        {
            AppLog.LogWarning(LogChannel.Persistence, "[FileDataHandler] Tried to save null GameData.");
            return UniTask.FromResult(false);
        }

        string json = Serialize(data);
        return SaveSerializedAsync(json, version, cancellationToken);
    }

    public UniTask<bool> SaveSerializedAsync(string json, long version = 0, CancellationToken cancellationToken = default)
    {
        return UniTask.RunOnThreadPool(() => SaveSerialized(json, version), cancellationToken: cancellationToken);
    }

    public bool SaveSerialized(string json, long version = 0)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            AppLog.LogWarning(LogChannel.Persistence, "[FileDataHandler] Tried to save empty serialized data.");
            return false;
        }

        lock (_ioLock)
        {
            if (version > 0 && version < _lastWrittenVersion)
                return false;

            string tempPath = _fullPath + TempExtension;
            string backupTempPath = _backupPath + TempExtension;

            try
            {
                Directory.CreateDirectory(_dataDirPath);
                File.WriteAllText(tempPath, json);

                // Verify the freshly written temp file directly; never roll back during save verification.
                if (!TryReadAndDeserialize(tempPath, out _, out Exception verifyError))
                {
                    throw new IOException(
                        $"Temp save file failed verification before commit: {verifyError?.Message}", verifyError);
                }

                if (File.Exists(_fullPath))
                {
                    File.Replace(tempPath, _fullPath, _backupPath, ignoreMetadataErrors: true);
                }
                else
                {
                    File.Move(tempPath, _fullPath);
                }

                // Refresh backup atomically so it matches the latest verified save.
                File.Copy(_fullPath, backupTempPath, overwrite: true);
                MoveOrReplace(backupTempPath, _backupPath);

                if (version > _lastWrittenVersion)
                    _lastWrittenVersion = version;

                return true;
            }
            catch (Exception e)
            {
                AppLog.LogError(LogChannel.Persistence,
                    $"[FileDataHandler] Error saving data to '{_fullPath}': {e}");
                return false;
            }
            finally
            {
                TryDeleteQuietly(tempPath);
                TryDeleteQuietly(backupTempPath);
            }
        }
    }

    private GameData TryRestoreFromBackup()
    {
        if (!File.Exists(_backupPath))
        {
            AppLog.LogError(LogChannel.Persistence,
                $"[FileDataHandler] Cannot roll back '{_fullPath}': no backup exists at '{_backupPath}'.");
            return null;
        }

        if (!TryReadAndDeserialize(_backupPath, out GameData backupData, out Exception error))
        {
            AppLog.LogError(LogChannel.Persistence,
                $"[FileDataHandler] Backup file '{_backupPath}' is also unreadable: {error?.Message}");
            return null;
        }

        string tempRestorePath = _fullPath + TempExtension;
        try
        {
            File.Copy(_backupPath, tempRestorePath, overwrite: true);
            MoveOrReplace(tempRestorePath, _fullPath);
            AppLog.LogWarning(LogChannel.Persistence,
                $"[FileDataHandler] Restored primary save from backup '{_backupPath}'.");
            return backupData;
        }
        catch (Exception e)
        {
            AppLog.LogError(LogChannel.Persistence,
                $"[FileDataHandler] Failed to restore backup '{_backupPath}' over '{_fullPath}': {e}");
            return backupData;
        }
        finally
        {
            TryDeleteQuietly(tempRestorePath);
        }
    }

    private static bool TryReadAndDeserialize(string path, out GameData data, out Exception error)
    {
        data = null;
        error = null;

        try
        {
            string json = File.ReadAllText(path);
            if (string.IsNullOrWhiteSpace(json))
            {
                error = new InvalidDataException("Save file is empty.");
                return false;
            }

            data = JsonUtility.FromJson<GameData>(json);
            if (data == null || data.Player == null || data.Settings == null)
            {
                data = null;
                error = new InvalidDataException("Deserialized GameData was null or incomplete.");
                return false;
            }

            return true;
        }
        catch (Exception e)
        {
            data = null;
            error = e;
            return false;
        }
    }

    private static void MoveOrReplace(string sourcePath, string destinationPath)
    {
        if (File.Exists(destinationPath))
            File.Replace(sourcePath, destinationPath, null, ignoreMetadataErrors: true);
        else
            File.Move(sourcePath, destinationPath);
    }

    private static void TryDeleteQuietly(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception)
        {
            // Ignore cleanup failure on temporary files.
        }
    }
}
}
