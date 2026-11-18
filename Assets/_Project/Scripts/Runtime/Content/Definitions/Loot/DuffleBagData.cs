using System;
using System.Collections.Generic;
using UnityEngine;

namespace Project.Definitions.Loot
{
[Serializable]
public struct DuffleBagItemEntry
{
    public string ItemId;
    public int Quantity;

    public DuffleBagItemEntry(string itemId, int quantity = 1)
    {
        ItemId = itemId;
        Quantity = Mathf.Max(1, quantity);
    }
}

public static class DuffleBagItems
{
    public static void Merge(List<DuffleBagItemEntry> into, DuffleBagItemEntry entry)
    {
        for (int i = 0; i < into.Count; i++)
        {
            if (!string.Equals(into[i].ItemId, entry.ItemId, StringComparison.OrdinalIgnoreCase))
                continue;

            var existing = into[i];
            existing.Quantity += entry.Quantity;
            into[i] = existing;
            return;
        }

        into.Add(entry);
    }

    public static void MergeAll(List<DuffleBagItemEntry> into, IReadOnlyList<DuffleBagItemEntry> entries)
    {
        if (entries == null) return;
        for (int i = 0; i < entries.Count; i++) Merge(into, entries[i]);
    }
}

[Serializable]
public struct DuffleBagSnapshot
{
    public float TotalWeight;
    public int TotalValue;
    public List<DuffleBagItemEntry> Items;

    public static DuffleBagSnapshot Empty => new()
    {
        TotalWeight = 0f,
        TotalValue = 0,
        Items = new List<DuffleBagItemEntry>()
    };

    public readonly bool IsEmpty => Items == null || Items.Count == 0;

    public DuffleBagSnapshot(List<DuffleBagItemEntry> items, float totalWeight, int totalValue)
    {
        Items = items != null ? new List<DuffleBagItemEntry>(items) : new List<DuffleBagItemEntry>();
        TotalWeight = totalWeight;
        TotalValue = totalValue;
    }
}
}
