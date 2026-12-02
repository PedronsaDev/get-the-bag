using Project.Logging;
using UnityEngine;

namespace Project.Player.Animation
{
// The one first-person arms rig shared by every item.
// An item model is attached as a direct child named "Item", so a single first-person clip can animate
// the arm bones and the item's parts together through paths like "Item/Weap_Rig/weap_root/weap_mag".
[DisallowMultipleComponent]
public sealed class FirstPersonArms : MonoBehaviour
{
    public const string ItemObjectName = "Item";

    [SerializeField] private Animator _animator;

    private HandsClipPlayer _clips;
    private GameObject _item;

    public Animator Animator => _animator;
    public GameObject Item => _item;
    public HandsClipPlayer Clips => _clips ??= new HandsClipPlayer(_animator);

    // Rebinding resets the Animator, so the caller re-applies the pose and seeks the current move afterwards.
    public GameObject AttachItem(GameObject itemModelPrefab)
    {
        if (!itemModelPrefab)
        {
            AppLog.LogWarning(LogChannel.Animation, "First-person arms were asked to attach a missing item model.", this);
            return null;
        }

        RemoveCurrentItem();

        _item = Instantiate(itemModelPrefab, transform, false);
        _item.name = ItemObjectName;
        _animator.Rebind();
        return _item;
    }

    public void DetachItem()
    {
        if (!_item) return;

        RemoveCurrentItem();
        _animator.Rebind();
    }

    // The old item leaves the hierarchy before it is destroyed: Destroy is deferred in Play Mode,
    // and two children named "Item" would make the next Rebind ambiguous.
    private void RemoveCurrentItem()
    {
        if (!_item) return;

        var oldItem = _item;
        _item = null;
        oldItem.SetActive(false);
        oldItem.transform.SetParent(null, false);

        if (Application.isPlaying) Destroy(oldItem);
        else DestroyImmediate(oldItem);
    }

    private void Reset() => _animator = GetComponent<Animator>();
}
}
