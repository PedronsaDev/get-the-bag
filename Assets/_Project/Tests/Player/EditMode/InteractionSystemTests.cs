using System.Collections.Generic;
using NUnit.Framework;
using Project.Core.Interaction;
using Project.Player.Interaction;
using UnityEngine;

namespace Project.Player.Tests
{
public class InteractionSystemTests
{
    [Test]
    public void InputResolver_PressOnly_ExecutesImmediatelyAndReportsDeniedWhenDisabled()
    {
        var resolver = new InteractionInputResolver();
        var enabledOptions = new List<InteractionOption>
        {
            InteractionOption.Press("stow", "Stow Gold Bar", isEnabled: true)
        };

        var result = resolver.Step(enabledOptions, pressed: true, held: true, deltaTime: 0.016f);
        Assert.That(result.Executed, Is.True);
        Assert.That(result.Option.Id, Is.EqualTo("stow"));
        Assert.That(resolver.IsHolding, Is.False);

        var disabledOptions = new List<InteractionOption>
        {
            InteractionOption.Press("stow", "Stow Gold Bar", isEnabled: false, disabledReason: "Bag Full")
        };

        var denied = resolver.Step(disabledOptions, pressed: true, held: true, deltaTime: 0.016f);
        Assert.That(denied.Executed, Is.False);
        Assert.That(denied.Denied, Is.True);
        Assert.That(denied.DeniedReason, Is.EqualTo("Bag Full"));
    }

    [Test]
    public void InputResolver_HoldOnly_StartsProgressesCompletes_AndCancelsOnRelease()
    {
        var resolver = new InteractionInputResolver();
        var options = new List<InteractionOption>
        {
            InteractionOption.Hold("revive", "Revive", holdDuration: 1.0f, holdPolicy: InteractionHoldPolicy.AllowLook)
        };

        var start = resolver.Step(options, pressed: true, held: true, deltaTime: 0.25f);
        Assert.That(start.HoldStarted, Is.True);
        Assert.That(start.HoldProgress, Is.EqualTo(0.25f).Within(0.001f));
        Assert.That(resolver.IsHolding, Is.True);
        Assert.That(resolver.ActiveHoldOption.HoldPolicy.AllowLookAround, Is.True);

        var mid = resolver.Step(options, pressed: false, held: true, deltaTime: 0.25f);
        Assert.That(mid.HoldStarted, Is.False);
        Assert.That(mid.HoldProgress, Is.EqualTo(0.50f).Within(0.001f));

        // Release early cancels cleanly
        var cancel = resolver.Step(options, pressed: false, held: false, deltaTime: 0.016f);
        Assert.That(cancel.HoldCancelled, Is.True);
        Assert.That(cancel.HoldProgress, Is.EqualTo(0f));
        Assert.That(resolver.IsHolding, Is.False);

        // Fresh hold runs to completion
        resolver.Step(options, pressed: true, held: true, deltaTime: 0.4f);
        var complete = resolver.Step(options, pressed: false, held: true, deltaTime: 0.65f);
        Assert.That(complete.Executed, Is.True);
        Assert.That(complete.Option.Id, Is.EqualTo("revive"));
        Assert.That(resolver.IsHolding, Is.False);
    }

    [Test]
    public void InputResolver_DualPressAndHold_QuickTapRunsPress_LongHoldRunsHoldWithoutTap()
    {
        var resolver = new InteractionInputResolver();
        var options = new List<InteractionOption>
        {
            InteractionOption.Press("select", "Change Level"),
            InteractionOption.Hold("cancel", "Cancel Job", holdDuration: 0.6f)
        };

        // 1. Quick tap (< DualTapGraceSeconds): does not flash HoldStarted; executes Press on release.
        var down = resolver.Step(options, pressed: true, held: true, deltaTime: 0.016f);
        Assert.That(down.HoldStarted, Is.False);
        Assert.That(down.Executed, Is.False);

        var holdBrief = resolver.Step(options, pressed: false, held: true, deltaTime: 0.05f);
        Assert.That(holdBrief.HoldStarted, Is.False);

        var releaseTap = resolver.Step(options, pressed: false, held: false, deltaTime: 0.016f);
        Assert.That(releaseTap.Executed, Is.True);
        Assert.That(releaseTap.Option.Id, Is.EqualTo("select"));

        // 2. Sustained hold past grace window commits to Hold and executes Hold at completion.
        resolver.Step(options, pressed: true, held: true, deltaTime: 0.016f);
        var commitHold = resolver.Step(options, pressed: false, held: true, deltaTime: 0.20f);
        Assert.That(commitHold.HoldStarted, Is.True);
        Assert.That(commitHold.Option.Id, Is.EqualTo("cancel"));

        var finishHold = resolver.Step(options, pressed: false, held: true, deltaTime: 0.45f);
        Assert.That(finishHold.Executed, Is.True);
        Assert.That(finishHold.Option.Id, Is.EqualTo("cancel"));
    }

