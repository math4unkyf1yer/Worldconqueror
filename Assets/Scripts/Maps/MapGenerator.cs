using System.Collections;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

public class MapGenerator : MonoBehaviour
{

    [SerializeField] LevelData levelData;
    [SerializeField] GameObject terretoryPrefab;
    [SerializeField] TutorialGame tutoRef;
    [SerializeField] Transform projectileFireParent;
    [SerializeField] Transform projectileArrowParent;
    [SerializeField] GameObject fireBallObject;
    [SerializeField] GameObject arrowObject;
    [SerializeField] GameObject hazardHolder;
    int mageProjectileMax = 30;
    [SerializeField] GameObject[] AiControllers;
    public BulletPool bulletPool;

    private List<Owner> holdOwners = new List<Owner>();

    GameObject aiClone;
    [SerializeField] private GameObject hazardPrefab;
    List<TerretoryController> spawnedTerretories = new List<TerretoryController>();
    Owner firstOwner;

    Dictionary<Owner, TerretoryController> aiStartTerritories = new Dictionary<Owner, TerretoryController>();
    Dictionary<Owner, AIController> aiControllers = new Dictionary<Owner, AIController>();

    [Header("UI")]
    [SerializeField] GameObject terBar;
    [SerializeField] GameObject itemManagerUi;
    [SerializeField] Transform barParent;
    private List<TerritorySlider> sliders = new List<TerritorySlider>();
    //populating and its script
    Dictionary<GameObject, int> populatedItem = new Dictionary<GameObject, int>();
    [SerializeField] PopulateTerritory populatedScript;

    //Winnning
    [SerializeField] GameObject winPage;
    [SerializeField] GameObject losePage;
    private bool playerWin;


    private AssignLevel gameManager;
    private AdsManager adsManager;

    private bool ads;


    void Start()
    {
        if (AssignLevel.Instance != null)
        {
            gameManager = AssignLevel.Instance;
            adsManager = gameManager.GetComponent<AdsManager>();
            levelData = gameManager.WhichLevel();
            SetUp();
        }  
    }

    void SetUp()
    {
        ads = levelData.ads;

        //check if the item manager should be seen 
        if (gameManager.itemManagerUnlock)
        {
            itemManagerUi.SetActive(true);
        }
        //tutorial for the previews, on the tutorial open it 
        if (levelData.tutoType != TutorialType.none && levelData.tutoType != TutorialType.handDrag)
        {
            tutoRef.SetTutorialType(levelData.tutoType, spawnedTerretories);

            if(levelData.tutoType == TutorialType.item)
            {
                itemManagerUi.SetActive(true);
                gameManager.itemManagerUnlock = true;
            }
        }

        //Slider ui look for better eye
        foreach (TerretoryData data in levelData.terretories)
        {
            if (data.Owner != Owner.Neutral && !holdOwners.Contains(data.Owner))
            {
                holdOwners.Add(data.Owner);
                GameObject slider = Instantiate(terBar, barParent);
                TerritorySlider sliderScript = slider.GetComponent<TerritorySlider>();
                sliderScript.InitializedBar(levelData);
                sliderScript.SetSliderOwner(data.Owner);
                sliders.Add(sliderScript);
            }
        }
        
        foreach (TerretoryData data in levelData.terretories)
        {
            if (data == null)
            {
                continue;
            }
            Vector3 position = data.position;
            GameObject terClone = Instantiate(terretoryPrefab, this.transform);
            terClone.transform.position = position;
            TerretoryController terCloneController = terClone.GetComponent<TerretoryController>();
            terCloneController.GetData(data, levelData.DifficultyConfiguration, this,sliders);
            spawnedTerretories.Add(terCloneController);

            if (data.Owner == Owner.AI1 || data.Owner == Owner.AI2 || data.Owner == Owner.AI3)
            {
                aiStartTerritories[data.Owner] = terCloneController;
            }
            if(data.Type == TerritoryType.MageProd)
            {
                for(int i = 0; i < mageProjectileMax; i++)
                {
                    GameObject fireBallProjectile = Instantiate(fireBallObject, projectileFireParent);
                    FireBallPool.Instance.AddFireBall(fireBallProjectile);
                }
            }else if(data.Type == TerritoryType.RangerProd)
            {
                for (int i = 0; i < mageProjectileMax; i++)
                {
                    GameObject arrowProjectile = Instantiate(arrowObject, projectileArrowParent);
                    ArrowPool.Instance.AddArrow(arrowProjectile);
                }
            }
        }

        //hand drag tutorial 
        if (levelData.tutoType == TutorialType.handDrag)
        {
            tutoRef.SetTutorialType(levelData.tutoType, spawnedTerretories);
        }

        //need to place hazards 
        if (levelData.hasHazard)
        {
            foreach (var hazard in levelData.Zones)
            {
                PlaceHazards(spawnedTerretories, hazard);
            }
        }


        foreach (var kvp in aiStartTerritories)
        {
            Owner owner = kvp.Key;
            TerretoryController startTerritory = kvp.Value;

            switch (owner)
            {
                case Owner.AI1:
                    aiClone = Instantiate(AiControllers[0], this.transform);
                    break;
                case Owner.AI2:
                    aiClone = Instantiate(AiControllers[1], this.transform);
                    break;
                case Owner.AI3:
                    aiClone = Instantiate(AiControllers[2], this.transform);
                    break;
            }

            AIController aiController = aiClone.GetComponent<AIController>();

            aiController.SetUp(owner);
            aiController.OnTerritoryGain(startTerritory, owner);

            aiControllers[owner] = aiController;
            // Assign AI controller to all territories
            foreach (TerretoryController t in spawnedTerretories)
                t.aiControllers = aiControllers;
        }

        populatedScript.Setup(levelData.populatedItem);

        if (gameManager.customGame)
        {
            levelData.terretories.Clear();
            levelData.Zones.Clear();
        }
    }
    void PlaceHazards(List<TerretoryController> territories, HazardZone zone)
    {
        Vector3 hazardPosition = zone.Position; // or zone.hazardPosition

        GameObject hazardClone = Instantiate(
            hazardPrefab,
            hazardPosition,
            Quaternion.identity,
            hazardHolder.transform
        );

        HazardController hazardCtrl = hazardClone.GetComponent<HazardController>();
        hazardCtrl.SetUp(zone);

    }

