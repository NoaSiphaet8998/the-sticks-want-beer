using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

public enum PlayerFlowState
{
    Entrance,
    Waiting,
    Walking,
    Exiting,
    Dying
}

public enum AsciiStepOrder
{
    Direct,
    XThenY,
    YThenX,
    Diagonal45
}

public enum PlayerBodyPartTarget
{
    DefaultPart,
    LegsChild,
    AttackHandChild
}

[Serializable]
public class WeaponVisualOverride
{
    [Tooltip("Must match ItemDefinition.id in ItemList.json (e.g. 'old_axe', 'sword').")]
    public string itemId;
    public Sprite handSprite;
    public AnimatorOverrideController animatorOverride;
    public string attackStateName = "";
}

[Serializable]
public class PlayerMotionPreset
{
    public string label = "Default";

    [Header("Position & Movement")]
    public bool overrideStartPosition = false;
    public Vector3 startPosition;
    public bool overrideEndPosition = false;
    public Vector3 endPosition;

    [Tooltip("Movement speed in units per second when moving.")]
    public float moveSpeed = 240f;
    [Tooltip("Optional fixed duration (seconds). If > 0, speed is derived from distance / duration.")]
    public float fixedDuration = 0f;
    public AsciiStepOrder stepOrder = AsciiStepOrder.Direct;

    [Header("Part Target, Animator & Sprites")]
    public PlayerBodyPartTarget partTarget = PlayerBodyPartTarget.DefaultPart;
    [Tooltip("Optional explicit SpriteRenderer override (takes priority over partTarget).")]
    public SpriteRenderer targetSpriteRenderer;
    [Tooltip("Optional explicit Animator override (takes priority over partTarget).")]
    public Animator targetAnimator;
    [Tooltip("Optional animation state name to play on the resolved Animator.")]
    public string animatorStateName = "";
    [Tooltip("Optional sprite frames to cycle on the resolved SpriteRenderer while running.")]
    public List<Sprite> frameSprites = new List<Sprite>();
    [Min(0.01f)]
    public float frameInterval = 0.12f;
    [Tooltip("Optional static sprite applied to the resolved SpriteRenderer at start.")]
    public Sprite staticSprite;
}

[Serializable]
public class SceneDeathAnimationEntry
{
    public string entryLabel = "DeathOption";
    [Tooltip("Optional match key against death reason or enemy name (leave empty to match any).")]
    public string matchReasonOrEnemy = "";
    public PlayerMotionPreset deathPreset = new PlayerMotionPreset { label = "SceneDeath" };
}

public class Player : MonoBehaviour
{
    public PlayerHearts hpDis;
    public PlayerSceneFlow sceneFlow;
    public int maxHP = 20;
    public int hp = 20;
    public int dmgATK = 2;
    public int dmgAOE = 1;

    [Header("State & Sprite Parts")]
    [SerializeField] private PlayerFlowState currentState = PlayerFlowState.Waiting;
    public SpriteRenderer defaultSpriteRenderer;
    public Animator defaultAnimator;
    [Tooltip("Standing sprite applied when stopping to interact; also clears flipX.")]
    public Sprite standingSprite;

    [Tooltip("Child SpriteRenderer/Animator for leg/walking animations.")]
    public SpriteRenderer legsSpriteRenderer;
    public Animator legsAnimator;
    [Tooltip("Default leg sprite frames used when walking to pickups if a preset doesn't supply its own.")]
    public List<Sprite> defaultWalkLegFrames = new List<Sprite>();
    [Min(0.01f)]
    public float defaultWalkLegInterval = 0.12f;
    public string defaultWalkLegAnimatorState = "";

    [Tooltip("Child SpriteRenderer/Animator for weapon/attack hand animations.")]
    public SpriteRenderer attackHandSpriteRenderer;
    public Animator attackHandAnimator;

    [Header("Weapon Visuals (By Equipped Item ID)")]
    public List<WeaponVisualOverride> weaponVisuals = new List<WeaponVisualOverride>();

