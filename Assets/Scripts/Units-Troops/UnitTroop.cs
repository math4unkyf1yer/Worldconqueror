using System.Collections;
using System.Collections.Generic;
using System.IO;
using Unity.VisualScripting;
using UnityEngine;

public class UnitTroop : MonoBehaviour
{
    //class beahavior
    private IUnitBehavior behavior;

    public float speed;
    public float strenght;
    public float vigor;
    public float range;
    public float fireRate;
    public float critRate;
    public float noDeathChange;
    private UnitStats originalStats;
    private int originalEnemyID;
    private int originalID;

    int index;
    UnitType unitType;
    public Owner ownercl;
    public LayerMask troopLayer;

    UnitTroop CurrentEnemy;
    UnitBuffs buffs;
    public Transform location;
    public Transform territoryLocation;
    public bool duplicated = false;
    public bool chasingEnemy;// for attackers enemy in range
    public TroopState State = TroopState.Objective;
    public bool isAlive => gameObject.activeInHierarchy;
    public bool isTargeted = false;//use to tell not to go after someone is already going fot him
    public float releasedRadius;
    public bool hasFought = false;
    [SerializeField] float combatCooldown = 0.1f;

    [SerializeField] SpriteRenderer spriteRenderer;
    Rigidbody2D rb;
    bool isReturned = false;

    //Audio
    public AudioSource troopAudio;
    public AudioManager audioManager;

    //look 
    [SerializeField] Sprite[] troopSprites;
    private Sprite unitSprite;

    [Header("Manual Grid Path Finding")]
    //multiple position need to go to each for blocking population 
    private Vector2[] path;
    private int pathIndex;
    private bool hasPath;
    private BlockType blockType;

    // NEW: behaviors (Soldier, etc.) need the mask to ask PathGrid.CanReach before picking a target
    public BlockType BlockMask => blockType;

    //Finding enemy troop
    Vector2[] chasePath;
    int chasePathIndex;
    float nextChaseRepath;
    const float chaseRepathInterval = 0.3f;

    // NEW: one place that wipes every chase-related field. Troops are pooled, so anything not reset
    // here would leak from the previous life of this GameObject.
    void ResetChaseState()
    {
        chasePath = null;
        chasePathIndex = 0;
        nextChaseRepath = 0f; // 0 = repath on the very next chase frame
    }

    // NEW: recompute the way back to the territory from wherever the troop is right now.
    // Uses the uncached GetPathTo on purpose: the start position is a one-off spot,
    // caching it would only fill the cache with entries nobody reuses.
    void RepathToTerritory()
    {
        if (PathGrid.Instance == null || territoryLocation == null) return;

        path = PathGrid.Instance.GetPathTo(transform.position, territoryLocation.position, blockType);
        pathIndex = 0;
        hasPath = path.Length > 0;
    }

    // NOTE: the troop's transform.position must already be set BEFORE SetUp is called,
    // because the first path is computed from it.
    public void SetUp(UnitStats stats, Transform targetLocation, int EnemyID, int ID, Owner owner)
    {
        buffs = GetComponent<UnitBuffs>();
        if (troopAudio == null) { troopAudio = gameObject.GetComponent<AudioSource>(); }
        if (troopAudio != null)
        {
            audioManager = AssignLevel.Instance.audioManager;

            troopAudio.pitch = Random.Range(0.95f, 1.05f);
            TroopPlayAudio(audioManager.SpawnSound, 0.8f);
        }

        isReturned = false;
        hasFought = false;
        StopAllCoroutines();

        // NEW: reset state left over from this pooled object's previous life
        CurrentEnemy = null;
        chasingEnemy = false;
        isTargeted = false;
        State = TroopState.Objective;
        ResetChaseState();

        unitType = stats.unitType;
        speed = stats.moveSpeed;
        strenght = stats.strenght;
        vigor = stats.vigor;
        range = stats.attackRange;
        fireRate = stats.fireRate;
        noDeathChange = stats.noDeathChances;
        critRate = stats.critChances;
        releasedRadius = range + 0.5f;
        location = targetLocation;
        territoryLocation = location;
        index = EnemyID;
        ownercl = owner;

        originalStats = stats;
        originalEnemyID = EnemyID;
        originalID = ID;

        //block 
        blockType = stats.blockType;

        //movement set up 
        path = PathGrid.Instance.GetWaypoints(ID, EnemyID, transform.position, targetLocation.position, blockType);

        pathIndex = 0;
        hasPath = path.Length > 0;
        territoryLocation = targetLocation;

        // CHANGED: reuse the UnitBuffs we already fetched at the top instead of a second GetComponent
        buffs.SetUp();
        AssignSpritesAndBeahviors();

        if (ownercl == Owner.Player)
        {
            spriteRenderer.color = Color.blue;
        }
        else if (ownercl == Owner.AI1)
        {
            spriteRenderer.color = Color.red;
        }
        else if (ownercl == Owner.AI2)
        {
            spriteRenderer.color = Color.yellow;
        }
        else
        {
            spriteRenderer.color = Color.green;
        }

        // CHANGED: only look the Rigidbody2D up once per pooled object
        if (rb == null) rb = GetComponent<Rigidbody2D>();
        if (rb != null)
        {
            rb.velocity = Vector2.zero;
            rb.angularVelocity = 0f;
        }
        StartCoroutine(behavior.Move(this));
    }

