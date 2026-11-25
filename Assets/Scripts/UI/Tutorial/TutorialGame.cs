using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using TMPro;
using Unity.VisualScripting;
using UnityEngine;

public class TutorialGame : MonoBehaviour
{
    public System.Action OnPlayerDrag;
    TerretoryController controller;
    private TutorialType type;
    [SerializeField] GameObject hand;
    List<TerretoryController> territories;
    private Transform pointA;
    private Transform pointB;
    Coroutine handCoruntine;

    //move from ui 
    [SerializeField] private RectTransform handRect;
    [SerializeField] private Canvas tutorialCanvas;
    [SerializeField] private Camera mainCamera;

    private TutorialManager tutorialRef;

    //preview tutorial 
    public GameObject[] openTutorial;
    public Transform[] positions;
    public PreviewTroop troopPreview;
    public PreviewHazard hazardPreview;

    [SerializeField] TextMeshProUGUI tutorialGameText;
    private string tutorialTitle;

    //item tutorial 
    [SerializeField] private Transform itemStart;
    [SerializeField] private Transform itemEnd;
    [SerializeField] private ItemManager manager;

    int index = 0;
    public void SetTutorialType(TutorialType typeCl, List<TerretoryController> game)
    {
        type = typeCl;
        territories = game;
        AssignLevel level = AssignLevel.Instance;
        tutorialRef = level.tutorialMenu;
        manager = level.GetComponent<ItemManager>();
        StartTutorial();    
    }

    public void StartTutorial()
    {
        if (type == TutorialType.handDrag)
        {
            // Get the sequence
            var seq = tutorialRef.tutorials["DragTroop"];

            // If completed, stop
            if (seq.completed)
                return;

            // If we are not on the correct step, stop
            if (seq.currentIndex != 0)
                return;

            HandTutorial();
        }
        else if(type == TutorialType.item)
        {
            index = 1;

            openTutorial[index].SetActive(true);
            GameState.TutorialActive = true;

            hand.SetActive(true);
            manager.OnDragEvent += StopHand;
            handCoruntine = StartCoroutine(MoveHandRoutine(itemStart,itemEnd));
        }
        else if (type != TutorialType.none)
        {
            index = 0;
            GameState.TutorialActive = true;
            UiPreviewTutorial();
        }
    }

    //slow preview --- troop preview --- territory preview 
    void UiPreviewTutorial()
    {
        HazardType typeHazard = HazardType.Slow;
        switch (type)
        {
            //open the close 
            case TutorialType.slow:
                typeHazard = HazardType.Slow;
                tutorialTitle = "Slow Hazard";
                break;
            case TutorialType.speed:
                typeHazard = HazardType.Speed;
                tutorialTitle = "Speed Hazard";
                break;
            case TutorialType.damage:
                typeHazard = HazardType.Damage;
                tutorialTitle = "Damage Hazard";
                break;
        }
        openTutorial[index].SetActive(true);
        //move troop A-B  (need to slow down and vfx)
        tutorialGameText.text = tutorialTitle;
        hazardPreview.SetHazard(troopPreview, typeHazard);

        if (type == TutorialType.damage)
        { 
            troopPreview.SpeedPreview(positions[2], positions[0], 85);
        }
        else
        {
            troopPreview.SpeedPreview(positions[1], positions[0], 85);
        }
    }
   

    public void ClosePreviewTutorial()
    {
        openTutorial[index].SetActive(false);
        //keep track if tutorial open or not 
        GameState.TutorialActive = false;
    }


    void HandTutorial()
    {
        //assigned a delegate to activate once the drag is called 
        foreach (var t in territories)
        {
             if(t.terretoryData.TerretoryID == 0) 
             {
                t.OnDragEvent += StopHand;
                controller = t;
                pointA = t.transform; 
             }
             if(t.terretoryData.TerretoryID == 1) { pointB = t.transform; }
        }
        hand.SetActive(true);
        hand.transform.position = pointA.position;

        //move the hand to point A to B
        handCoruntine = StartCoroutine(MoveHandRoutine(pointA,pointB));
    }

    //stop the hand from moing 
    IEnumerator MoveHandRoutine(Transform A, Transform B)
    {
        float duration = 1.5f;

        while (true)   // repeat forever
        {
            // Move A -> B
            float t = 0f;
            Vector2 startPos = WorldToCanvasPosition(A.position);
            Vector2 endPos = WorldToCanvasPosition(B.position);

            while (t < duration)
            {
                t += Time.deltaTime;
                float normalized = t / duration;

                handRect.anchoredPosition = Vector2.Lerp(startPos, endPos, normalized);

                yield return null;
            }

            yield return new WaitForSeconds(0.2f);
            // Snap back instantly to A
            handRect.anchoredPosition = startPos;

            // Optional small delay before repeating
            yield return new WaitForSeconds(0.2f);
        }
    }
    Vector2 WorldToCanvasPosition(Vector3 worldPosition)
    {
        Vector2 screenPosition = mainCamera.WorldToScreenPoint(worldPosition);

        RectTransformUtility.ScreenPointToLocalPointInRectangle(tutorialCanvas.transform as RectTransform, screenPosition,tutorialCanvas.renderMode == RenderMode.ScreenSpaceOverlay? null : tutorialCanvas.worldCamera, out Vector2 localPosition);

        return localPosition;
    }

    void StopHand()
    {
        if (handCoruntine != null)
        {
            StopCoroutine(handCoruntine);
            handCoruntine = null;
            if (controller) { controller.OnDragEvent -= StopHand; }
            else if(manager) { manager.OnDragEvent -= StopHand; }
        }

        hand.SetActive(false);
    }

}

public static class GameState
{
    public static bool TutorialActive;
}
