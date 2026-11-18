using UnityEngine;

namespace Project.Player.Animation
{
// Analytic two-bone IK applied straight to transforms, for rigs without an Animation Rigging setup.
// Call after the Animator has written the pose for the frame.
public static class TwoBoneIK
{
    public static void Solve(Transform upper, Transform lower, Transform end, Vector3 target, Vector3 bendHint, float weight)
    {
        if (weight <= 0f) return;

        Vector3 shoulder = upper.position;
        float upperLength = Vector3.Distance(shoulder, lower.position);
        float lowerLength = Vector3.Distance(lower.position, end.position);
        if (upperLength < 0.0001f || lowerLength < 0.0001f) return;

        Vector3 toTarget = target - shoulder;
        float reach = Mathf.Clamp(toTarget.magnitude, 0.001f, (upperLength + lowerLength) * 0.999f);
        Vector3 direction = toTarget.sqrMagnitude > 0f ? toTarget.normalized : upper.forward;

        Vector3 bend = Vector3.ProjectOnPlane(bendHint, direction);
        if (bend.sqrMagnitude < 0.0001f) bend = Vector3.ProjectOnPlane(lower.position - shoulder, direction);
        bend.Normalize();

        // Law of cosines: angle at the shoulder between the reach line and the upper bone.
        float cosShoulder = Mathf.Clamp(
            (upperLength * upperLength + reach * reach - lowerLength * lowerLength) / (2f * upperLength * reach), -1f, 1f);
        float sinShoulder = Mathf.Sqrt(1f - cosShoulder * cosShoulder);
        Vector3 elbow = shoulder + direction * (upperLength * cosShoulder) + bend * (upperLength * sinShoulder);
        Vector3 hand = shoulder + direction * reach;

        Quaternion upperSolved = Quaternion.FromToRotation(lower.position - shoulder, elbow - shoulder) * upper.rotation;
        upper.rotation = Quaternion.Slerp(upper.rotation, upperSolved, weight);

        Vector3 elbowNow = lower.position;
        Quaternion lowerSolved = Quaternion.FromToRotation(end.position - elbowNow, hand - elbowNow) * lower.rotation;
        lower.rotation = Quaternion.Slerp(lower.rotation, lowerSolved, weight);
    }
}
}