    [Header("Fade In & Dying Fade Settings")]
    public SpriteRenderer blackFadeSprite;
    [Tooltip("Duration in seconds to fade from solid black (alpha 1) to clear (alpha 0) before entrance begins.")]
    public float fadeFromBlackDuration = 0.75f;
    public float fadeToBlackDuration = 1f;
    public int firstSceneBuildIndex = 0;

    [Header("Debug")]
    public bool logPlayerDebug = true;

    public PlayerFlowState CurrentState => currentState;
    public bool isMoving { get; private set; }
    public bool isPlayingDeath { get; private set; }
    public bool isDead { get; private set; }
    public bool battleActive { get; set; }
    public bool isDyingSequenceRunning { get; private set; }

    public bool IsInDialogue => DialogueManager.Instance != null && DialogueManager.Instance.IsDialogueActive;

    public bool CanInteractWithWorld => !isDead && !battleActive && !IsInDialogue && currentState == PlayerFlowState.Waiting;

    public event Action<PlayerFlowState> OnStateChanged;
    public event Action<int, int> OnHealthChanged;

    private Coroutine activeRoutine;
    private float frameTimer = 0f;
    private int frameIndex = 0;
    private string lastAppliedWeaponId = null;
    private float initialLegsScaleX = 1f;

    [Header("Damage Flash")]
    public Color hurtFlashColor = new Color(1f, 0.25f, 0.25f, 1f);
    public float hurtFlashDuration = 0.18f;

    private Coroutine hurtFlashRoutine;
    private Color bodyBaseColor = Color.white;
    private Color legsBaseColor = Color.white;
    private bool baseColorsCached = false;

    private void CacheRendererColors()
    {
        if (baseColorsCached) { return; }
        SpriteRenderer bodySr = GetComponent<SpriteRenderer>();
        if (bodySr != null) { bodyBaseColor = bodySr.color; }

        if (legsSpriteRenderer == null)
        {
            Transform legsTransform = transform.Find("Legs");
            if (legsTransform != null) { legsSpriteRenderer = legsTransform.GetComponent<SpriteRenderer>(); }
        }
        if (legsSpriteRenderer != null) { legsBaseColor = legsSpriteRenderer.color; }

        baseColorsCached = true;
    }

    private void SetPlayerAndLegsColor(Color bodyColor, Color legsColor)
    {
        SpriteRenderer bodySr = GetComponent<SpriteRenderer>();
        if (bodySr != null) { bodySr.color = bodyColor; }
        if (legsSpriteRenderer != null) { legsSpriteRenderer.color = legsColor; }
    }

    public void FlashHurtRed()
    {
        CacheRendererColors();
        if (hurtFlashRoutine != null) { StopCoroutine(hurtFlashRoutine); }
        hurtFlashRoutine = StartCoroutine(HurtFlashRoutine());
    }

    private IEnumerator HurtFlashRoutine()
    {
        SetPlayerAndLegsColor(hurtFlashColor, hurtFlashColor);
        float half = Mathf.Max(0.02f, hurtFlashDuration * 0.5f);
        float t = 0f;

        while (t < half)
        {
            t += Time.deltaTime;
            float p = Mathf.Clamp01(t / half);
            SetPlayerAndLegsColor(
                Color.Lerp(hurtFlashColor, bodyBaseColor, p),
                Color.Lerp(hurtFlashColor, legsBaseColor, p)
            );
            yield return null;
        }

        SetPlayerAndLegsColor(bodyBaseColor, legsBaseColor);
        hurtFlashRoutine = null;
    }

