using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

public class BossQTEController : MonoBehaviour
{
    [Header("Scene & Core Refs")]
    public Player player;
    public PlayerSceneFlow sceneFlow;
    public FightState fightState;
    public SceneItemPickups scenePickups;
    public Camera clickCamera;

    [Header("JSON Beat Set")]
    public string beatJsonFileName = "BossBeatSets.json";
    public string selectedSetId = "boss_1_loop";

    [Header("Boss Stats & Combat")]
    public int bossMaxHP = 30;
    public int playerDamageToBoss = 2;
    public int missDamageToPlayer = 2;

    [Header("Lanes & Target Line")]
    public BossQTEProjectile projectilePrefab;
    public float attackSpawnX = 600f;
    public float targetLineX = -150f;
    public float[] laneY = new float[3] { 120f, 0f, -120f };
    public float hitWindowHalfWidth = 45f;
    public float missPastOffset = 40f;
    public Vector3 missArrivalDestination = new Vector3(-400f, 0f, 0f);
    public float missDiveSpeed = 500f;
    public List<BossSpriteEntry> projectileSprites = new List<BossSpriteEntry>();

    [Header("Optional Boss Animations & Death Dialogue")]
    public List<BossAnimSequenceStep> beginFightSequence = new List<BossAnimSequenceStep>();
    public List<BossAnimSequenceStep> bossAttackSequence = new List<BossAnimSequenceStep>();
    public List<BossAnimSequenceStep> bossDeathSequence = new List<BossAnimSequenceStep>();
    [Tooltip("Optional dialogue ID played before the player death animation starts.")]
    public string preDeathDialogueId = "";

    [Header("UI / Systems Locked During Fight")]
    public GameObject inventoryUIRoot;
    public GameObject memoryBookButtonRoot;
    public GameObject qtePromptRoot;

    private int bossHP;
    private bool fightRunning;
    private bool fightEnded;
    private bool deathSequenceStarted;
    private BossBeatSet activeSet;
    private float songBeatClock;
    private int nextSpawnIndex;
    private int loopCount;
    private readonly List<BossQTEProjectile> activeProjectiles = new List<BossQTEProjectile>();
    private readonly Dictionary<string, Sprite> spriteLookup = new Dictionary<string, Sprite>();

    private void Awake()
    {
        bossHP = bossMaxHP;
        spriteLookup.Clear();
        foreach (var entry in projectileSprites)
        {
            if (entry != null && !string.IsNullOrEmpty(entry.key) && entry.sprite != null)
            {
                spriteLookup[entry.key] = entry.sprite;
            }
        }
        LoadBeatSet();
    }

    private void Start()
    {
        if (player == null) { player = FindAnyObjectByType<Player>(); }
        if (sceneFlow == null) { sceneFlow = FindAnyObjectByType<PlayerSceneFlow>(); }
        if (fightState == null) { fightState = FindAnyObjectByType<FightState>(); }
        if (scenePickups == null) { scenePickups = FindAnyObjectByType<SceneItemPickups>(); }

        if (fightState != null && fightState.cntrls != null)
        {
            fightState.cntrls.SetActive(false);
        }

        StartCoroutine(WaitForEntranceThenStartFight());
    }

    private void LoadBeatSet()
    {
        string path = Path.Combine(Application.streamingAssetsPath, beatJsonFileName);
        if (!File.Exists(path))
        {
            Debug.LogWarning($"[BossQTE] Missing beat JSON at {path}");
            return;
        }

        BossBeatCatalog catalog = JsonUtility.FromJson<BossBeatCatalog>(File.ReadAllText(path));
        if (catalog?.sets == null) { return; }

        foreach (var set in catalog.sets)
        {
            if (set != null && set.setId == selectedSetId)
            {
                activeSet = set;
                return;
            }
        }
    }

    private IEnumerator WaitForEntranceThenStartFight()
    {
        while (sceneFlow != null && !sceneFlow.EntranceComplete)
        {
            yield return null;
        }

        SetFightLocks(true);

        if (beginFightSequence != null && beginFightSequence.Count > 0)
        {
            yield return StartCoroutine(PlaySequence(beginFightSequence));
        }

        if (qtePromptRoot != null) { qtePromptRoot.SetActive(true); }

        songBeatClock = 0f;
        nextSpawnIndex = 0;
        loopCount = 0;
        fightRunning = true;
    }