    public void EnemyGone()
    {
        if (CurrentEnemy != null)
        {
            CurrentEnemy.isTargeted = false;
        }
        chasingEnemy = false;
        location = territoryLocation;
        CurrentEnemy = null;

        // NEW: the old path/pathIndex belong to the spawn position, but the chase moved the troop
        // somewhere else. Without this it walked straight back to the territory (through trees)
        // or to a stale waypoint. Also drop the old chase path.
        ResetChaseState();
        RepathToTerritory();
    }

    public void MoveTroop()
    {
        Vector3 target;

        // If chasing an enemy, ignore pathfinding for now
        if (chasingEnemy && CurrentEnemy != null)
        {
            target = GetChaseTarget();
        }
        else if (hasPath && pathIndex < path.Length)
        {
            // Follow waypoint path
            target = path[pathIndex];

            if (Vector2.Distance(transform.position, target) < 0.1f)
                pathIndex++;
        }
        else
        {
            // No more waypoints → go to territory
            target = territoryLocation.position;
        }

        transform.position = Vector3.MoveTowards(transform.position, target, speed * Time.deltaTime);
    }

    Vector3 GetChaseTarget()
    {
        Vector2 myPos = transform.position;
        Vector2 enemyPos = CurrentEnemy.transform.position;

        if (Time.time >= nextChaseRepath && PathGrid.Instance != null)
        {
            chasePath = PathGrid.Instance.GetPathTo(myPos, enemyPos, blockType);
            chasePathIndex = 0;
            // CHANGED: random jitter so 50 troops that started chasing on the same frame
            // don't all run A* on the same frame every 0.3s forever
            nextChaseRepath = Time.time + chaseRepathInterval * Random.Range(0.8f, 1.2f);
        }

        if (chasePath != null && chasePathIndex < chasePath.Length)
        {
            if (Vector2.Distance(myPos, chasePath[chasePathIndex]) < 0.1f)
                chasePathIndex++;

            if (chasePathIndex < chasePath.Length)
                return chasePath[chasePathIndex];
        }

        return enemyPos; // clear line, or reached the end of the detour
    }

    public void TakeDamage(float damage, bool lastStandActivate)
    {
        bool lastStand = false;
        if (noDeathChange > 0 && lastStandActivate)
        {
            float roll = Random.value;//0-1

            if (roll <= noDeathChange)
            {
                lastStand = true;
            }
        }

        vigor -= damage;
        if (vigor <= 0)
        {
            if (!lastStand) // not soldier or did not it the percentage
            {
                if (troopAudio != null)//audio
                {
                    TroopPlayAudio(audioManager.teritoryAttack, 0.8f);
                    StartCoroutine(DelayedReturnToPool(audioManager.teritoryAttack.length));
                }
                return;
            }
            else
            {
                vigor = 1f;
                buffs.SturdyEffect();
            }
        }

        if (gameObject.activeInHierarchy)
        {
            StartCoroutine(ReadyToFight());
        }

    }

    IEnumerator DelayedReturnToPool(float delay)
    {
        yield return new WaitForSeconds(delay);
        gameObject.transform.position = new Vector3(0, 0, 0);
        ReturnToPool();
    }
    public void ReturnToPool()
    {
        if (isReturned) return;
        if (CurrentEnemy) { CurrentEnemy.isTargeted = false; CurrentEnemy = null; }
        isReturned = true;
        StopAllCoroutines();
        if (ownercl == Owner.Player) { TroopConter.Instance.UnregisterTroop(true); }
        else { TroopConter.Instance.UnregisterTroop(false); }
        BulletPool.Instance.ReceiveTroop(gameObject);
    }
    IEnumerator ReadyToFight()
    {
        yield return new WaitForSeconds(combatCooldown);
        if (isAlive)
        {
            hasFought = false;
        }
    }

