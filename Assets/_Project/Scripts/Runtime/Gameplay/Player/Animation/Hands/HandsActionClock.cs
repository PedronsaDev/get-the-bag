using System;
using Project.Combat.Weapons;
using Project.Definitions.Items;
using UnityEngine;

namespace Project.Player.Animation
{
// The one action the hands are playing, shared by the first-person and third-person views so both show the same
// action at the same moment. Gameplay starts actions (a shot, a server reload); the clock turns them into a
// HandsPose each frame. Times are unscaled, like the reload timing derived from the network clock.
public sealed class HandsActionClock
{
    private uint _sequence;
    private string _name;
    private double _startedAt;
    private float _duration;
    private bool _fromServer;
    private uint _serverSequence;

    public string ActionName => _name;

    // Reload and Reload.Empty both start with "Reload".
    public bool IsReloading => _name != null && _name.StartsWith(ItemActionNames.Reload, StringComparison.Ordinal);

    // A timed server action (reload, holster, equip) is playing.
    public bool IsServerAction => _name != null && _fromServer;

    // The animation name for a replicated weapon action, or null when there is nothing to play.
    public static string NameFor(WeaponActionState action, ReloadVariant reloadType) => action switch
    {
        WeaponActionState.Reloading => reloadType == ReloadVariant.Empty ? ItemActionNames.ReloadEmpty : ItemActionNames.Reload,
        WeaponActionState.Holstering => ItemActionNames.Holster,
        WeaponActionState.Equipping => ItemActionNames.Equip,
        _ => null
    };

    // A shot never interrupts a server action; the server does not allow firing during one anyway.
    public void StartFire(ItemAnimationSet item, double now)
    {
        if (!item || IsServerAction) return;

        var fire = item.Find(ItemActionNames.Fire);
        Start(ItemActionNames.Fire, now, fire != null ? fire.FirstPersonDuration : 0f, fromServer: false);
    }

    // Called on every replicated state update while the action runs; only a new server action restarts it.
    public void StartServerAction(string name, uint serverSequence, double localStartedAt, float duration)
    {
        if (IsServerAction && serverSequence == _serverSequence) return;

        _serverSequence = serverSequence;
        Start(name, localStartedAt, duration, fromServer: true);
    }

    public void StartReload(uint serverSequence, ReloadVariant variant, double localStartedAt, float duration) =>
        StartServerAction(NameFor(WeaponActionState.Reloading, variant), serverSequence, localStartedAt, duration);

    public void StopServerAction()
    {
        if (IsServerAction) Stop();
    }

    public void StopReload()
    {
        if (IsReloading) Stop();
    }

    public void Stop() => _name = null;

    // Ends the action once it has run its course, then describes this frame.
    public HandsPose BuildPose(ItemAnimationSet item, double now, bool magazineEmpty, bool aiming, float aimSpeed)
    {
        if (_name != null && ProgressAt(now) >= 1f && !ItemActionNames.HoldsLastFrame(_name))
            Stop();

        var hasAction = item && _name != null;
        return new HandsPose
        {
            Item = item,
            ActionName = hasAction ? _name : null,
            ActionSequence = _sequence,
            ActionProgress = hasAction ? ProgressAt(now) : 0f,
            ActionDuration = hasAction ? _duration : 0f,
            MagazineEmpty = magazineEmpty,
            Aiming = aiming,
            AimSpeed = aimSpeed
        };
    }

    private float ProgressAt(double now) =>
        _duration > 0f ? Mathf.Clamp01((float)((now - _startedAt) / _duration)) : 1f;

    private void Start(string name, double startedAt, float duration, bool fromServer)
    {
        _sequence++;
        _name = name;
        _fromServer = fromServer;
        _startedAt = startedAt;
        _duration = duration;
    }
}
}
