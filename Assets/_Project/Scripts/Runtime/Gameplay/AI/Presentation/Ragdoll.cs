using UnityEngine;

namespace Project.AI.Presentation
{
public class Ragdoll : MonoBehaviour
{
    [SerializeField] private Animator _animator;
    private Rigidbody[] _rbs;

    private void Awake()
    {
        EnsureBodies();
        Deactivate();
    }

    public void Activate()
    {
        EnsureBodies();
        if (_animator)
            _animator.enabled = false;
        foreach (var rb in _rbs)
        {
            if (rb) rb.isKinematic = false;
        }
    }

    public void Deactivate()
    {
        EnsureBodies();
        if (_animator)
            _animator.enabled = true;
        foreach (var rb in _rbs)
        {
            if (rb) rb.isKinematic = true;
        }
    }

    private void EnsureBodies()
    {
        _rbs ??= GetComponentsInChildren<Rigidbody>();
    }
}
}