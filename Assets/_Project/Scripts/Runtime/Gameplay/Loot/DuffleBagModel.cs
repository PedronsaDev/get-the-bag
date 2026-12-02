using UnityEngine;

namespace Project.Loot
{
public class DuffleBagModel : MonoBehaviour
{
    [SerializeField] private GameObject _fullModel;
    [SerializeField] private GameObject _emptyModel;

    private bool _hasState;
    private bool _isEmpty;

    public void SetEmpty(bool isEmpty)
    {
        if (_hasState && _isEmpty == isEmpty) return;

        _hasState = true;
        _isEmpty = isEmpty;
        if (_fullModel) _fullModel.SetActive(!isEmpty);
        if (_emptyModel) _emptyModel.SetActive(isEmpty);
    }
}
}
