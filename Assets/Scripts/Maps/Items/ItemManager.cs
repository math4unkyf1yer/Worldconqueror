using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TMPro;
using Unity.Burst.CompilerServices;
using UnityEngine;
using UnityEngine.UI;

[System.Serializable]
public class ItemPurchaseData
{
    public ItemType type;
    public int purchases;

    public ItemPurchaseData(ItemType type, int purchases)
    {
        this.type = type;
        this.purchases = purchases;
    }
}

public class ItemManager : MonoBehaviour
{
    [SerializeField] GameObject hazard;
    [SerializeField] GameObject fireStorm;
    [SerializeField] GameObject Dupli;
    GameObject duplicateCl;
    GameObject fireCl;

    float radiusZone;
    Vector3 positionZone;
    HazardController hazardController;

    public TextMeshProUGUI[] coinText;
    public Image[] currencyImage;
    public Sprite diamonds;

    //use for daily purchase of items
    public string lastPurchaseDate;
    [SerializeField] private int dailyCoinLimit = 1;
    [SerializeField] private int coinPrice = 30;
    [SerializeField] private int diamondPrice = 10;
    private Dictionary<ItemType, int> dailyCoinPurchases = new Dictionary<ItemType, int>();

    public int speedAmount { get; private set; } = 3;
    public int slowAmount { get; private set; } = 3;
    public int fireAmount { get; private set; } = 3;
    public int duplicationAmount { get; private set; } = 3;

    //all items to drag, the manager shouild have it 
    public ItemDrag[] itemDrags;

    private AssignLevel gameManager;

    public event System.Action OnDragEvent;

    //my start call from load
    public void SetUp(string day)
    {
        lastPurchaseDate = day;
        gameManager = GetComponent<AssignLevel>();
        //happens once when logging in the game 
        CheckDailyReset();
    }


    public void PlaceItem(ItemType type,float radius,Vector3 position)
    {
        positionZone = position;
        radiusZone = radius;

        switch (type)
        {
            case ItemType.Slow:
                ZonePlace(HazardType.Slow);
                slowAmount--;
                break;
            case ItemType.Speed:
                ZonePlace(HazardType.Speed);
                speedAmount--;
                break;
            case ItemType.FireStorm:

                FireStormS();
                fireAmount--;
                break;
            case ItemType.Duplicate:
                Duplicate();
                duplicationAmount--;
                break;
            
        }
    }

    public void CurrentDragging()
    {
        OnDragEvent?.Invoke();
    }
    void Duplicate()
    {
        if(duplicateCl == null)
        {
            duplicateCl = Instantiate(Dupli, positionZone, Quaternion.identity);
        }
        else
        {
            duplicateCl.transform.position = positionZone;
            duplicateCl.SetActive(true);
        }

        SetRadius(radiusZone,  duplicateCl);

        StartCoroutine(StopItem(0.5f));
    }
    void FireStormS()
    {
        if(fireCl == null)
        {
            fireCl = Instantiate(fireStorm, positionZone,Quaternion.identity);
        }
        else
        {
            fireCl.transform.position = positionZone;
            fireCl.SetActive(true);
        }

        //fire script do what you do for radius for the damage
        FireStorm fire = fireCl.GetComponent<FireStorm>();

        SetRadius(radiusZone,fireCl);

        StartCoroutine(StopItem(0.5f));
    }
    IEnumerator StopItem(float timer)
    {
        //hide it back 
        yield return new WaitForSeconds(timer);
        if(fireCl && fireCl.activeInHierarchy)
            fireCl.SetActive(false);

        if(duplicateCl && duplicateCl.activeInHierarchy)
            duplicateCl.SetActive(false);
    }

    void ZonePlace(HazardType type)
    {
        GameObject hazardCl = Instantiate(hazard, positionZone, Quaternion.identity);

        hazardController = hazardCl.GetComponent<HazardController>();

        // Create a unique zone for this hazard
        HazardZone newZone = new HazardZone();

        newZone.Position = positionZone;
        newZone.intensity = radiusZone;
        newZone.Type = type;

        hazardController.SetUp(newZone);
    }

    public void SetRadius(float radius,GameObject Object)
    {
        Object.transform.localScale = Vector3.one * Mathf.Lerp(0.3f, 2f, radius);
    }


    public int GetAmount(ItemType type)
    {
        switch (type)
        {
            case ItemType.Speed: return speedAmount;
            case ItemType.Slow: return slowAmount;
            case ItemType.FireStorm: return fireAmount;
            case ItemType.Duplicate: return duplicationAmount;
        }

        return 0;
    }

