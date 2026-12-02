using System;
using UnityEngine;

namespace Project.UI.Combat
{
/// <summary>
/// One building block of a crosshair: a ring of lines (cross, T, X, chevrons) or a single dot.
/// Angles are in degrees, 0 is straight up and positive turns clockwise.
/// </summary>
[Serializable]
public sealed class CrosshairPart
{
    public enum PartType
    {
        Lines,
        Dot
    }

    public enum DotShape
    {
        Circle,
        Square
    }

    private const int MAX_LINE_COUNT = 12;

    [SerializeField] private PartType _type = PartType.Lines;

    [Header("Lines")]
    [Tooltip("How many lines. Line i points at Start Angle + i * Angle Step.")]
    [SerializeField, Range(1, MAX_LINE_COUNT)] private int _count = 4;
    [SerializeField] private float _startAngle;
    [Tooltip("90 gives a plus sign. Start 90 with 3 lines gives a T. Start 45 with 4 lines gives an X.")]
    [SerializeField] private float _angleStep = 90f;
    [Tooltip("Distance from the center to where each line starts, in canvas pixels.")]
    [SerializeField, Min(0f)] private float _gap = 5f;
    [SerializeField, Min(0.5f)] private float _length = 10f;
    [SerializeField, Min(0.5f)] private float _thickness = 3f;

    [Header("Dot")]
    [SerializeField] private DotShape _dotShape = DotShape.Circle;
    [SerializeField, Min(0.5f)] private float _dotSize = 4f;

    [Header("Behaviour")]
    [Tooltip("How much of the weapon spread pushes this part outward. 0 keeps it fixed.")]
    [SerializeField, Min(0f)] private float _spreadScale = 1f;
    [SerializeField] private bool _useColorOverride;
    [SerializeField] private Color _colorOverride = Color.white;

    public PartType Type => _type;
    public int Count => _count;
    public float StartAngle => _startAngle;
    public float AngleStep => _angleStep;
    public float Gap => _gap;
    public float Length => _length;
    public float Thickness => _thickness;
    public DotShape Shape => _dotShape;
    public float DotSize => _dotSize;
    public float SpreadScale => _spreadScale;
    public bool UseColorOverride => _useColorOverride;
    public Color ColorOverride => _colorOverride;

    public static CrosshairPart CreateCross(float gap, float length, float thickness)
    {
        return new CrosshairPart
        {
            _type = PartType.Lines,
            _count = 4,
            _angleStep = 90f,
            _gap = gap,
            _length = length,
            _thickness = thickness
        };
    }
}
}
