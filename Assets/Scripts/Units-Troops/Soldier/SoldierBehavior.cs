using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using static UnityEngine.RuleTile.TilingRuleOutput;

public class SoldierBehavior : IUnitBehavior
{
    float nextScanTime = 0f;
    float scanDelay = 0.1f;
    // NEW: how often a chasing soldier re-checks that the enemy is still walkable-to
    float nextReachCheck = 0f;
    const float reachCheckDelay = 0.25f;

    // NEW: one shared buffer for every soldier. Physics2D.OverlapCircleAll allocated a new array
    // on every scan of every troop; this reuses one. Safe because coroutines run one at a time
    // on the main thread and each scan finishes before the next begins.
    static readonly Collider2D[] scanBuffer = new Collider2D[16];

    public IEnumerator Move(UnitTroop troop)
    {
        troop.State = TroopState.Objective;

        // NEW: random start offset so soldiers spawned on the same frame don't all scan
        // (and all repath) on the same frame, 10 times a second.
        nextScanTime = Time.time + Random.Range(0f, scanDelay);
        nextReachCheck = Time.time + Random.Range(0f, reachCheckDelay);

        while (troop.isAlive)
        {
            UnitTroop currentEnemy = troop.GetCurrentEnemy();

            switch (troop.State)
            {
                case TroopState.Objective:
                    HandleObjective(troop, currentEnemy);
                    break;

                case TroopState.Chasing:
                    HandleChasing(troop, currentEnemy);
                    break;

                case TroopState.Attacking:
                    HandleAttacking(troop, currentEnemy);
                    break;
            }
            troop.MoveTroop();
            yield return null;
        } 
    }
    public void Attack(UnitTroop troop)
    {

    }

    void HandleChasing(UnitTroop troop, UnitTroop enemy)
    {
        if (!enemy || !enemy.gameObject.activeInHierarchy)
        {
            troop.EnemyGone();
            troop.State = TroopState.Objective;
            return;
        }

        float dist = Vector3.Distance(troop.transform.position, enemy.transform.position);

        if (dist > troop.releasedRadius)
        {
            troop.EnemyGone();
            troop.State = TroopState.Objective;
            return;
        }

        // NEW: the enemy can move somewhere this troop can't follow (across water, behind rocks).
        // Without this check the chase path comes back empty and the soldier walks straight
        // at the enemy THROUGH the obstacle. Throttled, since CanReach does a line test.
        if (Time.time >= nextReachCheck)
        {
            nextReachCheck = Time.time + reachCheckDelay;

            PathGrid grid = PathGrid.Instance;
            if (grid != null &&
                !grid.CanReach(troop.transform.position, enemy.transform.position, troop.BlockMask))
            {
                troop.EnemyGone();
                troop.State = TroopState.Objective;
                return;
            }
        }

        troop.chasingEnemy = true;
        troop.location = enemy.transform;
    }

    void HandleObjective(UnitTroop troop, UnitTroop enemy)
    {
        if (enemy)
        {
            troop.State = TroopState.Chasing;
            return;
        }

        if (Time.time < nextScanTime) return; // scan enemy every 0.1
        nextScanTime = Time.time + scanDelay;

        // CHANGED: non-allocating overload. useTriggers must be true because troop colliders
        // are triggers (OverlapCircleAll included them through Physics2D.queriesHitTriggers,
        // a fresh ContactFilter2D does not unless we ask).
        ContactFilter2D filter = new ContactFilter2D();
        filter.useLayerMask = true;
        filter.layerMask = troop.troopLayer;
        filter.useTriggers = true;

        Vector2 myPos = troop.transform.position;
        int count = Physics2D.OverlapCircle(myPos, troop.range, filter, scanBuffer);

        PathGrid grid = PathGrid.Instance;
        UnitTroop best = null;
        float bestSqr = float.MaxValue;

        for (int i = 0; i < count; i++)
        {
            UnitTroop found;
            // CHANGED: TryGetComponent doesn't allocate when the component is missing
            if (!scanBuffer[i].TryGetComponent(out found)) continue;

            if (found.ownercl == troop.ownercl || found.isTargeted || !found.isAlive) continue;

            // NEW: pick the NEAREST enemy instead of whichever the physics engine listed first
            float sqr = ((Vector2)found.transform.position - myPos).sqrMagnitude;
            if (sqr >= bestSqr) continue;

            // NEW: skip enemies we can't walk to. Checked only for candidates that beat the
            // current best so the (cheap) reachability test runs as few times as possible.
            if (grid != null && !grid.CanReach(myPos, found.transform.position, troop.BlockMask)) continue;

            best = found;
            bestSqr = sqr;
        }

        if (best != null)
        {
            troop.SetCurrentEnemy(best);
            best.isTargeted = true;   // mark enemy as targeted
        }
    }

    void HandleAttacking(UnitTroop troop, UnitTroop enemy)
    {

    }
}