    private void Update()
    {
        if (!fightRunning || fightEnded) { return; }

        if (player != null && player.isDead)
        {
            BeginPlayerDeathFlow();
            return;
        }

        if (activeSet != null && activeSet.beats != null && activeSet.beats.Count > 0)
        {
            float beatsPerSecond = Mathf.Max(0.1f, activeSet.bpm / 60f);
            songBeatClock += Time.deltaTime * beatsPerSecond;

            float beatsPerLoop = GetLoopLengthBeats(activeSet);
            float travelBeats = Mathf.Max(0.25f, activeSet.travelBeats);

            while (true)
            {
                if (nextSpawnIndex >= activeSet.beats.Count)
                {
                    if (!activeSet.loop) { break; }
                    loopCount++;
                    nextSpawnIndex = 0;
                }

                BossBeatEntry entry = activeSet.beats[nextSpawnIndex];
                float hitBeatAbsolute = loopCount * beatsPerLoop + entry.beat;
                float spawnBeatAbsolute = hitBeatAbsolute - travelBeats;

                if (songBeatClock >= spawnBeatAbsolute)
                {
                    SpawnProjectile(entry, travelBeats / beatsPerSecond);
                    nextSpawnIndex++;
                }
                else
                {
                    break;
                }
            }
        }

        if (Input.GetMouseButtonDown(0))
        {
            TryHitClickedProjectileInWindow(Input.mousePosition);
        }
    }

    private float GetLoopLengthBeats(BossBeatSet set)
    {
        float maxBeat = 0f;
        foreach (var b in set.beats)
        {
            if (b.beat > maxBeat) { maxBeat = b.beat; }
        }
        return Mathf.Max(1f, maxBeat + 1f);
    }

    private void SpawnProjectile(BossBeatEntry entry, float travelSeconds)
    {
        if (projectilePrefab == null || laneY == null || laneY.Length == 0) { return; }

        int lane = Mathf.Clamp(entry.lane, 0, laneY.Length - 1);
        Sprite spr = (!string.IsNullOrEmpty(entry.spriteKey) && spriteLookup.TryGetValue(entry.spriteKey, out var s))
            ? s
            : null;

        BossQTEProjectile proj = Instantiate(projectilePrefab);
        proj.OnHitByPlayer += HandleProjectileHit;
        proj.OnMissDamagePlayer += HandleProjectileMissed;

        proj.Initialize(
            lane,
            attackSpawnX,
            laneY[lane],
            targetLineX,
            hitWindowHalfWidth,
            missPastOffset,
            travelSeconds,
            missArrivalDestination,
            missDiveSpeed,
            missDamageToPlayer,
            spr,
            clickCamera
        );

        activeProjectiles.Add(proj);

        if (entry.playAttackAnim && bossAttackSequence != null && bossAttackSequence.Count > 0)
        {
            StartCoroutine(PlaySequence(bossAttackSequence));
        }
    }

    private void TryHitClickedProjectileInWindow(Vector2 screenPos)
    {
        BossQTEProjectile best = null;
        float bestDist = float.MaxValue;

        for (int i = activeProjectiles.Count - 1; i >= 0; i--)
        {
            BossQTEProjectile p = activeProjectiles[i];
            if (p == null || p.IsResolved)
            {
                activeProjectiles.RemoveAt(i);
                continue;
            }

            if (p.IsDivingToPlayer) { continue; }
            if (!p.IsWithinHitWindow()) { continue; }
            if (!p.IsClickedAt(screenPos)) { continue; }

            float dist = Mathf.Abs(p.transform.position.x - targetLineX);
            if (dist < bestDist)
            {
                bestDist = dist;
                best = p;
            }
        }

        if (best != null)
        {
            best.ConsumeByPlayerHit();
        }
    }

