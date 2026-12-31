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
    public GameObject line;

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
    public float[] laneY = new float[2] { 80f, -80f };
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

    [Header("Persistent UI References (Kept Active During QTE)")]
    public GameObject inventoryUIRoot;
    public GameObject memoryBookButtonRoot;
    public GameObject qtePromptRoot;

    [Header("QTE Hint Box (Stays Active During Fight)")]
    public string qteFightHintKey = "qte_fight_hint";
    public string qteWinHintKey = "qte_win_hint";
    public TMPro.TMP_Text hintLabelText;

    [Header("Boss Fallback Death Animation (When Sequence Is Empty)")]
    public Transform bossVisualTransform;
    public float bossDeathJumpHeight = 100f;
    public float bossDeathDuration = 0.55f;

    private int bossHP;
    private bool fightRunning;
    private bool fightEnded;
    private bool victorySequenceStarted;
    private bool deathSequenceStarted;
    private BossBeatSet activeSet;
    private float songBeatClock;
    private int nextSpawnIndex;
    private int loopCount;
    private Coroutine fightStartCoroutine;
    private Coroutine victoryCoroutine;
    private Coroutine deathCoroutine;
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

        if (fightState != null)
        {
            fightState.isFightFirstScene = false;
            fightState.showHintOnEntry = false;
            fightState.SetControlsChildrenActive(false);
            if (fightState.cntrls != null) { fightState.cntrls.SetActive(false); }
        }

        ResolvePersistentUiReferences();
        fightStartCoroutine = StartCoroutine(WaitForEntranceThenStartFight());
    }

    private void ActivateObjectAndParents(GameObject target)
    {
        if (target == null) { return; }
        Transform current = target.transform;
        var chain = new List<GameObject>();
        while (current != null)
        {
            chain.Add(current.gameObject);
            current = current.parent;
        }
        for (int i = chain.Count - 1; i >= 0; i--)
        {
            if (!chain[i].activeSelf) { chain[i].SetActive(true); }
            CanvasGroup cg = chain[i].GetComponent<CanvasGroup>();
            if (cg != null)
            {
                cg.alpha = 1f;
                cg.interactable = true;
                cg.blocksRaycasts = true;
            }
        }
    }

    private void ApplyHintKey(string hintKey)
    {
        if (fightState != null)
        {
            if (fightState.cntrls != null) { ActivateObjectAndParents(fightState.cntrls); }
            fightState.SetControlsChildrenActive(false);
            if (fightState.atkChoicePanel != null) { fightState.atkChoicePanel.SetActive(false); }
        }

        if (qtePromptRoot != null) { ActivateObjectAndParents(qtePromptRoot); }
        if (string.IsNullOrEmpty(hintKey)) { return; }

        if (hintLabelText != null)
        {
            ActivateObjectAndParents(hintLabelText.gameObject);
            hintLabelText.text = hintKey;
        }

        DialogueManager dm = DialogueManager.Instance;
        if (dm != null && dm.HasDialogue(hintKey))
        {
            dm.StartDialogue(hintKey);
            if (dm.systemHintPanel != null) { ActivateObjectAndParents(dm.systemHintPanel); }
            if (dm.characterDialoguePanel != null) { dm.characterDialoguePanel.SetActive(false); }
        }
        else if (dm != null)
        {
            if (dm.characterDialoguePanel != null) { dm.characterDialoguePanel.SetActive(false); }
            if (dm.systemHintPanel != null) { ActivateObjectAndParents(dm.systemHintPanel); }
            if (dm.systemHintText != null)
            {
                ActivateObjectAndParents(dm.systemHintText.gameObject);
                dm.systemHintText.text = hintKey;
            }
        }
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
        ApplyHintKey(qteFightHintKey);

        if (beginFightSequence != null && beginFightSequence.Count > 0)
        {
            yield return StartCoroutine(PlaySequence(beginFightSequence));
        }

        ApplyHintKey(qteFightHintKey);

        songBeatClock = 0f;
        nextSpawnIndex = 0;
        loopCount = 0;
        fightRunning = true;
    }

    private bool IsPausedByOverlays()
    {
        if (MemoryBookUI.IsBlockingWorldClick()) { return true; }

        InventoryUI invUi = inventoryUIRoot != null
            ? inventoryUIRoot.GetComponentInChildren<InventoryUI>(true)
            : FindAnyObjectByType<InventoryUI>();

        return invUi != null && invUi.IsBlockingOverlayOpen;
    }

    private void Update()
    {
        if (!fightRunning || fightEnded)
        {
            if (line != null) { line.SetActive(false); }
            return;
        }

        if (player != null && player.isDead)
        {
            if (line != null) { line.SetActive(false); }
            BeginPlayerDeathFlow();
            return;
        }

        if (IsPausedByOverlays()) { return; }

        if (activeSet != null && activeSet.beats != null && activeSet.beats.Count > 0)
        {
            if (line != null) { line.SetActive(true); }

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

        CleanupResolvedProjectiles();

        bool allBeatsFinished = activeSet == null || activeSet.beats == null ||
                                activeSet.beats.Count == 0 ||
                                (!activeSet.loop && nextSpawnIndex >= activeSet.beats.Count);

        if (allBeatsFinished && activeProjectiles.Count == 0)
        {
            TriggerBossDefeatedOnce();
            return;
        }

        if (Input.GetMouseButtonDown(0))
        {
            TryHitClickedProjectileInWindow(Input.mousePosition);
        }
    }

    private void CleanupResolvedProjectiles()
    {
        for (int i = activeProjectiles.Count - 1; i >= 0; i--)
        {
            if (activeProjectiles[i] == null || activeProjectiles[i].IsResolved)
            {
                activeProjectiles.RemoveAt(i);
            }
        }
    }

    private void ResolvePersistentUiReferences()
    {
        if (inventoryUIRoot == null)
        {
            inventoryUIRoot = FindPersistentObjectByName("Inventory");
        }

        if (memoryBookButtonRoot == null)
        {
            if (MemoryBookUI.Instance != null && MemoryBookUI.Instance.openBookButton != null)
            {
                memoryBookButtonRoot = MemoryBookUI.Instance.openBookButton.gameObject;
            }
            else
            {
                memoryBookButtonRoot = FindPersistentObjectByName("Memory Book");
            }
        }

        if (qtePromptRoot == null)
        {
            qtePromptRoot = FindPersistentObjectByName("HintText");
        }
    }

    private GameObject FindPersistentObjectByName(string objectName)
    {
        GameObject[] allObjects = Resources.FindObjectsOfTypeAll<GameObject>();
        for (int i = 0; i < allObjects.Length; i++)
        {
            GameObject go = allObjects[i];
            if (go == null || go.name != objectName) { continue; }
            if (go.hideFlags != HideFlags.None && go.hideFlags != HideFlags.NotEditable) { continue; }

            if (!go.scene.IsValid() || go.scene.name == "DontDestroyOnLoad")
            {
                return go;
            }
        }
        return null;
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
        if (!fightRunning || fightEnded) { return; }
        if (projectilePrefab == null || laneY == null || laneY.Length == 0) { return; }

        int maxLane = Mathf.Min(2, laneY.Length);
        int lane = Mathf.Clamp(entry.lane, 0, maxLane - 1);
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
            TriggerBossDefeatedOnce();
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

    private void TriggerBossDefeatedOnce()
    {
        if (victorySequenceStarted || fightEnded) { return; }
        victorySequenceStarted = true;
        fightEnded = true;
        fightRunning = false;

        if (fightStartCoroutine != null)
        {
            StopCoroutine(fightStartCoroutine);
            fightStartCoroutine = null;
        }

        victoryCoroutine = StartCoroutine(HandleBossDefeated());
    }

    private void BeginPlayerDeathFlow()
    {
        if (deathSequenceStarted || victorySequenceStarted) { return; }
        deathSequenceStarted = true;
        fightEnded = true;
        fightRunning = false;

        if (fightStartCoroutine != null)
        {
            StopCoroutine(fightStartCoroutine);
            fightStartCoroutine = null;
        }

        foreach (var p in activeProjectiles)
        {
            if (p != null) { p.FreezeMidAir(); }
        }

        if (qtePromptRoot != null) { qtePromptRoot.SetActive(false); }

        deathCoroutine = StartCoroutine(PlayerDeathWithOptionalDialogueRoutine());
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
        if (line != null) { line.SetActive(false); }

        for (int i = activeProjectiles.Count - 1; i >= 0; i--)
        {
            if (activeProjectiles[i] != null) { Destroy(activeProjectiles[i].gameObject); }
        }
        activeProjectiles.Clear();

        if (bossDeathSequence != null && bossDeathSequence.Count > 0)
        {
            yield return StartCoroutine(PlaySequence(bossDeathSequence));
        }
        else
        {
            yield return StartCoroutine(PlayFallbackBossDieAnim());
        }

        Controls ctrl = FindAnyObjectByType<Controls>(FindObjectsInactive.Include);
        if (ctrl != null) { ctrl.ShowPinnedHint(qteWinHintKey); }
        Debug.Log($"[QTE][DBG] Boss defeated. ctrl={(ctrl != null)} fightState={(fightState != null)} victoryReady={fightState?.IsHandlingVictoryExit} playerBattle={player?.battleActive}");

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
            scenePickups.enabled = true;
            scenePickups.ApplyAllVisualStates();
        }

        SceneDialogueInteractables dialogueInteractables = FindAnyObjectByType<SceneDialogueInteractables>();
        if (dialogueInteractables != null)
        {
            dialogueInteractables.enabled = true;
        }
    }

    private IEnumerator PlayFallbackBossDieAnim()
    {
        if (bossVisualTransform == null) { yield break; }

        Transform t = bossVisualTransform;
        Vector3 startPos = t.position;
        Vector3 peakPos = startPos + new Vector3(0f, bossDeathJumpHeight, 0f);
        Quaternion startRot = t.rotation;
        Quaternion endRot = startRot * Quaternion.Euler(0f, 0f, 180f);

        SpriteRenderer sr = t.GetComponentInChildren<SpriteRenderer>();
        Color startColor = sr != null ? sr.color : Color.white;
        float half = Mathf.Max(0.01f, bossDeathDuration * 0.5f);

        float elapsed = 0f;
        while (elapsed < half)
        {
            elapsed += Time.deltaTime;
            float p = Mathf.Clamp01(elapsed / half);
            t.position = Vector3.Lerp(startPos, peakPos, p);
            t.rotation = Quaternion.Lerp(startRot, endRot, p * 0.5f);
            if (sr != null) { sr.color = Color.Lerp(startColor, Color.red, p); }
            yield return null;
        }
        t.position = peakPos;

        elapsed = 0f;
        while (elapsed < half)
        {
            elapsed += Time.deltaTime;
            float p = Mathf.Clamp01(elapsed / half);
            t.position = Vector3.Lerp(peakPos, startPos, p);
            t.rotation = Quaternion.Lerp(startRot, endRot, 0.5f + p * 0.5f);
            if (sr != null) { sr.color = Color.red; }
            yield return null;
        }
        t.position = startPos;
        t.rotation = endRot;
        if (sr != null) { sr.color = Color.red; }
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
        if (locked && MemoryBookUI.Instance != null && MemoryBookUI.Instance.IsOpen)
        {
            MemoryBookUI.Instance.CloseBook();
        }
        if (player != null) { player.battleActive = locked; }
    }
}