    public void OpenItemManager()
    {

    }
    bool PlayerAsAll()
    {
        if (spawnedTerretories.Count == 0)
            return false;

        firstOwner = spawnedTerretories[0].owner;

        foreach (TerretoryController controller in spawnedTerretories)
        {
            if (controller.owner != firstOwner)
            {
                return false; // Found a different owner → not over
            }
        }
        //check if there is no more  enemy troop in the game 
        if(TroopConter.Instance.EnemyTroopsAlive != 0)
        {
            return false; // All owners match → level over
        }
        return true;
    }

    bool PlayerIsGone()
    {
        foreach (TerretoryController controller in spawnedTerretories)
        {
            if (controller.owner == Owner.Player)
            {
                return false; // Found a different owner → not over
            }
        }
        if (TroopConter.Instance.PlayerTroopsAlive != 0) { return false; }

        return true;
    }

    public void CheckIfGameOver()
    {
        if (PlayerAsAll())
        {
            if(firstOwner == Owner.Player)
            {
                Win();
            }
        }
        if (PlayerIsGone())
        {
            Lose();
        }

    }

    void Win()
    {
        if (winPage.activeInHierarchy) { return; }

        gameManager.audioManager.PlayWinSound();
        // win page
        winPage.SetActive(true);
        playerWin = true;
    }
    void Lose()
    {
        if (losePage.activeInHierarchy) { return; }
        gameManager.audioManager.PlayLoseSound();
        //lose page 
        losePage.SetActive(true);
        playerWin = false;
    }

    public void Continue()
    {
        //ON CLICK PLAY Unity add then do the rest of the code 
        if (ads)
        {
            adsManager.ShowAd(() => GoToMenu());
        }
        else
        {
            GoToMenu();
        }
    }

    void GoToMenu()
    {
        if (playerWin)
        {
            //gives coin
            //change level
            gameManager.NewLevel(levelData.coinReward);

        }
        losePage.SetActive(false);
        winPage.SetActive(false);
        LoadScreen.Instance.LoadScene(0);
    }

    public void LeaveGame()
    {
        LoadScreen.Instance.LoadScene(0);
    }
}
