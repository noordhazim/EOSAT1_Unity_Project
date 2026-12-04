using UnityEngine.EventSystems;
using UnityEngine.UI;

// Only generated Settings buttons use this class. Capture drag ownership on the
// same GameObject as the press, preventing the parent ScrollRect from cancelling
// a normal button click when the moving rig or controller produces pointer delta.
// Keep normal Button pointer-down/up/click and keyboard submit semantics.
// Scroll the list from non-button surfaces or with the usual wheel/scroll input.
public sealed class EOSATSettingsButton : Button,
    IInitializePotentialDragHandler, IBeginDragHandler, IDragHandler, IEndDragHandler
{
    public void OnInitializePotentialDrag(PointerEventData eventData) { }
    public void OnBeginDrag(PointerEventData eventData) { }
    public void OnDrag(PointerEventData eventData) { }
    public void OnEndDrag(PointerEventData eventData) { }
}
