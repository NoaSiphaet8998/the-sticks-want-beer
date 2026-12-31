using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;

public class PlayerSceneFlow : MonoBehaviour
{
    public Player player;
    public FightState fightState;
    public Enemies enemies;
    public SceneItemPickups scenePickups;

    [Header("Pre-Entrance Fade In")]
    public bool fadeInBeforeEntrance = true;
    public float preEntranceFadeDuration = 0.75f;

    [Header("Scene Type & Battle Flow")]
    [Tooltip("True if this scene starts directly into a battle walk (skips Waiting before battle).")]
    public bool battleOnlyScene = false;
    [Tooltip("Walk preset used when moving to battle position in a battle-only or triggered battle scene.")]
    public PlayerMotionPreset battleWalkPreset;
    [Tooltip("Optional battle object/panel activated once battle walk completes.")]
    public GameObject battleRootToActivate;

    [Header("Per-Scene Animation Presets")]
    public PlayerMotionPreset entrancePreset = new PlayerMotionPreset { label = "Entrance" };
    public PlayerMotionPreset exitPreset = new PlayerMotionPreset { label = "Exit" };
    [Tooltip("Optional waypoints walked in order before exitPreset.startPosition / exitPreset starts (e.g. Midpoint A -> Midpoint B).")]
    public List<Vector3> exitMidpoints = new List<Vector3>();
    [Header("Exit Horizontal Midline")]
    [Tooltip("If true, player moves vertically to exitMidlineY first, then horizontally toward the exit before playing exitPreset.")]
    public bool useExitHorizontalMidline = false;
    [Tooltip("World Y coordinate of the horizontal midline.")]
    public float exitMidlineY = 0f;
    [Tooltip("Multiple possible death animations in this scene; matched by reason/enemy name or falls back to first entry.")]
    public List<SceneDeathAnimationEntry> sceneDeathAnimations = new List<SceneDeathAnimationEntry>();

    [Header("Pickup Walk Settings")]
    public float pickupWalkSpeed = 240f;
    public AsciiStepOrder pickupStepOrder = AsciiStepOrder.XThenY;
    public List<Sprite> pickupWalkLegFrames = new List<Sprite>();
    [Min(0.01f)]
    public float pickupWalkFrameInterval = 0.12f;
    public string pickupWalkAnimatorState = "";

    [Header("Scene Exit Zone (Right Edge vs Indoor Door Rect)")]
    [Tooltip("Allows clicking the exit zone to advance when no battle is active or no enemies exist in the scene.")]
    public bool allowRightEdgeExitWithoutFight = true;
    [Tooltip("If true (indoor scenes), ignores the right-edge viewport zone and only triggers exit when clicking inside doorExitRect.")]
    public bool useDoorRectExit = false;
    [Tooltip("RectTransform representing the door out in indoor environments.")]
    public RectTransform doorExitRect;
    [Tooltip("Optional Canvas camera override; auto-resolved from parent Canvas when left null.")]
    public Camera doorExitCamera;

    [Header("Outdoor Right-Edge Viewport Bounds (Used When useDoorRectExit is False)")]
    [Range(0f, 1f)]
    public float rightEdgeMinViewportX = 0.88f;
    [Range(0f, 1f)]
    public float clickAreaMinViewportY = 0f;
    [Range(0f, 1f)]
    public float clickAreaMaxViewportY = 1f;
    public RectTransform allowedExitClickArea;
    public bool blockExitClickWhenOverUI = false;
    public bool showExitZoneGizmo = true;

    [Header("Scene Exit Settings")]
    [Tooltip("-1 loads buildIndex + 1; otherwise loads this exact build index.")]
    public int nextSceneIndexOverride = -1;

    [Header("Debug")]
    public bool logFlowDebug = true;

    private enum QueuedActionKind
    {
        WalkAndCollectPickup,
        WalkAndCollectDropped,
        WalkAndStartDialogue,
        ExitScene
    }

