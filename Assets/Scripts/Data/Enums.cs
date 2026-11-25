using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public enum TerritoryType
{
    SoldierProd,
    AssassinProd,
    DwarfProd,
    MageProd,
    RangerProd,
    Fort,
    Fog
}
public enum TroopState
{
    Objective,
    Chasing,
    Attacking
}
public enum FactoryType
{
    Balanced,
    Scout,
    Heavy
}

public enum HazardType
{
    Slow,
    Speed,
    Damage
}

public enum Owner
{
    Neutral,
    Player,
    AI1,
    AI2,
    AI3
}

public enum Difficulty
{
    easy,
    Normal,
    Hard,
    custom
}

public enum UnitType
{
    Soldier,
    Assassin,
    Dwarf,
    Mage,
    Ranger
}
public enum MapSize
{
    small,
    medium,
    large,
    super
}
public enum TutorialType
{
    none,
    handDrag,
    slow,
    speed,
    damage,
    item,
    newAssassin,
    newDwarf,
    newMage,
    newRanger,
}
