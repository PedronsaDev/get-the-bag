using System.Collections.Generic;
using UnityEngine;

namespace Project.AI.Alarm
{
/// <summary>
/// Scene marker placed at street exits / map boundaries where unwatched civilians can bolt to escape the map.
/// If a civilian reaches an escape point while the raid is still in Stealth, it raises <see cref="AlarmReason.CivilianEscaped"/>.
/// </summary>
public class AIEscapePoint : MonoBehaviour
{
    private static readonly List<AIEscapePoint> _all = new(8);

    public static IReadOnlyList<AIEscapePoint> All => _all;
    public Vector3 Position => transform.position;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => _all.Clear();

    private void OnEnable()
    {
        if (!_all.Contains(this))
            _all.Add(this);
    }

    private void OnDisable() => _all.Remove(this);

    public static bool TryFindNearest(Vector3 from, out AIEscapePoint point)
    {
        point = null;
        float nearestSqr = float.MaxValue;
        for (int i = _all.Count - 1; i >= 0; i--)
        {
            var candidate = _all[i];
            if (!candidate)
            {
                _all.RemoveAt(i);
                continue;
            }

            float distSqr = (candidate.Position - from).sqrMagnitude;
            if (distSqr < nearestSqr)
            {
                nearestSqr = distSqr;
                point = candidate;
            }
        }

        return point != null;
    }

#if UNITY_EDITOR
    private void OnDrawGizmos()
    {
        Gizmos.color = Color.cyan;
        Gizmos.DrawWireSphere(transform.position + Vector3.up * 0.5f, 0.45f);
        Gizmos.DrawLine(transform.position, transform.position + Vector3.up * 1.2f);
    }
#endif
}
}
