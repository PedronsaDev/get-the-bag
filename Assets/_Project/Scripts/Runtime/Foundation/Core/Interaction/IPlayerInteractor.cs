using Project.Core.Input;
using UnityEngine;

namespace Project.Core.Interaction
{
public interface IPlayerInteractor
{
    GameObject InteractorGameObject { get; }
    Transform AimTransform { get; }
    IInteractable CurrentTarget { get; }
    float CurrentHoldProgress { get; }
    string InteractKeyDisplayName { get; }
    InputControlPrompt InteractPrompt { get; }
    InteractionPromptSnapshot CurrentPrompt { get; }
}
}