    [Test]
    public void InputResolver_DualWhenHoldDisabled_PressExecutesImmediatelyWithZeroDelay()
    {
        var resolver = new InteractionInputResolver();
        var options = new List<InteractionOption>
        {
            InteractionOption.Press("select", "Select Level", isEnabled: true),
            InteractionOption.Hold("cancel", "Cancel Job", holdDuration: 1.0f, isEnabled: false, disabledReason: "No job")
        };

        var result = resolver.Step(options, pressed: true, held: true, deltaTime: 0.016f);
        Assert.That(result.Executed, Is.True);
        Assert.That(result.Option.Id, Is.EqualTo("select"));
    }

    [Test]
    public void InteractionScanner_Scoring_PrioritizesCriticalDownedOverLoot_AndDirectLootOverOffAxisBag()
    {
        float directNormalLoot = InteractionScanner.ComputeCandidateScore(
            InteractionPriority.Normal, isDirectRayHit: true, angleDegrees: 0f, distance: 1.5f, effectiveMaxRange: 3.5f);

        float assistCriticalRevive = InteractionScanner.ComputeCandidateScore(
            InteractionPriority.Critical, isDirectRayHit: false, angleDegrees: 15f, distance: 1.5f, effectiveMaxRange: 3.5f);

        float assistHighBagOffAxis = InteractionScanner.ComputeCandidateScore(
            InteractionPriority.High, isDirectRayHit: false, angleDegrees: 15f, distance: 1.5f, effectiveMaxRange: 3.5f);

        float assistNormalLootOffAxis = InteractionScanner.ComputeCandidateScore(
            InteractionPriority.Normal, isDirectRayHit: false, angleDegrees: 15f, distance: 1.5f, effectiveMaxRange: 3.5f);

        // Critical revive beats a directly aimed loose loot item overlapping it.
        Assert.That(assistCriticalRevive, Is.GreaterThan(directNormalLoot));

        // Intentionally aiming directly at Normal loot still beats an off-axis High bag.
        Assert.That(directNormalLoot, Is.GreaterThan(assistHighBagOffAxis));

        // When neither is directly hit, High bag beats Normal loot at the same angle/distance.
        Assert.That(assistHighBagOffAxis, Is.GreaterThan(assistNormalLootOffAxis));
    }

    [Test]
    public void OptionSnapshot_FormatsDynamicKeyAndStripsLegacyBrackets()
    {
        var legacyPress = new InteractionOptionSnapshot(InteractionOption.Press("toggle", "[F] Turn Off"));
        var legacyHold = new InteractionOptionSnapshot(InteractionOption.Hold("revive", "[Hold F] Revive", 3.5f));

        Assert.That(legacyPress.Label, Is.EqualTo("Turn Off"));
        Assert.That(legacyPress.FormatPrompt("F"), Is.EqualTo("[F] Turn Off"));
        Assert.That(legacyPress.FormatPrompt("Y"), Is.EqualTo("[Y] Turn Off"));

        Assert.That(legacyHold.Label, Is.EqualTo("Revive"));
        Assert.That(legacyHold.FormatPrompt("F"), Is.EqualTo("[Hold F] Revive"));
        Assert.That(legacyHold.FormatPrompt("E"), Is.EqualTo("[Hold E] Revive"));
    }

    [Test]
    public void SimpleInteractable_PopulatesAndExecutesConfiguredAction()
    {
        var go = new GameObject("TestSimpleInteractable");
        try
        {
            var interactable = go.AddComponent<SimpleInteractable>();
            var options = new List<InteractionOption>();
            var context = new InteractionContext(null, go, go.transform, 1f);

            interactable.PopulateOptions(context, options);
            Assert.That(options.Count, Is.EqualTo(1));
            Assert.That(options[0].Trigger, Is.EqualTo(InteractionTrigger.Press));
            Assert.That(options[0].IsEnabled, Is.True);

            interactable.InteractionEnabled = false;
            options.Clear();
            interactable.PopulateOptions(context, options);
            Assert.That(options[0].IsEnabled, Is.False);
            Assert.That(options[0].DisabledReason, Is.Not.Empty);
        }
        finally
        {
            Object.DestroyImmediate(go);
        }
    }
}
}
