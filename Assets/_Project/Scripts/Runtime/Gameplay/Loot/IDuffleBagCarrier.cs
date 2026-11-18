using System.Collections.Generic;
using Project.Definitions.Loot;
using UnityEngine;

namespace Project.Loot
{
// Methods that change contents are server-only.
public interface IDuffleBagCarrier
{
    // Loot can only be stowed into the back bag.
    bool HasBag { get; }
    bool HasHandBag { get; }
    bool CanTakeBag { get; }

    float CurrentWeight { get; }
    float MaxCapacityKg { get; }
    int CurrentValue { get; }
    int CarriedValue { get; }
    IReadOnlyList<DuffleBagItemEntry> StowedItems { get; }
    Vector3 CatchPoint { get; }
    Vector3 FacingDirection { get; }

    void EquipBag(DuffleBagSnapshot snapshot);
    bool TryTakeBag(DuffleBagSnapshot snapshot);
    bool TryStowItem(LootDefinition item);
    void CopyCarriedItems(List<DuffleBagItemEntry> into);
    void ClearBagContents();
}
}
