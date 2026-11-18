using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Project.UI.Menu
{
public class PartySlotUI : MonoBehaviour
{
    [SerializeField] private RawImage _avatar;
    [SerializeField] private TMP_Text _nameText;
    [SerializeField] private Button _inviteButton;
    [SerializeField] private string _emptyText = "Empty";

    public Button InviteButton => _inviteButton;

    public void ShowPlayer(string playerName, Texture2D avatar)
    {
        if (_nameText) _nameText.text = playerName;
        if (_inviteButton) _inviteButton.gameObject.SetActive(false);
        SetAvatar(avatar);
    }

    public void ShowEmpty(bool canInvite)
    {
        if (_nameText) _nameText.text = _emptyText;
        if (_inviteButton) _inviteButton.gameObject.SetActive(canInvite);
        SetAvatar(null);
    }

    private void SetAvatar(Texture2D avatar)
    {
        if (!_avatar) return;

        _avatar.texture = avatar;
        _avatar.enabled = avatar;
    }
}
}
