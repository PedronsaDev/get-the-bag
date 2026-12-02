using System;
using UnityEngine;

namespace Project.Core.Math
{
[Serializable]
public struct SpringSettings
{
    public float Stiffness;
    public float Damping;

    public SpringSettings(float stiffness, float damping)
    {
        Stiffness = stiffness;
        Damping = damping;
    }
}

/// <summary>
/// Closed-form analytical damped harmonic oscillator.
/// Unconditionally stable for any positive deltaTime and allocates zero heap memory.
/// </summary>
public static class DampedSpring
{
    public static void Step(ref float value, ref float velocity, float target,
        float frequency, float dampingRatio, float dt)
    {
        if (!float.IsFinite(dt) || dt <= 0f) return;

        float omega = 2f * Mathf.PI * Mathf.Max(0.01f, frequency);
        ComputeCoefficients(omega, Mathf.Max(0.01f, dampingRatio), dt,
            out float posPos, out float posVel, out float velPos, out float velVel);

        float offset = value - target;
        value = target + offset * posPos + velocity * posVel;
        velocity = offset * velPos + velocity * velVel;
    }

    public static void Step(ref Vector2 value, ref Vector2 velocity, Vector2 target,
        float frequency, float dampingRatio, float dt)
    {
        if (!float.IsFinite(dt) || dt <= 0f) return;

        float omega = 2f * Mathf.PI * Mathf.Max(0.01f, frequency);
        ComputeCoefficients(omega, Mathf.Max(0.01f, dampingRatio), dt,
            out float posPos, out float posVel, out float velPos, out float velVel);

        Vector2 offset = value - target;
        value = target + offset * posPos + velocity * posVel;
        velocity = offset * velPos + velocity * velVel;
    }

    public static void Step(ref Vector3 value, ref Vector3 velocity, Vector3 target,
        float frequency, float dampingRatio, float dt)
    {
        if (!float.IsFinite(dt) || dt <= 0f) return;

        float omega = 2f * Mathf.PI * Mathf.Max(0.01f, frequency);
        ComputeCoefficients(omega, Mathf.Max(0.01f, dampingRatio), dt,
            out float posPos, out float posVel, out float velPos, out float velVel);

        Vector3 offset = value - target;
        value = target + offset * posPos + velocity * posVel;
        velocity = offset * velPos + velocity * velVel;
    }

    public static void StepStiffness(ref float value, ref float velocity, float target,
        float stiffness, float damping, float dt)
    {
        if (!float.IsFinite(dt) || dt <= 0f) return;

        float omega = Mathf.Sqrt(Mathf.Max(0.0001f, stiffness));
        float dampingRatio = Mathf.Max(0.01f, damping / (2f * omega));
        ComputeCoefficients(omega, dampingRatio, dt,
            out float posPos, out float posVel, out float velPos, out float velVel);

        float offset = value - target;
        value = target + offset * posPos + velocity * posVel;
        velocity = offset * velPos + velocity * velVel;
    }

    public static void StepStiffness(ref Vector2 value, ref Vector2 velocity, Vector2 target,
        float stiffness, float damping, float dt)
    {
        if (!float.IsFinite(dt) || dt <= 0f) return;

        float omega = Mathf.Sqrt(Mathf.Max(0.0001f, stiffness));
        float dampingRatio = Mathf.Max(0.01f, damping / (2f * omega));
        ComputeCoefficients(omega, dampingRatio, dt,
            out float posPos, out float posVel, out float velPos, out float velVel);

        Vector2 offset = value - target;
        value = target + offset * posPos + velocity * posVel;
        velocity = offset * velPos + velocity * velVel;
    }

    public static void StepStiffness(ref Vector3 value, ref Vector3 velocity, Vector3 target,
        float stiffness, float damping, float dt)
    {
        if (!float.IsFinite(dt) || dt <= 0f) return;

        float omega = Mathf.Sqrt(Mathf.Max(0.0001f, stiffness));
        float dampingRatio = Mathf.Max(0.01f, damping / (2f * omega));
        ComputeCoefficients(omega, dampingRatio, dt,
            out float posPos, out float posVel, out float velPos, out float velVel);

        Vector3 offset = value - target;
        value = target + offset * posPos + velocity * posVel;
        velocity = offset * velPos + velocity * velVel;
    }

    public static void StepStiffness(ref Vector3 value, ref Vector3 velocity, Vector3 target,
        SpringSettings settings, float dt)
        => StepStiffness(ref value, ref velocity, target, settings.Stiffness, settings.Damping, dt);

    private static void ComputeCoefficients(float omega, float dampingRatio, float dt,
        out float posPos, out float posVel, out float velPos, out float velVel)
    {
        if (Mathf.Abs(dampingRatio - 1f) < 0.001f)
        {
            float decay = Mathf.Exp(-omega * dt);
            float omegaDt = omega * dt;
            posPos = (1f + omegaDt) * decay;
            posVel = dt * decay;
            velPos = -omega * omegaDt * decay;
            velVel = (1f - omegaDt) * decay;
        }
        else if (dampingRatio < 1f)
        {
            float alpha = dampingRatio * omega;
            float beta = omega * Mathf.Sqrt(1f - dampingRatio * dampingRatio);
            float decay = Mathf.Exp(-alpha * dt);
            float cos = Mathf.Cos(beta * dt);
            float sin = Mathf.Sin(beta * dt);
            float alphaOverBeta = alpha / beta;

            posPos = decay * (cos + alphaOverBeta * sin);
            posVel = decay * (sin / beta);
            velPos = -decay * ((omega * omega) / beta) * sin;
            velVel = decay * (cos - alphaOverBeta * sin);
        }
        else
        {
            float root = Mathf.Sqrt(dampingRatio * dampingRatio - 1f);
            float slowRate = -omega * (dampingRatio - root);
            float fastRate = -omega * (dampingRatio + root);
            float delta = slowRate - fastRate;
            float expSlow = Mathf.Exp(slowRate * dt);
            float expFast = Mathf.Exp(fastRate * dt);

            posPos = (slowRate * expFast - fastRate * expSlow) / delta;
            posVel = (expSlow - expFast) / delta;
            velPos = (slowRate * fastRate * (expFast - expSlow)) / delta;
            velVel = (slowRate * expSlow - fastRate * expFast) / delta;
        }
    }
}
}
