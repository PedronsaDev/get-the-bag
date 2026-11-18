using System.Collections.Generic;
using NUnit.Framework;
using Project.Definitions.Loot;
using UnityEditor;
using UnityEngine;

namespace Project.Match.Tests
{
public class BagLoopTests
{
    [Test]
    public void Payout_IsSplitEvenlyBetweenExtractedPlayers()
    {
        var payout = RaidPayout.Calculate(10000, 2, stealth: false, civilianKills: 0, 20, 500);

        Assert.AreEqual(10000, payout.CrewPayout);
        Assert.AreEqual(5000, payout.Share);
    }

    [Test]
    public void Payout_AppliesStealthBonusAndPenaltyToTheWholeHaul()
    {
        var payout = RaidPayout.Calculate(10000, 2, stealth: true, civilianKills: 2, 20, 500);

        Assert.AreEqual(2000, payout.StealthBonus);
        Assert.AreEqual(1000, payout.CivilianPenalty);
        Assert.AreEqual(11000, payout.CrewPayout);
        Assert.AreEqual(5500, payout.Share);
    }

    [Test]
    public void Payout_IsZeroWhenNobodyExtracts()
    {
        var payout = RaidPayout.Calculate(10000, 0, stealth: true, civilianKills: 0, 20, 500);

        Assert.AreEqual(0, payout.CrewPayout);
        Assert.AreEqual(0, payout.Share);
    }

    [Test]
    public void Payout_NeverGoesBelowZero()
    {
        var payout = RaidPayout.Calculate(300, 1, stealth: false, civilianKills: 4, 20, 500);

        Assert.AreEqual(0, payout.CrewPayout);
    }

    [Test]
    public void Merge_StacksTheSameItemAndKeepsTotalDamage()
    {
        var items = new List<DuffleBagItemEntry> { new("painting", 1, 0.5f) };

        DuffleBagItems.Merge(items, new DuffleBagItemEntry("PAINTING", 1));

        Assert.AreEqual(1, items.Count);
        Assert.AreEqual(2, items[0].Quantity);
        Assert.AreEqual(0.25f, items[0].Damage, 0.0001f);
    }

    [Test]
    public void Merge_KeepsDifferentItemsApart()
    {
        var items = new List<DuffleBagItemEntry> { new("painting") };

        DuffleBagItems.Merge(items, new DuffleBagItemEntry("gold_bar", 2));

        Assert.AreEqual(2, items.Count);
    }

    [Test]
    public void ValueOf_ScalesWithQuantityAndDamage()
    {
        var definition = CreateLoot(baseValue: 1000);
        try
        {
            Assert.AreEqual(2000, DuffleBagItems.ValueOf(new DuffleBagItemEntry("x", 2), definition));
            Assert.AreEqual(1500, DuffleBagItems.ValueOf(new DuffleBagItemEntry("x", 2, 0.25f), definition));
        }
        finally
        {
            Object.DestroyImmediate(definition);
        }
    }

    private static LootDefinition CreateLoot(int baseValue)
    {
        var definition = ScriptableObject.CreateInstance<LootDefinition>();
        var serialized = new SerializedObject(definition);
        serialized.FindProperty("_baseValue").intValue = baseValue;
        serialized.ApplyModifiedPropertiesWithoutUndo();
        return definition;
    }
}
}