    private void HandleProjectileHit(BossQTEProjectile proj)
    {
        activeProjectiles.Remove(proj);
        if (fightEnded) { return; }

        bossHP -= playerDamageToBoss;
        if (bossHP <= 0)
        {
            bossHP = 0;
            StartCoroutine(HandleBossDefeated());
        }
    }

    private void HandleProjectileMissed(BossQTEProjectile proj)
    {
        activeProjectiles.Remove(proj);
        if (fightEnded || player == null) { return; }

        int nextHp = Mathf.Max(0, player.hp - missDamageToPlayer);
        player.SetHP(nextHp);
        player.FlashHurtRed();

        if (nextHp <= 0)
        {
            BeginPlayerDeathFlow();
        }
    }

    private void BeginPlayerDeathFlow()
    {
        if (deathSequenceStarted) { return; }
        deathSequenceStarted = true;
        fightEnded = true;
        fightRunning = false;

        foreach (var p in activeProjectiles)
        {
            if (p != null) { p.FreezeMidAir(); }
        }

        if (qtePromptRoot != null) { qtePromptRoot.SetActive(false); }

        StartCoroutine(PlayerDeathWithOptionalDialogueRoutine());
    }

    private IEnumerator PlayerDeathWithOptionalDialogueRoutine()
    {
        if (!string.IsNullOrEmpty(preDeathDialogueId) &&
            DialogueManager.Instance != null &&
            DialogueManager.Instance.HasDialogue(preDeathDialogueId))
        {
            bool done = false;
            void OnEnded(string finishedId)
            {
                if (finishedId == preDeathDialogueId) { done = true; }
            }

            DialogueManager.Instance.OnDialogueEnded += OnEnded;
            DialogueManager.Instance.StartDialogue(preDeathDialogueId); 
            yield return new WaitUntil(() => done || !DialogueManager.Instance.IsDialogueActive);
            DialogueManager.Instance.OnDialogueEnded -= OnEnded;
        }

        if (player != null)
        {
            player.Die("boss_qte"); 
        }
    }

    private IEnumerator HandleBossDefeated()
    {
        fightEnded = true;
        fightRunning = false;

        for (int i = activeProjectiles.Count - 1; i >= 0; i--)
        {
            if (activeProjectiles[i] != null) { Destroy(activeProjectiles[i].gameObject); }
        }
        activeProjectiles.Clear();

        if (qtePromptRoot != null) { qtePromptRoot.SetActive(false); }

        if (bossDeathSequence != null && bossDeathSequence.Count > 0)
        {
            yield return StartCoroutine(PlaySequence(bossDeathSequence));
        }

        SetFightLocks(false);

        if (player != null)
        {
            player.battleActive = false;
            player.SetState(PlayerFlowState.Waiting);
        }

        if (sceneFlow != null)
        {
            sceneFlow.NotifyBattleEnded();
        }

        if (scenePickups != null)
        {
            scenePickups.ApplyAllVisualStates();
        }
    }

    private IEnumerator PlaySequence(List<BossAnimSequenceStep> steps)
    {
        foreach (var step in steps)
        {
            if (step == null || step.targetRenderer == null || step.frames == null || step.frames.Count == 0)
            {
                continue;
            }

            step.targetRenderer.enabled = true;
            float delay = 1f / Mathf.Max(0.1f, step.fps);

            for (int i = 0; i < step.frames.Count; i++)
            {
                if (step.frames[i] != null)
                {
                    step.targetRenderer.sprite = step.frames[i];
                }
                yield return new WaitForSeconds(delay);
            }

            if (step.disableTargetAfter)
            {
                step.targetRenderer.enabled = false;
            }
        }
    }

    private void SetFightLocks(bool locked)
    {
        if (inventoryUIRoot != null) { inventoryUIRoot.SetActive(!locked); }
        if (memoryBookButtonRoot != null) { memoryBookButtonRoot.SetActive(!locked); }
        if (MemoryBookUI.Instance != null && locked && MemoryBookUI.Instance.IsOpen)
        {
            MemoryBookUI.Instance.CloseBook(); 
        }
        if (player != null) { player.battleActive = locked; }
    }
}