namespace Project.Definitions.Items
{
// Names of the marker transforms an item model may contain. Tools find them by name anywhere in the model.
public static class ItemMarkers
{
    // Points down the sight line, +Z toward the target. Used to calibrate first-person ADS.
    public const string Sight = "Sight";
}
}
