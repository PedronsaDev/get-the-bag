using System;
using Project.Core;
using UnityEngine;

namespace Project.Player
{
public static class LocalPlayerContext
{
    public static PlayerFacade Player { get; private set; }
    public static bool HasLocalPlayer => Player;
    public static UnityEngine.Camera MainCamera => CameraRig.Instance ? CameraRig.Instance.Camera : UnityEngine.Camera.main;

    public static event Action<PlayerFacade> OnLocalPlayerSpawned;
    public static event Action<PlayerFacade> OnLocalPlayerDespawned;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        Player = null;
        OnLocalPlayerSpawned = null;
        OnLocalPlayerDespawned = null;
    }

    public static void RegisterLocalPlayer(PlayerFacade player)
    {
        Player = player;
        OnLocalPlayerSpawned?.Invoke(player);
    }

    public static void UnregisterLocalPlayer(PlayerFacade player)
    {
        if (Player == player)
        {
            Player = null;
            OnLocalPlayerDespawned?.Invoke(player);
        }
    }
}
}