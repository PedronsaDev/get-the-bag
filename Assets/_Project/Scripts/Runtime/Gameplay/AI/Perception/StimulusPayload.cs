using UnityEngine;

namespace Project.AI.Perception
{
public enum StimulusType : byte
{
    Sight,
    Sound,
    Damage,
    Tactical
}

public readonly struct StimulusPayload
{
    public readonly StimulusType Type;
    public readonly Vector3 Position;
    public readonly GameObject Source;
    public readonly float Intensity; // Hearing radius / loudness, damage amount, or visual contrast
    public readonly float TimeStamp;
    public readonly bool IsSuppressed;

    public StimulusPayload(
        StimulusType type,
        Vector3 position,
        GameObject source,
        float intensity,
        float timeStamp = -1f,
        bool isSuppressed = false)
    {
        Type = type;
        Position = position;
        Source = source;
        Intensity = intensity;
        TimeStamp = timeStamp >= 0f ? timeStamp : Time.time;
        IsSuppressed = isSuppressed;
    }
}
}
