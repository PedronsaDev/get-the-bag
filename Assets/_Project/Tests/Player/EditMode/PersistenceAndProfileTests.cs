using System;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using NUnit.Framework;
using Project.Core.Persistence;
using Project.Persistence;
using Project.Player.Profile;
using UnityEngine;
using UnityEngine.TestTools;

namespace Project.Player.Tests
{
public class PersistenceAndProfileTests
{
    private string _tempDir;

    [SetUp]
    public void SetUp()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "get-the-bag-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, true);
    }

    [Test]
    public void SaveAndLoad_RoundTripsPlayerAndSettingsData()
    {
        var handler = new FileDataHandler(_tempDir, "game.sav");
        var data = new GameData();
        data.Player.Name = "Dallas";
        data.Player.Scrip = 42500;
        data.Settings.MouseSensitivity = 1.75f;
        data.Settings.InvertY = true;

        Assert.That(handler.Save(data), Is.True);
        Assert.That(File.Exists(handler.SaveFilePath), Is.True);
        Assert.That(File.Exists(handler.BackupFilePath), Is.True);
        Assert.That(File.Exists(handler.SaveFilePath + ".tmp"), Is.False);

        var loaded = handler.Load();
        Assert.That(loaded, Is.Not.Null);
        Assert.That(loaded.Player.Name, Is.EqualTo("Dallas"));
        Assert.That(loaded.Player.Scrip, Is.EqualTo(42500));
        Assert.That(loaded.Settings.MouseSensitivity, Is.EqualTo(1.75f).Within(0.0001f));
        Assert.That(loaded.Settings.InvertY, Is.True);
    }

    [Test]
    public void Load_CorruptPrimaryFile_RestoresFromBackup()
    {
        var handler = new FileDataHandler(_tempDir, "game.sav");
        var original = new GameData();
        original.Player.Name = "Chains";
        original.Player.Scrip = 15000;
        Assert.That(handler.Save(original), Is.True);

        // Corrupt primary save with malformed JSON.
        File.WriteAllText(handler.SaveFilePath, "{corrupt json!!!");

        var loaded = handler.Load();
        Assert.That(loaded, Is.Not.Null);
        Assert.That(loaded.Player.Name, Is.EqualTo("Chains"));
        Assert.That(loaded.Player.Scrip, Is.EqualTo(15000));

        // Primary file should now also be repaired from backup.
        var reloadedWithoutBackup = handler.Load(allowRestoreFromBackup: false);
        Assert.That(reloadedWithoutBackup, Is.Not.Null);
        Assert.That(reloadedWithoutBackup.Player.Scrip, Is.EqualTo(15000));
    }

    [Test]
    public void Load_TruncatedEmptyPrimaryFile_RestoresFromBackup()
    {
        var handler = new FileDataHandler(_tempDir, "game.sav");
        var original = new GameData();
        original.Player.Name = "Wolf";
        original.Player.Scrip = 9999;
        Assert.That(handler.Save(original), Is.True);

        // Simulate power loss leaving an empty 0-byte primary save file.
        File.WriteAllText(handler.SaveFilePath, string.Empty);

        var loaded = handler.Load();
        Assert.That(loaded, Is.Not.Null);
        Assert.That(loaded.Player.Name, Is.EqualTo("Wolf"));
        Assert.That(loaded.Player.Scrip, Is.EqualTo(9999));
    }

    [Test]
    public void SaveSerialized_InvalidJson_DoesNotOverwriteExistingSaveOrBackup()
    {
        var handler = new FileDataHandler(_tempDir, "game.sav");
        var original = new GameData();
        original.Player.Name = "Hoxton";
        original.Player.Scrip = 7777;
        Assert.That(handler.Save(original), Is.True);

        LogAssert.Expect(LogType.Error, new Regex("Error saving data"));
        bool result = handler.SaveSerialized("{broken_write", version: 2);
        Assert.That(result, Is.False);

        var loaded = handler.Load(allowRestoreFromBackup: false);
        Assert.That(loaded, Is.Not.Null);
        Assert.That(loaded.Player.Name, Is.EqualTo("Hoxton"));
        Assert.That(loaded.Player.Scrip, Is.EqualTo(7777));
    }

    [Test]
    public void SaveSerialized_StaleVersion_DoesNotOverwriteNewerSave()
    {
        var handler = new FileDataHandler(_tempDir, "game.sav");

        var newer = new GameData();
        newer.Player.Name = "Latest";
        newer.Player.Scrip = 50000;
        Assert.That(handler.Save(newer, version: 5), Is.True);

        var stale = new GameData();
        stale.Player.Name = "Stale";
        stale.Player.Scrip = 100;
        Assert.That(handler.Save(stale, version: 3), Is.False);

        var loaded = handler.Load(allowRestoreFromBackup: false);
        Assert.That(loaded.Player.Name, Is.EqualTo("Latest"));
        Assert.That(loaded.Player.Scrip, Is.EqualTo(50000));
    }

    [Test]
    public void SaveSerialized_ConcurrentWrites_LeaveValidLatestVersion()
    {
        var handler = new FileDataHandler(_tempDir, "game.sav");
        const int totalSaves = 25;

        var jsons = new string[totalSaves];
        for (int i = 0; i < totalSaves; i++)
        {
            var data = new GameData();
            data.Player.Name = $"Save_{i + 1}";
            data.Player.Scrip = (i + 1) * 100;
            jsons[i] = FileDataHandler.Serialize(data);
        }

        Parallel.For(0, totalSaves, i =>
        {
            handler.SaveSerialized(jsons[i], version: i + 1);
        });

        var loaded = handler.Load(allowRestoreFromBackup: false);
        Assert.That(loaded, Is.Not.Null);
        Assert.That(loaded.Player.Name, Is.EqualTo($"Save_{totalSaves}"));
        Assert.That(loaded.Player.Scrip, Is.EqualTo(totalSaves * 100));
    }

    [Test]
    public void PlayerProfileManager_AddScrip_IgnoresNonPositiveAndClampsOverflow()
    {
        var go = new GameObject("TestProfileManager");
        try
        {
            var manager = go.AddComponent<PlayerProfileManager>();
            int eventTotal = -1;
            int eventDelta = -1;
            manager.OnScripChanged += (total, delta) =>
            {
                eventTotal = total;
                eventDelta = delta;
            };

            manager.AddScrip(0);
            manager.AddScrip(-500);
            Assert.That(manager.Scrip, Is.EqualTo(0));
            Assert.That(eventDelta, Is.EqualTo(-1));

            manager.AddScrip(1000);
            Assert.That(manager.Scrip, Is.EqualTo(1000));
            Assert.That(eventTotal, Is.EqualTo(1000));
            Assert.That(eventDelta, Is.EqualTo(1000));

            manager.AddScrip(int.MaxValue);
            Assert.That(manager.Scrip, Is.EqualTo(999999));
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(go);
        }
    }

    [Test]
    public void PlayerProfileManager_ChangePlayerName_TrimsAndRejectsWhitespace()
    {
        var go = new GameObject("TestProfileManager");
        try
        {
            var manager = go.AddComponent<PlayerProfileManager>();
            string received = null;
            manager.OnNameChanged += name => received = name;

            manager.ChangePlayerName("   ");
            Assert.That(manager.Name, Is.EqualTo(PlayerProfileManager.DefaultPlayerName));
            Assert.That(received, Is.Null);

            manager.ChangePlayerName("  Bain  ");
            Assert.That(manager.Name, Is.EqualTo("Bain"));
            Assert.That(received, Is.EqualTo("Bain"));
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(go);
        }
    }
}
}
