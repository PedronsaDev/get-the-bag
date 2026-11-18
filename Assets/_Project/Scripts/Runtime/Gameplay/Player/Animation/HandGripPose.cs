using UnityEngine;

namespace Project.Player.Animation
{
// Turns a hand to face given world directions and closes its fingers around a grip, on top of the animated pose.
// Works on any rig: the hand's own finger and knuckle axes are measured from its finger bones.
// Call after the Animator and any IK have posed the arm for the frame.
public sealed class HandGripPose
{
    private const int MaxJointsPerFinger = 3;

    private readonly Transform _hand;
    private readonly Transform[] _fingerJoints;
    private readonly Transform[] _thumbJoints;
    private readonly Quaternion _handToFingerFrame;
    private readonly Vector3 _localFingerAxis;
    private readonly Vector3 _localKnuckleAxis;

    // Clips that don't key the fingers leave last frame's curl in place, so it is undone before curling again.
    private readonly Quaternion[] _fingerBase;
    private readonly Quaternion[] _fingerWritten;
    private readonly Quaternion[] _thumbBase;
    private readonly Quaternion[] _thumbWritten;
    private bool _hasWritten;

    private HandGripPose(Transform hand, Transform[] fingerJoints, Transform[] thumbJoints, Vector3 localFinger, Vector3 localKnuckle)
    {
        _hand = hand;
        _fingerJoints = fingerJoints;
        _thumbJoints = thumbJoints;
        _localFingerAxis = localFinger;
        _localKnuckleAxis = localKnuckle;
        _handToFingerFrame = Quaternion.Inverse(Quaternion.LookRotation(localFinger, localKnuckle));
        _fingerBase = new Quaternion[fingerJoints.Length];
        _fingerWritten = new Quaternion[fingerJoints.Length];
        _thumbBase = new Quaternion[thumbJoints.Length];
        _thumbWritten = new Quaternion[thumbJoints.Length];
    }

    public static HandGripPose Create(Transform hand, Transform index, Transform middle, Transform ring, Transform little, Transform thumb)
    {
        if (!hand || !index || !middle || !little) return null;

        Vector3 knuckles = (index.position + middle.position + little.position + (ring ? ring.position : middle.position)) * 0.25f;
        Vector3 localFinger = hand.InverseTransformDirection(knuckles - hand.position);
        Vector3 localKnuckle = hand.InverseTransformDirection(index.position - little.position);
        localKnuckle = Vector3.ProjectOnPlane(localKnuckle, localFinger);
        if (localFinger.sqrMagnitude < 1e-10f || localKnuckle.sqrMagnitude < 1e-10f) return null;

        var fingers = new Transform[MaxJointsPerFinger * 4];
        int count = 0;
        count = CollectChain(index, fingers, count);
        count = CollectChain(middle, fingers, count);
        count = CollectChain(ring, fingers, count);
        count = CollectChain(little, fingers, count);
        System.Array.Resize(ref fingers, count);

        var thumbJoints = new Transform[MaxJointsPerFinger];
        int thumbCount = CollectChain(thumb, thumbJoints, 0);
        System.Array.Resize(ref thumbJoints, thumbCount);

        return new HandGripPose(hand, fingers, thumbJoints, localFinger.normalized, localKnuckle.normalized);
    }

    private static int CollectChain(Transform root, Transform[] into, int start)
    {
        var joint = root;
        int count = start;
        for (int i = 0; i < MaxJointsPerFinger && joint; i++)
        {
            into[count++] = joint;
            joint = joint.childCount > 0 ? joint.GetChild(0) : null;
        }

        return count;
    }

    // knuckleDirection: the way the index-finger edge of the hand should face.
    public void Apply(Vector3 fingerDirection, Vector3 knuckleDirection, float fingerCurl, float thumbCurl, bool flipPalm, float weight)
    {
        if (weight <= 0f) return;

        CaptureAnimatedPose(_fingerJoints, _fingerBase, _fingerWritten);
        CaptureAnimatedPose(_thumbJoints, _thumbBase, _thumbWritten);

        Quaternion faced = Quaternion.LookRotation(fingerDirection, knuckleDirection) * _handToFingerFrame;
        _hand.rotation = Quaternion.Slerp(_hand.rotation, faced, weight);

        Vector3 finger = _hand.TransformDirection(_localFingerAxis);
        Vector3 knuckle = _hand.TransformDirection(_localKnuckleAxis);
        // For a left hand, the palm faces Cross(pinky-to-index, fingers). flipPalm covers mirrored rigs.
        Vector3 palm = Vector3.Cross(knuckle, finger);
        if (flipPalm) palm = -palm;

        Curl(_fingerJoints, palm, fingerCurl * weight);
        Curl(_thumbJoints, palm, thumbCurl * weight);
        RecordWritten(_fingerJoints, _fingerWritten);
        RecordWritten(_thumbJoints, _thumbWritten);
        _hasWritten = true;
    }

    // Call once when the grip stops being applied.
    public void Release()
    {
        if (!_hasWritten) return;

        RestoreIfUnanimated(_fingerJoints, _fingerBase, _fingerWritten);
        RestoreIfUnanimated(_thumbJoints, _thumbBase, _thumbWritten);
        _hasWritten = false;
    }

    private void CaptureAnimatedPose(Transform[] joints, Quaternion[] baseRotations, Quaternion[] written)
    {
        for (int i = 0; i < joints.Length; i++)
        {
            Quaternion local = joints[i].localRotation;
            if (_hasWritten && local == written[i]) joints[i].localRotation = baseRotations[i];
            else baseRotations[i] = local;
        }
    }

    private static void RecordWritten(Transform[] joints, Quaternion[] written)
    {
        for (int i = 0; i < joints.Length; i++) written[i] = joints[i].localRotation;
    }

    private static void RestoreIfUnanimated(Transform[] joints, Quaternion[] baseRotations, Quaternion[] written)
    {
        for (int i = 0; i < joints.Length; i++)
        {
            if (joints[i].localRotation == written[i]) joints[i].localRotation = baseRotations[i];
        }
    }

    private static void Curl(Transform[] joints, Vector3 palm, float degrees)
    {
        if (Mathf.Abs(degrees) < 0.01f) return;

        for (int i = 0; i < joints.Length; i++)
        {
            var joint = joints[i];
            Vector3 along = joint.childCount > 0
                ? joint.GetChild(0).position - joint.position
                : joint.position - joint.parent.position;
            Vector3 axis = Vector3.Cross(along, palm);
            if (axis.sqrMagnitude < 1e-12f) continue;

            axis.Normalize();
            Vector3 curled = Quaternion.AngleAxis(degrees, axis) * along;
            float sign = Vector3.Dot(curled, palm) >= Vector3.Dot(along, palm) ? 1f : -1f;
            joint.rotation = Quaternion.AngleAxis(sign * degrees, axis) * joint.rotation;
        }
    }
}
}