    private void Awake()
    {
        isDead = false;
        isDyingSequenceRunning = false;
        isPlayingDeath = false;
        isMoving = false;

        if (sceneFlow == null) { sceneFlow = FindAnyObjectByType<PlayerSceneFlow>(); }
        if (defaultSpriteRenderer == null) { defaultSpriteRenderer = GetComponent<SpriteRenderer>(); }
        if (defaultAnimator == null) { defaultAnimator = GetComponent<Animator>(); }
        if (legsSpriteRenderer != null)
        {
            initialLegsScaleX = Mathf.Abs(legsSpriteRenderer.transform.localScale.x);
            if (initialLegsScaleX < 0.0001f) { initialLegsScaleX = 1f; }
        }

        if (blackFadeSprite != null)
        {
            Color c = blackFadeSprite.color;
            c.a = 0f;
            blackFadeSprite.color = c;
            blackFadeSprite.gameObject.SetActive(false);
        }

        if (hpDis == null) { hpDis = FindAnyObjectByType<PlayerHearts>(); }
        if (hpDis != null && hpDis.parent == null) { hpDis.parent = this; }
    }

    private void OnEnable()
    {
        if (InventoryManager.Instance != null)
        {
            InventoryManager.Instance.OnInventoryChanged += SyncEquippedWeaponVisuals;
        }
        SyncEquippedWeaponVisuals();
    }

    private void OnDisable()
    {
        if (InventoryManager.Instance != null)
        {
            InventoryManager.Instance.OnInventoryChanged -= SyncEquippedWeaponVisuals;
        }
    }

    private void Start()
    {
        if (sceneFlow == null) { sceneFlow = FindAnyObjectByType<PlayerSceneFlow>(); }
        if (PlayerHealthTracker.Instance != null)
        {
            PlayerHealthTracker.Instance.BindAndSyncScenePlayer(this);
        }
        NotifyHealthChanged();
        SyncEquippedWeaponVisuals();
    }

    public void NotifyHealthChanged()
    {
        hp = Mathf.Clamp(hp, 0, Mathf.Max(1, maxHP));
        if (hpDis != null)
        {
            hpDis.HeartUpdate();
        }
        OnHealthChanged?.Invoke(hp, maxHP);
    }

    public void SetHP(int value)
    {
        hp = Mathf.Clamp(value, 0, Mathf.Max(1, maxHP));
        NotifyHealthChanged();
    }

    public void ResetToStandingVisuals(SpriteRenderer activePartSr = null)
    {
        if (legsSpriteRenderer != null)
        {
            legsSpriteRenderer.flipX = false;
            Vector3 lsc = legsSpriteRenderer.transform.localScale;
            lsc.x = Mathf.Abs(initialLegsScaleX);
            legsSpriteRenderer.transform.localScale = lsc;
            if (standingSprite != null)
            {
                legsSpriteRenderer.sprite = standingSprite;
            }
        }
        else if (activePartSr != null && standingSprite != null)
        {
            activePartSr.sprite = standingSprite;
        }

        if (activePartSr != null)
        {
            activePartSr.flipX = false;
        }

        if (defaultSpriteRenderer != null)
        {
            defaultSpriteRenderer.flipX = false;
        }
    }

    public IEnumerator FadeFromBlackRoutine(float? customDuration = null)
    {
        if (blackFadeSprite == null) { yield break; }

        float duration = Mathf.Max(0.0001f, customDuration ?? fadeFromBlackDuration);
        blackFadeSprite.gameObject.SetActive(true);

        Color c = blackFadeSprite.color;
        c.a = 1f;
        blackFadeSprite.color = c;

        float elapsed = 0f;
        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            c.a = Mathf.Lerp(1f, 0f, Mathf.Clamp01(elapsed / duration));
            blackFadeSprite.color = c;
            yield return null;
        }