    //pass coin or diamound
    public int GetItemPrice(ItemType type, int currency)
    {
        string cur = currency == 0 ? "Coin: " : "Diamond: ";
    int curAmount = currency == 0 ? coinPrice : diamondPrice;

    int index = (int)type;

    coinText[index].text = cur + curAmount;

    // Only change the sprite when using diamonds.
    if (currency == 1)
    {
        currencyImage[index].sprite = diamonds;
    }

    return curAmount;
    }
    private void CheckDailyReset()
    {
        string today = DateTime.UtcNow.ToString("yyyy-MM-dd");
        Debug.Log(lastPurchaseDate);

        if (lastPurchaseDate != today)
        {
            dailyCoinPurchases.Clear();
            //Set the items (coins or no coin)
            foreach (ItemType type in Enum.GetValues(typeof(ItemType)))
            {
                dailyCoinPurchases.Add(type, 0);
                GetItemPrice(type, dailyCoinPurchases[type]);
            }
        }
        else
        {
            foreach (ItemType type in Enum.GetValues(typeof(ItemType)))
            {
                if (!dailyCoinPurchases.ContainsKey(type))
                {
                    dailyCoinPurchases.Add(type, 0);
                }

                GetItemPrice(type, dailyCoinPurchases[type]);
            }
        }

        lastPurchaseDate = today;
    }
    //Setting Items
    public void SetSpeed(int amount)
    {
        speedAmount = amount;
    }
    public void SetSlow(int amount)
    {
        slowAmount = amount;
    }
    public void SetFire(int amount)
    {
        fireAmount = amount;
    }
    public void SetDuplication(int amount)
    {
        duplicationAmount = amount;
    }

    //store adding items 
    public void BuySpeed()
    {
        BuyItem(ItemType.Speed);
    }
    public void BuySlow()
    {
        BuyItem(ItemType.Slow);
    }
    public void BuyFireStorm()
    {
        BuyItem(ItemType.FireStorm);
    }

    public void BuyDuplicate()
    {
        BuyItem(ItemType.Duplicate);
    }
    public void BuyItem(ItemType type)
    {
        // Make sure the item exists in the dictionary.
        if (!dailyCoinPurchases.ContainsKey(type))
        {
            dailyCoinPurchases.Add(type, 0);
        }

        int currency = dailyCoinPurchases[type] < dailyCoinLimit ? 0 : 1;

        int price = GetItemPrice(type, currency);

        if (currency == 0)
        {
            // Purchase using coins.
            if (gameManager.GetCoin() < price)
            {
                Debug.Log("Not enough coins!");
                return;
            }

            gameManager.SetCoin(gameManager.GetCoin() - price);

            // Mark the daily coin purchase as used.
            dailyCoinPurchases[type]++;
        }
        else
        {
            // Purchase using diamonds.
            if (gameManager.GetDiamond() < price)
            {
                Debug.Log("Not enough diamonds!");
                return;
            }

            gameManager.SetDiamonds(gameManager.GetDiamond() - price);
        }

        // Give the item after successful payment.
        AddItem(type);

        // Update the displayed price.
        GetItemPrice(type, dailyCoinPurchases[type] >= dailyCoinLimit ? 1 : 0);
    }
    public void AddItem(ItemType type)
    {
        switch (type)
        {
            case ItemType.Speed:
                speedAmount ++;
                Debug.Log(speedAmount);
                break;

            case ItemType.Slow:
                slowAmount ++;
                Debug.Log(slowAmount);
                break;

            case ItemType.FireStorm:
                fireAmount ++;
                Debug.Log(fireAmount);
                break;

            case ItemType.Duplicate:
                duplicationAmount ++;
                Debug.Log(duplicationAmount);
                break;
        }
    }

    //for the saving and loading of items
    public List<ItemPurchaseData> GetPurchaseSaveData()
    {
        List<ItemPurchaseData> saveData = new List<ItemPurchaseData>();

        foreach (var item in dailyCoinPurchases)
        {
            saveData.Add(new ItemPurchaseData(item.Key, item.Value));
        }

        return saveData;
    }
    public void LoadPurchaseData(List<ItemPurchaseData> saveData)
    {
        dailyCoinPurchases.Clear();

        foreach (ItemPurchaseData item in saveData)
        {
            dailyCoinPurchases[item.type] = item.purchases;
        }
    }
}
