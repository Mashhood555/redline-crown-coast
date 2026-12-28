using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Redline.UI
{
    /// <summary>The pointer selects what it is over, so only one menu control is ever highlighted.</summary>
    public class SelectOnHover : MonoBehaviour, IPointerEnterHandler
    {
        public void OnPointerEnter(PointerEventData data) => GetComponent<Selectable>().Select();
    }
}