    private struct QueuedSceneAction
    {
        public QueuedActionKind kind;
        public SceneItemPickups.ScenePickupEntry pickupEntry;
        public DroppedItemWorldPickup droppedPickup;
        public Vector3 destination;
        public Action<SceneItemPickups.ScenePickupEntry> onArrivePickup;
        public Action onArriveCallback;
        public int targetSceneIndex;
    }

    private bool exitingScene = false;
    private bool exitQueued = false;
    private bool isProcessingQueue = false;
    private bool isWalkingForQueue = false;
    private bool entranceComplete = false;
    private readonly List<QueuedSceneAction> actionQueue = new List<QueuedSceneAction>();

    public bool IsWalkingForQueue => isWalkingForQueue;
    public bool IsExitQueued => exitQueued;
    public bool HasActiveCombatInScene =>
        fightState != null && enemies != null && enemies.MobCount > 0 && !enemies.AllDead;

    public bool EntranceComplete => entranceComplete;

    private void Start()
    {
        if (player == null) { player = FindAnyObjectByType<Player>(); }
        if (fightState == null) { fightState = FindAnyObjectByType<FightState>(); }
        if (enemies == null) { enemies = FindAnyObjectByType<Enemies>(); }
        if (scenePickups == null) { scenePickups = FindAnyObjectByType<SceneItemPickups>(); }

        if (player != null)
        {
            if (player.sceneFlow == null) { player.sceneFlow = this; }
            if (player.blackFadeSprite == null && fightState != null)
            {
                player.blackFadeSprite = fightState.blackFadeSprite;
            }
            if (fightState != null)
            {
                player.fadeToBlackDuration = fightState.fadeToBlackDuration;
                player.firstSceneBuildIndex = fightState.defeatSceneIndex;
            }

            if (fadeInBeforeEntrance && player.blackFadeSprite != null)
            {
                player.blackFadeSprite.gameObject.SetActive(true);
                Color startFade = player.blackFadeSprite.color;
                startFade.a = 1f;
                player.blackFadeSprite.color = startFade;
            }

            if (!HasActiveCombatInScene && !battleOnlyScene)
            {
                player.battleActive = false;
            }
        }

        if (logFlowDebug)
        {
            Debug.Log($"[PlayerSceneFlow] Start on '{SceneManager.GetActiveScene().name}' (battleOnlyScene={battleOnlyScene}, hasCombat={HasActiveCombatInScene}, useDoorRectExit={useDoorRectExit}).");
        }
        if (fightState != null && fightState.cntrls != null)
        {
            fightState.cntrls.SetActive(false);
        }

        StartCoroutine(RunSceneEntryFlow());
    }

    private void Update()
    {
        if (!allowRightEdgeExitWithoutFight || !entranceComplete || exitingScene || exitQueued) { return; }
        if (player == null || player.isDead || player.battleActive || player.IsInDialogue) { return; }

        if (fightState != null && fightState.IsHandlingVictoryExit) { return; }
        if (MemoryBookUI.IsBlockingWorldClick()) { return; }
        ChestUI activeChest = FindAnyObjectByType<ChestUI>(); if (activeChest != null && activeChest.IsBlockingPlayerActions) { return; }

        if (Input.GetMouseButtonDown(0))
        {
            if (blockExitClickWhenOverUI && EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())
            {
                if (logFlowDebug)
                {
                    Debug.Log("[PlayerSceneFlow] Exit click blocked because blockExitClickWhenOverUI=true and pointer is over UI.");
                }
                return;
            }

            if (IsClickInAllowedRightRegion(Input.mousePosition))
            {
                if (logFlowDebug)
                {
                    Debug.Log($"[PlayerSceneFlow] Exit zone click accepted at {Input.mousePosition}; queueing exit.");
                }
                QueueOrBeginExitToNextScene();
            }
        }
    }

    public static Camera ResolveCanvasCamera(RectTransform rect, Camera explicitCam)
    {
        if (explicitCam != null) { return explicitCam; }
        if (rect == null) { return null; }

        Canvas parentCanvas = rect.GetComponentInParent<Canvas>();
        if (parentCanvas == null) { return Camera.main; }

        if (parentCanvas.renderMode == RenderMode.ScreenSpaceOverlay)
        {
            return null;
        }

        return parentCanvas.worldCamera != null ? parentCanvas.worldCamera : Camera.main;
    }