    private void OnTriggerEnter2D(Collider2D collision)
    {
        if (collision.gameObject.tag == "Terretory")
        {
            TerretoryController terretory = collision.gameObject.GetComponentInParent<TerretoryController>();
            if (terretory != null)
            {
                if (terretory.terretoryIndex == index)
                {

                    if (terretory.owner == ownercl)
                    {
                        //get more troops
                        terretory.ReceiveTroops(strenght);
                    }
                    else
                    {
                        //lose troops
                        terretory.TakeDamage(strenght, ownercl);
                    }
                    TakeDamage(vigor, false);
                }
            }
        }
    }
    private void OnTriggerStay2D(Collider2D collision)
    {
        if (collision.gameObject.tag != "Unit") return;

        UnitTroop enemyTroop = collision.gameObject.GetComponent<UnitTroop>();
        if (enemyTroop == null) return;

        if (enemyTroop.ownercl == ownercl) return;

        // Prevent double combat
        if (hasFought || enemyTroop.hasFought) return;

        hasFought = true;
        enemyTroop.hasFought = true;

        // -------------------------
        // YOUR DAMAGE TO ENEMY
        // -------------------------
        float damageToEnemy = vigor;

        if (critRate > 0f && Random.value <= critRate)
        {
            buffs.CritEffect();
            damageToEnemy = vigor * 2f; // YOUR CRIT
        }


        // ENEMY DAMAGE TO YOU
        // -------------------------
        float damageToSelf = enemyTroop.vigor;

        if (enemyTroop.critRate > 0f && Random.value <= enemyTroop.critRate)
        {
            damageToSelf = enemyTroop.vigor * 2f; // ENEMY CRIT
        }

        enemyTroop.TakeDamage(damageToEnemy, true);
        TakeDamage(damageToSelf, true);
    }


    void AssignSpritesAndBeahviors()
    {
        switch (unitType)
        {
            case UnitType.Soldier:
                unitSprite = troopSprites[0];
                behavior = new SoldierBehavior();
                break;

            case UnitType.Dwarf:
                unitSprite = troopSprites[1];
                behavior = new DwarfBehavior();
                break;

            case UnitType.Assassin:
                unitSprite = troopSprites[2];
                behavior = new AssassinBehavior();
                break;

            case UnitType.Mage:
                unitSprite = troopSprites[3];
                behavior = new MageBehavior();
                break;
            case UnitType.Ranger:
                unitSprite = troopSprites[4];
                behavior = new RangerBehavior();
                break;
        }
        spriteRenderer.sprite = unitSprite;
    }

    public UnitTroop GetCurrentEnemy()
    {
        return CurrentEnemy;
    }

    public void SetCurrentEnemy(UnitTroop currentEnemy)
    {
        CurrentEnemy = currentEnemy;

        // NEW: a new target must never reuse the previous target's detour.
        // nextChaseRepath = 0 forces a fresh path on the first chase frame.
        ResetChaseState();
    }

    // CHANGED: select a troop in the Hierarchy during Play mode to see its paths.
    // Green = waypoints to the territory, yellow = current chase detour.
    // If a troop walks through a tree with no dots around it, the path was empty/wrong;
    // if the dots go around but it still cuts through, something else is moving it.
    private void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.cyan;
        Gizmos.DrawWireSphere(transform.position, range);

        DrawPath(path, pathIndex, Color.green);
        DrawPath(chasePath, chasePathIndex, Color.yellow);
    }

    // NEW
    void DrawPath(Vector2[] points, int startIndex, Color color)
    {
        if (points == null) return;
        Gizmos.color = color;

        Vector3 prev = transform.position;
        for (int i = startIndex; i < points.Length; i++)
        {
            Vector3 p = points[i];
            Gizmos.DrawLine(prev, p);
            Gizmos.DrawSphere(p, 0.08f);
            prev = p;
        }
    }

    public void TroopPlayAudio(AudioClip clip, float strenght)
    {
        if (audioManager.GetSfx())
        {
            troopAudio.PlayOneShot(clip, strenght);
        }
    }

    public void DuplicateTroop()
    {
        if (duplicated)
            return;

        GameObject troopClone = BulletPool.Instance.GetTroop();
        troopClone.transform.position = transform.position; // position first, THEN SetUp (see note on SetUp)

        UnitTroop duplicate = troopClone.GetComponent<UnitTroop>();

        duplicate.duplicated = true;

        duplicate.SetUp(originalStats, territoryLocation, originalEnemyID, originalID, ownercl);
    }

}
