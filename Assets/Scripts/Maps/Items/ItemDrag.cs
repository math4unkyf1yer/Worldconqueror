using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public class ItemDrag : MonoBehaviour, IPointerDownHandler, IDragHandler, IPointerUpHandler
{
    public ItemData data;
    public string description;
    [SerializeField] private GameObject descriptionUI;
    private TextMeshProUGUI descriptionText;
    private Color dragColor = Color.green;
    bool isDragging;

    private Vector3 placementPosition;

    [SerializeField] private Camera worldCamera;
    [SerializeField] private RectTransform parchment;
    [SerializeField] private GameObject itemPreview;
    [SerializeField] private GameObject overlay;
    private Image imageBackground;

    [SerializeField] TutorialGame tutorialRef;

    [SerializeField] private TMP_Text amountText;

    private ItemManager itemManager;

    private void Start()
    {
        itemManager = AssignLevel.Instance.GetComponent<ItemManager>();

        imageBackground = transform.parent.GetComponent<Image>();
        UpdateAmountText();
    }

    public void OnPointerDown(PointerEventData eventData)
    {
        if (data == null || itemManager.GetAmount(data.itemType) <= 0)
            return;

        GameObject hit = eventData.pointerCurrentRaycast.gameObject;

        if (hit.tag == "Item")
        {
            isDragging = true;
            overlay.SetActive(true);
            //stop tutorial by checking if the tutorial is activated 
            if (GameState.TutorialActive)
            {
                tutorialRef.ClosePreviewTutorial();
            }

            descriptionUI.SetActive(true);
            if (descriptionText == null)
            {
               descriptionText = descriptionUI.GetComponentInChildren<TextMeshProUGUI>();
            }
            descriptionText.text = description;

            itemManager.CurrentDragging();
        }
    }

    //dragging the mouse 
    public void OnDrag(PointerEventData eventData)
    {
        if (!isDragging)
            return;
        placementPosition = worldCamera.ScreenToWorldPoint(
            new Vector3(
                eventData.position.x,
                eventData.position.y,
                Mathf.Abs(worldCamera.transform.position.z)
            )
        );

        placementPosition.z = 0;
        itemPreview.transform.position = placementPosition;
        itemPreview.SetActive( true);
    }
    //on mouse release
    public void OnPointerUp(PointerEventData eventData)
    {
        if (!isDragging)
            return;

        GameObject hit = eventData.pointerCurrentRaycast.gameObject;

        if (hit.tag == "Map" || hit.tag == "Terretory")
        {
            PlaceItem();
        }

        isDragging = false;
        itemPreview.SetActive(false);
        overlay.SetActive(false);
        descriptionUI.SetActive(false);
    }

    void PlaceItem()
    {
        itemManager.PlaceItem(data.itemType, data.radius, placementPosition);
        UpdateAmountText();
    }

    private void UpdateAmountText()
    {
        int amount = itemManager.GetAmount(data.itemType);

        amountText.text = "x" + amount;
    }
}