    private bool IsClickInAllowedRightRegion(Vector2 screenPos)
    {
        if (useDoorRectExit)
        {
            if (doorExitRect == null)
            {
                if (logFlowDebug) { Debug.LogWarning("[PlayerSceneFlow] useDoorRectExit is true, but doorExitRect is NULL."); }
                return false;
            }
            if (!doorExitRect.gameObject.activeInHierarchy)
            {
                if (logFlowDebug) { Debug.LogWarning($"[PlayerSceneFlow] doorExitRect '{doorExitRect.name}' is inactive in hierarchy."); }
                return false;
            }

            Camera cam = ResolveCanvasCamera(doorExitRect, doorExitCamera);
            bool hit = RectTransformUtility.RectangleContainsScreenPoint(doorExitRect, screenPos, cam);

            if (!hit && logFlowDebug)
            {
                Debug.Log($"[PlayerSceneFlow] Door click missed '{doorExitRect.name}' at screenPos={screenPos}, cam={(cam != null ? cam.name : "null (Overlay)")}, rectSize={doorExitRect.rect.size}.");
            }
            return hit;
        }

        if (Screen.width <= 0 || Screen.height <= 0) { return false; }

        float vx = screenPos.x / Screen.width;
        float vy = screenPos.y / Screen.height;

        bool inRightViewport = vx >= rightEdgeMinViewportX &&
                               vy >= clickAreaMinViewportY &&
                               vy <= clickAreaMaxViewportY;

        if (!inRightViewport) { return false; }

        if (allowedExitClickArea != null)
        {
            Camera cam = ResolveCanvasCamera(allowedExitClickArea, doorExitCamera);
            return RectTransformUtility.RectangleContainsScreenPoint(allowedExitClickArea, screenPos, cam);
        }

        return true;
    }

    public PlayerMotionPreset ResolveDeathPreset(string reason)
    {
        if (sceneDeathAnimations != null && sceneDeathAnimations.Count > 0)
        {
            if (!string.IsNullOrEmpty(reason))
            {
                for (int i = 0; i < sceneDeathAnimations.Count; i++)
                {
                    SceneDeathAnimationEntry entry = sceneDeathAnimations[i];
                    if (entry != null && !string.IsNullOrEmpty(entry.matchReasonOrEnemy) &&
                        string.Equals(entry.matchReasonOrEnemy, reason, StringComparison.OrdinalIgnoreCase))
                    {
                        if (logFlowDebug)
                        {
                            Debug.Log($"[PlayerSceneFlow] Matched death animation '{entry.entryLabel}' for reason '{reason}'.");
                        }
                        return entry.deathPreset;
                    }
                }
            }

            if (sceneDeathAnimations[0] != null && sceneDeathAnimations[0].deathPreset != null)
            {
                if (logFlowDebug)
                {
                    Debug.Log($"[PlayerSceneFlow] Using first scene death animation '{sceneDeathAnimations[0].entryLabel}' for reason '{reason}'.");
                }
                return sceneDeathAnimations[0].deathPreset;
            }
        }

        return null;
    }

    private IEnumerator RunSceneEntryFlow()
    {
        if (player == null)
        {
            Debug.LogWarning("[PlayerSceneFlow] Player reference is null.");
            yield break;
        }

        if (fadeInBeforeEntrance && player.blackFadeSprite != null)
        {
            if (logFlowDebug)
            {
                Debug.Log("[PlayerSceneFlow] [0: FadeIn] Fading from black before entrance.");
            }
            yield return StartCoroutine(player.FadeFromBlackRoutine(preEntranceFadeDuration));
        }

        if (logFlowDebug)
        {
            Debug.Log($"[PlayerSceneFlow] [1: Entrance] Starting entrance from {player.transform.position}.");
        }
        yield return StartCoroutine(player.ExecutePresetRoutine(PlayerFlowState.Entrance, entrancePreset));
        entranceComplete = true;

        if (logFlowDebug)
        {
            Debug.Log($"[PlayerSceneFlow] [1: Entrance] Finished entrance at {player.transform.position}.");
        }

        if (fightState != null && fightState.isFightFirstScene && HasActiveCombatInScene)
        {
            fightState.ActivateControlsAfterEntrance();
            if (scenePickups != null)
            {
                scenePickups.ApplyAllVisualStates();
            }
        }

        if (battleOnlyScene && HasActiveCombatInScene)
        {
            yield return StartCoroutine(BeginTriggeredBattleSequence());
            yield break;
        }

        player.battleActive = false;
        player.SetState(PlayerFlowState.Waiting);
        if (logFlowDebug)
        {
            Debug.Log("[PlayerSceneFlow] [2: Waiting] Ready.");
        }
        if (scenePickups != null)
        {
            scenePickups.ApplyAllVisualStates();
        }
    }

