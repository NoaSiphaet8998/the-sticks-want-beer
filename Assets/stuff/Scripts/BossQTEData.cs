using System;
using System.Collections.Generic;
using UnityEngine;

[Serializable]
public class BossBeatEntry
{
    public float beat = 0f;
    public int lane = 0; // 0, 1, or 2
    public string spriteKey = "";
    public bool playAttackAnim = false;
}

[Serializable]
public class BossBeatSet
{
    public string setId = "boss_1_loop";
    public float bpm = 120f;
    public float travelBeats = 3f;
    public bool loop = true;
    public List<BossBeatEntry> beats = new List<BossBeatEntry>();
}

[Serializable]
public class BossBeatCatalog
{
    public List<BossBeatSet> sets = new List<BossBeatSet>();
}

[Serializable]
public class BossAnimSequenceStep
{
    public string label = "Death";
    public SpriteRenderer targetRenderer;
    public List<Sprite> frames = new List<Sprite>();
    [Min(0.1f)] public float fps = 12f;
    public bool disableTargetAfter = false;
}

[Serializable]
public class BossSpriteEntry
{
    public string key = "slash";
    public Sprite sprite;
}