        c.a = 0f;
        blackFadeSprite.color = c;
        blackFadeSprite.gameObject.SetActive(false);
    }

    public void SyncEquippedWeaponVisuals()
    {
        string equippedId = InventoryManager.Instance != null ? InventoryManager.Instance.equippedItemId : "";
        if (equippedId == lastAppliedWeaponId) { return; }
        lastAppliedWeaponId = equippedId;

        if (string.IsNullOrEmpty(equippedId) || weaponVisuals == null) { return; }

        for (int i = 0; i < weaponVisuals.Count; i++)
        {
            WeaponVisualOverride w = weaponVisuals[i];
            if (w != null && w.itemId == equippedId)
            {
                if (attackHandSpriteRenderer != null && w.handSprite != null)
                {
                    attackHandSpriteRenderer.sprite = w.handSprite;
                }
                if (attackHandAnimator != null)
                {
                    if (w.animatorOverride != null)
                    {
                        attackHandAnimator.runtimeAnimatorController = w.animatorOverride;
                    }
                    if (!string.IsNullOrEmpty(w.attackStateName))
                    {
                        attackHandAnimator.enabled = true;
                        attackHandAnimator.Play(w.attackStateName, 0, 0f);
                    }
                }
                if (logPlayerDebug)
                {
                    Debug.Log($"[Player] Synced weapon visual for '{equippedId}'.");
                }
                break;
            }
        }
    }

    private void SetLegsFacingFromDeltaX(float deltaX)
    {
        if (legsSpriteRenderer == null) { return; }

        legsSpriteRenderer.flipX = false;

        if (deltaX < -0.0001f)
        {
            Vector3 sc = legsSpriteRenderer.transform.localScale;
            sc.x = Mathf.Abs(initialLegsScaleX);
            legsSpriteRenderer.transform.localScale = sc;
        }
        else if (deltaX > 0.0001f)
        {
            Vector3 sc = legsSpriteRenderer.transform.localScale;
            sc.x = -Mathf.Abs(initialLegsScaleX);
            legsSpriteRenderer.transform.localScale = sc;
        }
    }

    private SpriteRenderer ResolveSpriteRenderer(PlayerMotionPreset preset)
    {
        if (preset != null && preset.targetSpriteRenderer != null)
        {
            return preset.targetSpriteRenderer;
        }

        if (preset != null)
        {
            if (preset.partTarget == PlayerBodyPartTarget.LegsChild && legsSpriteRenderer != null)
            {
                return legsSpriteRenderer;
            }
            if (preset.partTarget == PlayerBodyPartTarget.AttackHandChild && attackHandSpriteRenderer != null)
            {
                return attackHandSpriteRenderer;
            }
        }

        return defaultSpriteRenderer;
    }

    private Animator ResolveAnimator(PlayerMotionPreset preset)
    {
        if (preset != null && preset.targetAnimator != null)
        {
            return preset.targetAnimator;
        }

        if (preset != null)
        {
            if (preset.partTarget == PlayerBodyPartTarget.LegsChild && legsAnimator != null)
            {
                return legsAnimator;
            }
            if (preset.partTarget == PlayerBodyPartTarget.AttackHandChild && attackHandAnimator != null)
            {
                return attackHandAnimator;
            }
        }

        return defaultAnimator;
    }

    public void SetState(PlayerFlowState nextState)
    {
        if (currentState == nextState) { return; }
        currentState = nextState;
        if (logPlayerDebug)
        {
            Debug.Log($"[Player] State -> {currentState}");
        }
        OnStateChanged?.Invoke(currentState);
    }

    public void RunPresetRoutine(PlayerFlowState state, PlayerMotionPreset preset, Action onComplete = null)
    {
        if (activeRoutine != null)
        {
            StopCoroutine(activeRoutine);
            activeRoutine = null;
        }
        activeRoutine = StartCoroutine(ExecutePresetRoutine(state, preset, onComplete));
    }

    public IEnumerator ExecutePresetRoutine(PlayerFlowState state, PlayerMotionPreset preset, Action onComplete = null)
    {
        SyncEquippedWeaponVisuals();
        SetState(state);

        if (preset == null)
        {
            if (state == PlayerFlowState.Entrance || state == PlayerFlowState.Walking)
            {
                ResetToStandingVisuals();
                SetState(PlayerFlowState.Waiting);
            }
            onComplete?.Invoke();
            yield break;
        }

        SpriteRenderer partSr = ResolveSpriteRenderer(preset);
        Animator partAnim = ResolveAnimator(preset);

        List<Sprite> activeFrames = (preset.frameSprites != null && preset.frameSprites.Count > 0)
            ? preset.frameSprites
            : (preset.partTarget == PlayerBodyPartTarget.LegsChild ? defaultWalkLegFrames : null);
        float activeInterval = (preset.frameSprites != null && preset.frameSprites.Count > 0)
            ? preset.frameInterval
            : defaultWalkLegInterval;
        string animStateToPlay = !string.IsNullOrEmpty(preset.animatorStateName)
            ? preset.animatorStateName
            : (preset.partTarget == PlayerBodyPartTarget.LegsChild ? defaultWalkLegAnimatorState : "");

        if (preset.overrideStartPosition)
        {
            transform.position = preset.startPosition;
        }

        if (preset.staticSprite != null && partSr != null)
        {
            partSr.sprite = preset.staticSprite;
        }

        if (partAnim != null && !string.IsNullOrEmpty(animStateToPlay))
        {
            partAnim.enabled = true;
            partAnim.Play(animStateToPlay, 0, 0f);
            if (logPlayerDebug)
            {
                Debug.Log($"[Player] Playing animator state '{animStateToPlay}' on '{partAnim.name}' during {state}.");
            }
        }

        Vector3 startPos = transform.position;
        Vector3 destPos = preset.overrideEndPosition ? preset.endPosition : startPos;
        bool hasMovement = (destPos - startPos).sqrMagnitude > 0.00001f;

        float totalDistance = ComputeStepDistance(startPos, destPos, preset.stepOrder);
        float speed = preset.moveSpeed;
        if (preset.fixedDuration > 0.0001f && totalDistance > 0f)
        {
            speed = totalDistance / preset.fixedDuration;
        }
        else if (speed <= 0.0001f)
        {
            speed = 240f;
        }

        frameTimer = 0f;
        frameIndex = 0;
        if (activeFrames != null && activeFrames.Count > 0 && partSr != null)
        {
            partSr.sprite = activeFrames[0];
        }

        if (hasMovement)
        {
            isMoving = true;

            if (preset.stepOrder == AsciiStepOrder.XThenY)
            {
                Vector3 cornerX = new Vector3(destPos.x, startPos.y, startPos.z);
                yield return StartCoroutine(MoveStiffSegment(cornerX, speed, partSr, activeFrames, activeInterval));
                yield return StartCoroutine(MoveStiffSegment(destPos, speed, partSr, activeFrames, activeInterval));
            }
            else if (preset.stepOrder == AsciiStepOrder.YThenX)
            {
                Vector3 cornerY = new Vector3(startPos.x, destPos.y, startPos.z);
                yield return StartCoroutine(MoveStiffSegment(cornerY, speed, partSr, activeFrames, activeInterval));
                yield return StartCoroutine(MoveStiffSegment(destPos, speed, partSr, activeFrames, activeInterval));
            }
            else if (preset.stepOrder == AsciiStepOrder.Diagonal45)
            {
                Vector3 delta = destPos - startPos;
                float diagDist = Mathf.Min(Mathf.Abs(delta.x), Mathf.Abs(delta.y));
                float signX = Mathf.Sign(delta.x);
                float signY = Mathf.Sign(delta.y);

                Vector3 diagEnd = startPos + new Vector3(signX * diagDist, signY * diagDist, 0f);
                if ((diagEnd - startPos).sqrMagnitude > 0.00001f)
                {
                    yield return StartCoroutine(MoveStiffSegment(diagEnd, speed, partSr, activeFrames, activeInterval));
                }

                Vector3 finalTarget = new Vector3(destPos.x, destPos.y, startPos.z);
                if ((finalTarget - transform.position).sqrMagnitude > 0.00001f)
                {
                    yield return StartCoroutine(MoveStiffSegment(finalTarget, speed, partSr, activeFrames, activeInterval));
                }
            }
            else
            {
                yield return StartCoroutine(MoveStiffSegment(destPos, speed, partSr, activeFrames, activeInterval));
            }

            isMoving = false;
        }
        else if (preset.fixedDuration > 0f)
        {
            float elapsed = 0f;
            while (elapsed < preset.fixedDuration)
            {
                elapsed += Time.deltaTime;
                TickSpriteFrames(partSr, activeFrames, activeInterval);
                yield return null;
            }
        }
        else if (activeFrames != null && activeFrames.Count > 1)
        {
            float animDuration = activeFrames.Count * Mathf.Max(0.01f, activeInterval);
            float elapsed = 0f;
            while (elapsed < animDuration)
            {
                elapsed += Time.deltaTime;
                TickSpriteFrames(partSr, activeFrames, activeInterval);
                yield return null;
            }
        }

        if (state == PlayerFlowState.Entrance || state == PlayerFlowState.Walking)
        {
            ResetToStandingVisuals(partSr);
            SetState(PlayerFlowState.Waiting);
        }

        activeRoutine = null;
        onComplete?.Invoke();
    }

    private float ComputeStepDistance(Vector3 start, Vector3 end, AsciiStepOrder order)
    {
        if (order == AsciiStepOrder.XThenY || order == AsciiStepOrder.YThenX)
        {
            return Mathf.Abs(end.x - start.x) + Mathf.Abs(end.y - start.y) + Mathf.Abs(end.z - start.z);
        }
        if (order == AsciiStepOrder.Diagonal45)
        {
            float dx = Mathf.Abs(end.x - start.x);
            float dy = Mathf.Abs(end.y - start.y);
            float diag = Mathf.Min(dx, dy);
            float straight = Mathf.Abs(dx - dy);
            return diag * Mathf.Sqrt(2f) + straight;
        }
        return Vector3.Distance(start, end);
    }

    private IEnumerator MoveStiffSegment(
        Vector3 segmentTarget,
        float speed,
        SpriteRenderer targetSr,
        List<Sprite> frames,
        float interval)
    {
        while ((transform.position - segmentTarget).sqrMagnitude > 0.00001f)
        {
            Vector3 prevPos = transform.position;
            Vector3 nextPos = Vector3.MoveTowards(prevPos, segmentTarget, speed * Time.deltaTime);
            float dx = nextPos.x - prevPos.x;
            if (Mathf.Abs(dx) > 0.00001f)
            {
                SetLegsFacingFromDeltaX(dx);
            }
            transform.position = nextPos;
            TickSpriteFrames(targetSr, frames, interval);
            yield return null;
        }
        float finalDx = segmentTarget.x - transform.position.x;
        if (Mathf.Abs(finalDx) > 0.00001f)
        {
            SetLegsFacingFromDeltaX(finalDx);
        }
        transform.position = segmentTarget;
    }

    private void TickSpriteFrames(SpriteRenderer targetSr, List<Sprite> frames, float interval)
    {
        if (targetSr == null || frames == null || frames.Count == 0) { return; }
        frameTimer += Time.deltaTime;
        float step = Mathf.Max(0.01f, interval);
        if (frameTimer >= step)
        {
            frameTimer -= step;
            frameIndex = (frameIndex + 1) % frames.Count;
            targetSr.sprite = frames[frameIndex];
        }
    }

    public void Die(string reason)
    {
        if (sceneFlow == null) { sceneFlow = FindAnyObjectByType<PlayerSceneFlow>(); }
        PlayerMotionPreset matchedPreset = sceneFlow != null ? sceneFlow.ResolveDeathPreset(reason) : null;
        DieWithPreset(reason, matchedPreset);
    }

    public void DieWithPreset(string reason, PlayerMotionPreset deathPreset)
    {
        if (isDyingSequenceRunning) { return; }
        isDead = true;
        hp = 0;
        NotifyHealthChanged();

        if (logPlayerDebug)
        {
            Debug.Log($"[Player] Died by '{reason}' (preset='{deathPreset?.label ?? "default"}').");
        }
        StartCoroutine(SingleDyingFadeSequence(deathPreset));
    }

    private IEnumerator SingleDyingFadeSequence(PlayerMotionPreset preset)
    {
        isDyingSequenceRunning = true;
        isPlayingDeath = true;
        SetState(PlayerFlowState.Dying);

        if (preset != null)
        {
            yield return StartCoroutine(ExecutePresetRoutine(PlayerFlowState.Dying, preset));
        }
        else
        {
            CacheRendererColors();
            yield return StartCoroutine(DieAnim());
        }

        if (blackFadeSprite != null)
        {
            blackFadeSprite.gameObject.SetActive(true);
            Color c = blackFadeSprite.color;
            c.a = 0f;
            blackFadeSprite.color = c;

            float elapsed = 0f;
            float duration = Mathf.Max(0.0001f, fadeToBlackDuration);
            while (elapsed < duration)
            {
                elapsed += Time.deltaTime;
                c.a = Mathf.Clamp01(elapsed / duration);
                blackFadeSprite.color = c;
                yield return null;
            }
            c.a = 1f;
            blackFadeSprite.color = c;
        }

        isPlayingDeath = false;
        SceneManager.LoadScene(firstSceneBuildIndex);
    }

    public IEnumerator DieAnim(float jumpHeight = 0.5f, float duration = 0.55f)
    {
        isPlayingDeath = true;

        Vector3 startPos = transform.position;
        Vector3 peakPos = startPos + new Vector3(0f, jumpHeight, 0f);
        Quaternion startRot = transform.rotation;
        Quaternion endRot = startRot * Quaternion.Euler(0f, 0f, 180f);

        SpriteRenderer sr = defaultSpriteRenderer != null ? defaultSpriteRenderer : GetComponentInChildren<SpriteRenderer>();
        Color startSrColor = sr != null ? sr.color : Color.white;

        float halfDuration = Mathf.Max(0.0001f, duration * 0.5f);

        float elapsed = 0f;
        while (elapsed < halfDuration)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / halfDuration);
            transform.position = Vector3.MoveTowards(startPos, peakPos, Vector3.Distance(startPos, peakPos) * t);
            transform.rotation = Quaternion.Lerp(startRot, endRot, t * 0.5f);
            if (sr != null) { sr.color = Color.Lerp(startSrColor, Color.red, t); }
            yield return null;
        }
        transform.position = peakPos;

        elapsed = 0f;
        while (elapsed < halfDuration)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / halfDuration);
            transform.position = Vector3.MoveTowards(peakPos, startPos, Vector3.Distance(peakPos, startPos) * t);
            transform.rotation = Quaternion.Lerp(startRot, endRot, 0.5f + t * 0.5f);
            if (sr != null) { sr.color = Color.Lerp(startSrColor, Color.red, 1f); }
            yield return null;
        }
        transform.position = startPos;
        transform.rotation = endRot;
        if (sr != null) { sr.color = Color.Lerp(startSrColor, Color.red, 1f); }

        isPlayingDeath = false;
    }

    public IEnumerator MoveLunge(float deltaX, float deltaY, float duration = 0.12f)
    {
        SyncEquippedWeaponVisuals();
        SetLegsFacingFromDeltaX(deltaX);
        isMoving = true;

        Vector3 startPos = transform.position;
        Vector3 targetPos = startPos + new Vector3(deltaX, deltaY, 0f);
        float halfDuration = Mathf.Max(0.0001f, duration * 0.5f);

        float elapsed = 0f;
        while (elapsed < halfDuration)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / halfDuration);
            transform.position = Vector3.MoveTowards(startPos, targetPos, Vector3.Distance(startPos, targetPos) * t);
            yield return null;
        }
        transform.position = targetPos;

        elapsed = 0f;
        while (elapsed < halfDuration)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / halfDuration);
            transform.position = Vector3.MoveTowards(targetPos, startPos, Vector3.Distance(targetPos, startPos) * t);
            yield return null;
        }
        transform.position = startPos;

        isMoving = false;
    }
}