    public void EnqueuePickupWalk(SceneItemPickups.ScenePickupEntry entry, Vector3 destination, Action<SceneItemPickups.ScenePickupEntry> onArrive)
    {
        if (player == null || exitingScene || exitQueued || player.battleActive || player.isDead || entry == null)
        {
            if (logFlowDebug)
            {
                Debug.LogWarning($"[PlayerSceneFlow] Ignored EnqueuePickupWalk for '{entry?.itemId}' (exiting={exitingScene}, exitQueued={exitQueued}, battleActive={player?.battleActive}, isDead={player?.isDead}).");
            }
            return;
        }

        actionQueue.Add(new QueuedSceneAction
        {
            kind = QueuedActionKind.WalkAndCollectPickup,
            pickupEntry = entry,
            destination = destination,
            onArrivePickup = onArrive
        });

        if (logFlowDebug)
        {
            Debug.Log($"[PlayerSceneFlow] Queued pickup '{entry.itemId}' -> {destination}. Total queued actions: {actionQueue.Count}");
        }

        EnsureQueueRunning();
    }

    public void EnqueueDialogueWalk(Vector3 destination, Action onArrive)
    {
        if (player == null || exitingScene || exitQueued || player.battleActive || player.isDead) { return; }
        if (DialogueManager.Instance != null && DialogueManager.Instance.IsDialogueActive) { return; }

        actionQueue.Add(new QueuedSceneAction
        {
            kind = QueuedActionKind.WalkAndStartDialogue,
            destination = destination,
            onArriveCallback = onArrive
        });

        EnsureQueueRunning();
    }

    public void EnqueueDroppedItemWalk(DroppedItemWorldPickup dropped, Vector3 destination)
    {
        if (player == null || exitingScene || exitQueued || player.battleActive || player.isDead || dropped == null)
        {
            return;
        }

        actionQueue.Add(new QueuedSceneAction
        {
            kind = QueuedActionKind.WalkAndCollectDropped,
            droppedPickup = dropped,
            destination = destination
        });

        if (logFlowDebug)
        {
            Debug.Log($"[PlayerSceneFlow] Queued dropped item '{dropped.itemId}' -> {destination}. Total queued actions: {actionQueue.Count}");
        }

        EnsureQueueRunning();
    }

    public void QueueOrBeginExitToNextScene(int targetBuildIndexOverride = -999)
    {
        if (player == null || exitingScene || player.isDead) { return; }

        int resolvedIndex = targetBuildIndexOverride >= 0
            ? targetBuildIndexOverride
            : (nextSceneIndexOverride >= 0 ? nextSceneIndexOverride : SceneManager.GetActiveScene().buildIndex + 1);
        if (resolvedIndex >= SceneManager.sceneCountInBuildSettings)
        {
            resolvedIndex = 0;
        }

        if (exitQueued)
        {
            if (logFlowDebug)
            {
                Debug.Log("[PlayerSceneFlow] Exit already queued; ignoring duplicate exit click.");
            }
            return;
        }

        exitQueued = true;
        actionQueue.Add(new QueuedSceneAction
        {
            kind = QueuedActionKind.ExitScene,
            targetSceneIndex = resolvedIndex
        });

        if (logFlowDebug)
        {
            Debug.Log($"[PlayerSceneFlow] Exit to scene {resolvedIndex} added to queue after {actionQueue.Count - 1} pending action(s).");
        }

        EnsureQueueRunning();
    }

