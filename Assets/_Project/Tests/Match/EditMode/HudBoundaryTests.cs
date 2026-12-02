using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using Project.Core.Input;
using Project.Core.Interaction;
using Project.Core.UI;
using Project.Definitions.Input;
using Project.Match;
using Project.UI.Interaction;
using Project.UI.Loot;
using Project.UI.Match;
using PurrNet;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Project.Match.Tests
{
public class HudBoundaryTests
{
    [TearDown]
    public void TearDown()
    {
        UIBlockerSystem.ClearAll();
    }

    [Test]
    public void RaidResults_TryGetLocalPlayer_OfflineResolvesServerPlayerId()
    {
        var results = new RaidResults
        {
            RunId = 1,
            Outcome = RaidOutcome.Extracted,
            Players = new[]
            {
                new RaidPlayerResult { Player = PlayerID.Server, Extracted = true, Share = 4200 }
            }
        };

        Assert.That(results.TryGetLocalPlayer(out var me), Is.True);
        Assert.That(me.Extracted, Is.True);
        Assert.That(me.Share, Is.EqualTo(4200));
    }

    [Test]
    public void RaidResultsUI_ResetsShownRunIdAcrossSessions_AndBlocksInputWhileVisible()
    {
        var channel = ScriptableObject.CreateInstance<RaidEventChannel>();
        var go = new GameObject("TestRaidResultsUI");
        go.SetActive(false);

        var canvasGroup = go.AddComponent<CanvasGroup>();
        var ui = go.AddComponent<RaidResultsUI>();
        SetPrivateField(ui, "_raidEventChannel", channel);
        SetPrivateField(ui, "_canvasGroup", canvasGroup);

        go.SetActive(true);
        InvokeMethod(ui, "Awake");
        InvokeMethod(ui, "OnEnable");

        var runOne = new RaidResults
        {
            RunId = 1,
            Outcome = RaidOutcome.Extracted,
            Players = new[] { new RaidPlayerResult { Player = PlayerID.Server, Extracted = true, Share = 1000 } }
        };

        try
        {
            channel.RaiseResultsReady(runOne);
            Assert.That(canvasGroup.alpha, Is.EqualTo(1f));
            Assert.That(UIBlockerSystem.IsActionsBlocked, Is.True);
            Assert.That(UIBlockerSystem.IsCursorUnlocked, Is.True);

            // Simulate a new host/raid resetting run counter back to 1.
            channel.RaiseRaidManagerUpdated(null);
            Assert.That(canvasGroup.alpha, Is.EqualTo(0f));
            Assert.That(UIBlockerSystem.HasActiveBlocker, Is.False);

            channel.RaiseResultsReady(runOne);
            Assert.That(canvasGroup.alpha, Is.EqualTo(1f));
            Assert.That(UIBlockerSystem.IsActionsBlocked, Is.True);

            ui.Hide();
            Assert.That(canvasGroup.alpha, Is.EqualTo(0f));
            Assert.That(UIBlockerSystem.HasActiveBlocker, Is.False);
        }
        finally
        {
            InvokeMethod(ui, "OnDisable");
            Object.DestroyImmediate(go);
            Object.DestroyImmediate(channel);
        }
    }

    [Test]
    public void RaidUI_HidesRootContainerWhenRaidManagerDisconnected()
    {
        var channel = ScriptableObject.CreateInstance<RaidEventChannel>();
        var host = new GameObject("TestRaidUI");
        var rootContainer = new GameObject("RootContainer");
        rootContainer.transform.SetParent(host.transform, false);
        rootContainer.SetActive(true);

        host.SetActive(false);
        var ui = host.AddComponent<RaidUI>();
        SetPrivateField(ui, "_raidEventChannel", channel);
        SetPrivateField(ui, "_rootContainer", rootContainer);
        host.SetActive(true);
        InvokeMethod(ui, "OnEnable");

        try
        {
            channel.RaiseStateChanged(RaidState.InRaid);
            Assert.That(rootContainer.activeSelf, Is.True);

            channel.RaiseRaidManagerUpdated(null);
            Assert.That(rootContainer.activeSelf, Is.False);
        }
        finally
        {
            InvokeMethod(ui, "OnDisable");
            Object.DestroyImmediate(host);
            Object.DestroyImmediate(channel);
        }
    }

    [Test]
    public void DuffleBagUI_DisableHidesRootAndResetsThrowBarWithoutCanvasGroup()
    {
        var host = new GameObject("TestDuffleBagUI");
        var root = new GameObject("BagRoot");
        root.transform.SetParent(host.transform, false);
        root.SetActive(true);

        var fillGo = new GameObject("ThrowFill");
        fillGo.transform.SetParent(host.transform, false);
        var fillImage = fillGo.AddComponent<Image>();
        fillImage.fillAmount = 0.75f;

        host.SetActive(false);
        var ui = host.AddComponent<DuffleBagUI>();
        SetPrivateField(ui, "_bagRootContainer", root);
        SetPrivateField(ui, "_throwFillBar", fillImage);
        host.SetActive(true);
        InvokeMethod(ui, "OnEnable");

        try
        {
            InvokeMethod(ui, "OnDisable");
            Assert.That(root.activeSelf, Is.False);
            Assert.That(fillImage.fillAmount, Is.EqualTo(0f));
        }
        finally
        {
            Object.DestroyImmediate(host);
        }
    }

    [Test]
    public void InteractionPromptUI_FormatsDynamicKeyAndDisabledReasonInLegacyTwoSlotFallback()
    {
        var host = new GameObject("TestInteractionPromptUI");
        var root = new GameObject("Root");
        root.transform.SetParent(host.transform, false);

        var pressContainer = new GameObject("PressRow");
        pressContainer.transform.SetParent(root.transform, false);
        var pressText = pressContainer.AddComponent<TextMeshProUGUI>();

        var holdContainer = new GameObject("HoldRow");
        holdContainer.transform.SetParent(root.transform, false);
        var holdText = holdContainer.AddComponent<TextMeshProUGUI>();

        var ui = host.AddComponent<InteractionPromptUI>();
        SetPrivateField(ui, "_rootContainer", root);
        SetPrivateField(ui, "_promptTextContainer", pressContainer);
        SetPrivateField(ui, "_promptText", pressText);
        SetPrivateField(ui, "_holdPromptTextContainer", holdContainer);
        SetPrivateField(ui, "_holdPromptText", holdText);

        InvokeMethod(ui, "Awake");

        try
        {
            var snapshot = new InteractionPromptSnapshot(
                hasTarget: true,
                targetName: "Level Selector",
                subtext: "Job: Bank",
                accentColor: Color.cyan,
                keyDisplayName: "E",
                options: new[]
                {
                    new InteractionOptionSnapshot("select", InteractionTrigger.Press, "Change Level", 0f, true, string.Empty),
                    new InteractionOptionSnapshot("cancel", InteractionTrigger.Hold, "Cancel Job", 1f, false, "Host only")
                },
                activeHoldOptionId: string.Empty,
                holdProgress: 0f);

            ui.ApplyPromptSnapshot(snapshot);

            Assert.That(root.activeSelf, Is.True);
            Assert.That(pressContainer.activeSelf, Is.True);
            Assert.That(holdContainer.activeSelf, Is.True);
            Assert.That(pressText.text, Is.EqualTo("[E] Change Level"));
            Assert.That(holdText.text, Does.Contain("[Hold E] Cancel Job"));
            Assert.That(holdText.text, Does.Contain("(Host only)"));

            ui.ApplyPromptSnapshot(InteractionPromptSnapshot.Empty);
            Assert.That(root.activeSelf, Is.False);
        }
        finally
        {
            Object.DestroyImmediate(host);
        }
    }

    [Test]
    public void InputGlyphLibrary_ResolvesControlPathsOutlinesAliasesAndDeviceFallback()
    {
        var tex = new Texture2D(4, 4);
        var fSprite = Sprite.Create(tex, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f));
        var fOutline = Sprite.Create(tex, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f));
        var ctrlSprite = Sprite.Create(tex, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f));
        var xboxY = Sprite.Create(tex, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f));
        var psTri = Sprite.Create(tex, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f));

        var library = ScriptableObject.CreateInstance<InputGlyphLibrary>();
        library.SetEntries(new List<InputGlyphEntry>
        {
            new() { ControlPath = "<Keyboard>/f", DeviceFamily = InputDeviceFamily.KeyboardMouse, Sprite = fSprite, OutlineSprite = fOutline },
            new() { ControlPath = "<Keyboard>/leftCtrl", DeviceFamily = InputDeviceFamily.KeyboardMouse, Sprite = ctrlSprite },
            new() { ControlPath = "<Gamepad>/buttonNorth", DeviceFamily = InputDeviceFamily.Xbox, Sprite = xboxY },
            new() { ControlPath = "<Gamepad>/buttonNorth", DeviceFamily = InputDeviceFamily.PlayStation, Sprite = psTri },
            new() { ControlPath = "<Gamepad>/leftShoulder", DeviceFamily = InputDeviceFamily.Xbox, Sprite = xboxY }
        });

        try
        {
            Assert.That(library.TryGetSprite("<Keyboard>/F", InputDeviceFamily.KeyboardMouse, out var gotF), Is.True);
            Assert.That(gotF, Is.EqualTo(fSprite));

            Assert.That(library.TryGetSprite("<Keyboard>/f", InputDeviceFamily.KeyboardMouse, out var gotFOutline, preferOutline: true), Is.True);
            Assert.That(gotFOutline, Is.EqualTo(fOutline));

            Assert.That(library.TryGetSprite("<Keyboard>/ctrl", InputDeviceFamily.KeyboardMouse, out var gotCtrl), Is.True);
            Assert.That(gotCtrl, Is.EqualTo(ctrlSprite));

            Assert.That(library.TryGetSprite("<Gamepad>/buttonNorth", InputDeviceFamily.PlayStation, out var gotPs), Is.True);
            Assert.That(gotPs, Is.EqualTo(psTri));

            // PlayStation missing leftShoulder falls back cleanly to Xbox sprite.
            Assert.That(library.TryGetSprite("<Gamepad>/leftShoulder", InputDeviceFamily.PlayStation, out var gotFallback), Is.True);
            Assert.That(gotFallback, Is.EqualTo(xboxY));
        }
        finally
        {
            Object.DestroyImmediate(library);
            Object.DestroyImmediate(fSprite);
            Object.DestroyImmediate(fOutline);
            Object.DestroyImmediate(ctrlSprite);
            Object.DestroyImmediate(xboxY);
            Object.DestroyImmediate(psTri);
            Object.DestroyImmediate(tex);
        }
    }

    [Test]
    public void InteractionPromptUI_ShowsDedicatedKeyImageAndVerbOnlyText_AndFallsBackWhenUnmapped()
    {
        var tex = new Texture2D(4, 4);
        var fSprite = Sprite.Create(tex, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f));
        var library = ScriptableObject.CreateInstance<InputGlyphLibrary>();
        library.SetEntries(new List<InputGlyphEntry>
        {
            new() { ControlPath = "<Keyboard>/f", DeviceFamily = InputDeviceFamily.KeyboardMouse, Sprite = fSprite }
        });

        var host = new GameObject("TestInteractionPromptUIWithIcon");
        var root = new GameObject("Root");
        root.transform.SetParent(host.transform, false);

        var pressContainer = new GameObject("PressRow");
        pressContainer.transform.SetParent(root.transform, false);
        var pressText = pressContainer.AddComponent<TextMeshProUGUI>();
        var iconGo = new GameObject("PressKeyIcon");
        iconGo.transform.SetParent(pressContainer.transform, false);
        var pressIcon = iconGo.AddComponent<Image>();

        var ui = host.AddComponent<InteractionPromptUI>();
        SetPrivateField(ui, "_rootContainer", root);
        SetPrivateField(ui, "_promptTextContainer", pressContainer);
        SetPrivateField(ui, "_promptText", pressText);
        SetPrivateField(ui, "_pressKeyIcon", pressIcon);
        SetPrivateField(ui, "_glyphLibrary", library);
        InvokeMethod(ui, "Awake");

        try
        {
            // Mapped key (<Keyboard>/f) -> displays Sprite icon and clean verb without "[F]".
            var mappedSnapshot = new InteractionPromptSnapshot(
                hasTarget: true,
                targetName: "Gold Bar",
                subtext: "$1,500",
                accentColor: Color.cyan,
                inputPrompt: new InputControlPrompt("F", "<Keyboard>/f", InputDeviceFamily.KeyboardMouse),
                options: new[] { new InteractionOptionSnapshot("stow", InteractionTrigger.Press, "Stow Gold Bar", 0f, true, string.Empty) },
                activeHoldOptionId: string.Empty,
                holdProgress: 0f);

            ui.ApplyPromptSnapshot(mappedSnapshot);
            Assert.That(pressIcon.gameObject.activeSelf, Is.True);
            Assert.That(pressIcon.sprite, Is.EqualTo(fSprite));
            Assert.That(pressText.text, Is.EqualTo("Stow Gold Bar"));

            // Unmapped key (<Keyboard>/k) -> hides icon and falls back cleanly to "[K] Stow Gold Bar".
            var unmappedSnapshot = new InteractionPromptSnapshot(
                hasTarget: true,
                targetName: "Gold Bar",
                subtext: "$1,500",
                accentColor: Color.cyan,
                inputPrompt: new InputControlPrompt("K", "<Keyboard>/k", InputDeviceFamily.KeyboardMouse),
                options: new[] { new InteractionOptionSnapshot("stow", InteractionTrigger.Press, "Stow Gold Bar", 0f, true, string.Empty) },
                activeHoldOptionId: string.Empty,
                holdProgress: 0f);

            ui.ApplyPromptSnapshot(unmappedSnapshot);
            Assert.That(pressIcon.gameObject.activeSelf, Is.False);
            Assert.That(pressText.text, Is.EqualTo("[K] Stow Gold Bar"));
        }
        finally
        {
            Object.DestroyImmediate(host);
            Object.DestroyImmediate(library);
            Object.DestroyImmediate(fSprite);
            Object.DestroyImmediate(tex);
        }
    }

    private static void SetPrivateField(object target, string fieldName, object value)
    {
        var field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.That(field, Is.Not.Null, $"Expected field '{fieldName}' on {target.GetType().Name}.");
        field.SetValue(target, value);
    }

    private static void InvokeMethod(object target, string methodName)
    {
        var method = target.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        Assert.That(method, Is.Not.Null, $"Expected method '{methodName}' on {target.GetType().Name}.");
        method.Invoke(target, null);
    }
}
}