    private void EnsureQueueRunning()
    {
        if (!isProcessingQueue)
        {
            StartCoroutine(ProcessActionQueue());
        }
    }

    private IEnumerator ProcessActionQueue()
    {
        isProcessingQueue = true;

        while (actionQueue.Count > 0)
        {
            if (player == null || player.isDead || player.battleActive)
            {
                if (logFlowDebug)
                {
                    Debug.Log("[PlayerSceneFlow] Stopping queue due to player death or active battle.");
                }
                actionQueue.Clear();
                exitQueued = false;
                break;
            }

            QueuedSceneAction act = actionQueue[0];
            actionQueue.RemoveAt(0);

            if (act.kind == QueuedActionKind.WalkAndCollectPickup)
            {
                if (act.pickupEntry == null || act.pickupEntry.isTaken)
                {
                    if (logFlowDebug)
                    {
                        Debug.Log($"[PlayerSceneFlow] Skipping already-taken pickup '{act.pickupEntry?.itemId}'.");
                    }
                    continue;
                }

                PlayerMotionPreset walkPreset = BuildPickupWalkPreset($"Pickup_{act.pickupEntry.itemId}", act.destination);
                if (logFlowDebug)
                {
                    Debug.Log($"[PlayerSceneFlow] [3: Walking] Walking to pickup '{act.pickupEntry.itemId}' at {act.destination}. Remaining queued: {actionQueue.Count}");
                }

                isWalkingForQueue = true;
                yield return StartCoroutine(player.ExecutePresetRoutine(PlayerFlowState.Walking, walkPreset));
                isWalkingForQueue = false;

                if (logFlowDebug)
                {
                    Debug.Log($"[PlayerSceneFlow] Arrived at pickup '{act.pickupEntry.itemId}' ({player.transform.position}). Collecting.");
                }
                act.onArrivePickup?.Invoke(act.pickupEntry);

                if (actionQueue.Count == 0 && !exitingScene)
                {
                    player.SetState(PlayerFlowState.Waiting);
                }
            }
            else if (act.kind == QueuedActionKind.WalkAndStartDialogue)
            {
                if ((player.transform.position - act.destination).sqrMagnitude > 0.001f)
                {
                    PlayerMotionPreset walkPreset = BuildPickupWalkPreset("WalkToNPC", act.destination);
                    isWalkingForQueue = true;
                    yield return StartCoroutine(player.ExecutePresetRoutine(PlayerFlowState.Walking, walkPreset));
                    isWalkingForQueue = false;

                    if (actionQueue.Count == 0 && !exitingScene)
                    {
                        player.SetState(PlayerFlowState.Waiting);
                    }

                    act.onArriveCallback?.Invoke();
                }
            }
            else if (act.kind == QueuedActionKind.WalkAndCollectDropped)
            {
                if (act.droppedPickup == null) { continue; }

                PlayerMotionPreset walkPreset = BuildPickupWalkPreset($"Dropped_{act.droppedPickup.itemId}", act.destination);
                if (logFlowDebug)
                {
                    Debug.Log($"[PlayerSceneFlow] [3: Walking] Walking to dropped item '{act.droppedPickup.itemId}' at {act.destination}. Remaining queued: {actionQueue.Count}");
                }

                isWalkingForQueue = true;
                yield return StartCoroutine(player.ExecutePresetRoutine(PlayerFlowState.Walking, walkPreset));
                isWalkingForQueue = false;

                if (act.droppedPickup != null)
                {
                    act.droppedPickup.CollectDroppedItem();
                }

                if (actionQueue.Count == 0 && !exitingScene)
                {
                    player.SetState(PlayerFlowState.Waiting);
                }
            }
            else if (act.kind == QueuedActionKind.ExitScene)
            {
                yield return StartCoroutine(ExitRoutine(act.targetSceneIndex));
                yield break;
            }
        }

        isWalkingForQueue = false;
        isProcessingQueue = false;
        if (logFlowDebug)
        {
            Debug.Log("[PlayerSceneFlow] Action queue complete.");
        }
    }

    private PlayerMotionPreset BuildPickupWalkPreset(string label, Vector3 dest)
    {
        List<Sprite> frames = (pickupWalkLegFrames != null && pickupWalkLegFrames.Count > 0)
            ? pickupWalkLegFrames
            : player.defaultWalkLegFrames;
        float interval = (pickupWalkLegFrames != null && pickupWalkLegFrames.Count > 0)
            ? pickupWalkFrameInterval
            : player.defaultWalkLegInterval;
        string animState = !string.IsNullOrEmpty(pickupWalkAnimatorState)
            ? pickupWalkAnimatorState
            : player.defaultWalkLegAnimatorState;

        return new PlayerMotionPreset
        {
            label = label,
            partTarget = PlayerBodyPartTarget.LegsChild,
            overrideStartPosition = false,
            overrideEndPosition = true,
            endPosition = dest,
            moveSpeed = pickupWalkSpeed > 0f ? pickupWalkSpeed : 240f,
            stepOrder = pickupStepOrder,
            frameSprites = frames,
            frameInterval = interval,
            animatorStateName = animState
        };
    }

    public void TriggerBattle()
    {
        if (player == null || exitingScene || player.isDead || player.battleActive) { return; }
        if (!HasActiveCombatInScene)
        {
            if (logFlowDebug)
            {
                Debug.Log("[PlayerSceneFlow] TriggerBattle ignored because no enemies/fight exist in this scene.");
            }
            return;
        }

        actionQueue.Clear();
        exitQueued = false;
        isWalkingForQueue = false;
        StartCoroutine(BeginTriggeredBattleSequence());
    }

    private IEnumerator BeginTriggeredBattleSequence()
    {
        player.battleActive = true;
        if (logFlowDebug)
        {
            Debug.Log("[PlayerSceneFlow] Battle walk starting; battleActive=true.");
        }
        if (scenePickups != null)
        {
            scenePickups.ApplyAllVisualStates();
        }

        bool hasWalkStep = battleWalkPreset != null &&
            ((battleWalkPreset.overrideEndPosition && (battleWalkPreset.endPosition - player.transform.position).sqrMagnitude > 0.0001f) ||
             !string.IsNullOrEmpty(battleWalkPreset.animatorStateName) ||
             (battleWalkPreset.frameSprites != null && battleWalkPreset.frameSprites.Count > 0));

        if (hasWalkStep)
        {
            if (logFlowDebug)
            {
                Debug.Log($"[PlayerSceneFlow] [3: Walking] Walking to battle position from {player.transform.position}.");
            }
            yield return StartCoroutine(player.ExecutePresetRoutine(PlayerFlowState.Walking, battleWalkPreset));
            if (logFlowDebug)
            {
                Debug.Log($"[PlayerSceneFlow] Arrived at battle position {player.transform.position}.");
            }
        }

        if (battleRootToActivate != null)
        {
            battleRootToActivate.SetActive(true);
        }

        if (fightState != null)
        {
            fightState.StartBattleAfterWalk();
        }
    }

    public void NotifyBattleEnded()
    {
        if (player == null) { return; }
        player.battleActive = false;
        if (!exitingScene && !player.isDead)
        {
            player.SetState(PlayerFlowState.Waiting);
            if (logFlowDebug)
            {
                Debug.Log("[PlayerSceneFlow] Battle ended -> Waiting.");
            }
            if (scenePickups != null)
            {
                scenePickups.ApplyAllVisualStates();
            }
        }
    }

    private IEnumerator ExitRoutine(int targetIndex)
    {
        exitingScene = true;
        player.battleActive = false;

        if (useExitHorizontalMidline)
        {
            Vector3 currentPos = player.transform.position;
            Vector3 midlineSpot = new Vector3(currentPos.x, exitMidlineY, currentPos.z);

            if ((currentPos - midlineSpot).sqrMagnitude > 0.0001f)
            {
                PlayerMotionPreset walkToMidlineY = BuildPickupWalkPreset("WalkToExitMidlineY", midlineSpot);
                walkToMidlineY.stepOrder = AsciiStepOrder.YThenX;
                if (logFlowDebug)
                {
                    Debug.Log($"[PlayerSceneFlow] [3: Walking] Moving to horizontal midline Y={exitMidlineY} from {currentPos} -> {midlineSpot}.");
                }
                isWalkingForQueue = true;
                yield return StartCoroutine(player.ExecutePresetRoutine(PlayerFlowState.Walking, walkToMidlineY));
                isWalkingForQueue = false;
            }

            Vector3 exitHorizontalTarget = (exitPreset != null && exitPreset.overrideStartPosition)
                ? new Vector3(exitPreset.startPosition.x, exitMidlineY, currentPos.z)
                : new Vector3(
                    (exitPreset != null && exitPreset.overrideEndPosition) ? exitPreset.endPosition.x : player.transform.position.x,
                    exitMidlineY,
                    currentPos.z
                );

            if ((player.transform.position - exitHorizontalTarget).sqrMagnitude > 0.0001f)
            {
                PlayerMotionPreset walkAlongMidlineX = BuildPickupWalkPreset("WalkAlongExitMidlineX", exitHorizontalTarget);
                walkAlongMidlineX.stepOrder = AsciiStepOrder.XThenY;
                if (logFlowDebug)
                {
                    Debug.Log($"[PlayerSceneFlow] [3: Walking] Moving along horizontal midline to {exitHorizontalTarget}.");
                }
                isWalkingForQueue = true;
                yield return StartCoroutine(player.ExecutePresetRoutine(PlayerFlowState.Walking, walkAlongMidlineX));
                isWalkingForQueue = false;
            }
        }

        if (exitPreset != null && exitPreset.overrideStartPosition)
        {
            Vector3 desiredExitStart = exitPreset.startPosition;
            if ((player.transform.position - desiredExitStart).sqrMagnitude > 0.0001f)
            {
                PlayerMotionPreset walkToExitStart = BuildPickupWalkPreset("WalkToExitStart", desiredExitStart);
                if (logFlowDebug)
                {
                    Debug.Log($"[PlayerSceneFlow] [3: Walking] Walking from {player.transform.position} to exit startPosition {desiredExitStart} before exit animation.");
                }
                isWalkingForQueue = true;
                yield return StartCoroutine(player.ExecutePresetRoutine(PlayerFlowState.Walking, walkToExitStart));
                isWalkingForQueue = false;
            }
        }

        if (logFlowDebug)
        {
            Debug.Log($"[PlayerSceneFlow] [4: Exiting] Playing exit animation from {player.transform.position} -> scene {targetIndex}.");
        }

        yield return StartCoroutine(player.ExecutePresetRoutine(PlayerFlowState.Exiting, exitPreset));

        if (logFlowDebug)
        {
            Debug.Log($"[PlayerSceneFlow] [4: Exiting] Exit complete. Loading scene index {targetIndex}.");
        }
        SceneManager.LoadScene(targetIndex);
    }

    public void TriggerPlayerDeath(string reason = "hp_zero")
    {
        if (player == null) { return; }
        actionQueue.Clear();
        exitQueued = false;
        isWalkingForQueue = false;
        player.DieWithPreset(reason, ResolveDeathPreset(reason));
    }

    private void OnDrawGizmos()
    {
        if (!showExitZoneGizmo || !useDoorRectExit || doorExitRect == null) { return; }

        Vector3[] corners = new Vector3[4];
        doorExitRect.GetWorldCorners(corners);
        Gizmos.color = exitQueued ? new Color(0.2f, 1f, 0.4f, 0.9f) : new Color(1f, 0.75f, 0.15f, 0.9f);
        Gizmos.DrawLine(corners[0], corners[1]);
        Gizmos.DrawLine(corners[1], corners[2]);
        Gizmos.DrawLine(corners[2], corners[3]);
        Gizmos.DrawLine(corners[3], corners[0]);
    }
}