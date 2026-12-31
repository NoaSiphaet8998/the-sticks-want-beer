using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

public class SceneItemPickups : MonoBehaviour
{
    [Serializable]
    public class ScenePickupEntry
    {
        [Tooltip("Item ID matching an entry in ItemList.json.")]
        public string itemId = "wild_berry";
        [Min(1)]
        public int amount = 1;

        [Header("Scene Objects")]
        [Tooltip("Visual target GameObject (kept active; only its hint animation is toggled).")]
        public GameObject targetObject;
        [Tooltip("Optional Transform the player walks to before interacting. Falls back to targetObject, then clickArea.")]
        public Transform walkDestination;
        [Tooltip("Hint/indicator animation surrounding the GameObject; hidden when taken or while interaction is locked.")]
        public Animator surroundingAnimator;
        [Tooltip("Detection range for clicking this pickup.")]
        public RectTransform clickArea;

        [Header("Player Pickup Animation (Optional)")]
        [Tooltip("SpriteRenderer on the player used to play the pre-pickup frame animation.")]
        public SpriteRenderer pickupSpriteRenderer;
        [Tooltip("Default player sprite restored before and after the pickup animation.")]
        public Sprite playerDefaultSprite;
        [Tooltip("Frames played after arriving and before granting the item. Leave empty to skip.")]
        public Sprite[] pickupAnimationFrames;
        [Min(0.01f)]
        [Tooltip("Playback speed in frames per second.")]
        public float pickupAnimationFps = 12f;

        [Header("State Sprites")]
        [Tooltip("Sprite shown before the item is taken.")]
        public Sprite beforeTakenSprite;
        [Tooltip("Sprite shown after the item is taken. Leave empty to set sprite to null.")]
        public Sprite afterTakenSprite;

        [HideInInspector]
        public bool isTaken = false;
        [HideInInspector]
        public bool isPlayingPickupAnimation = false;
    }

    [Header("Player & Scene Flow")]
    public Player player;
    public PlayerSceneFlow sceneFlow;

    [Header("Per-Scene Interactable Pickups")]
    [Tooltip("Add one entry per clickable item pickup in this scene.")]
    public List<ScenePickupEntry> interactables = new List<ScenePickupEntry>();

    [Header("Click Detection")]
    [Tooltip("Set to Canvas camera if clickArea is on Screen Space - Camera or World Space; leave null for standalone/Overlay.")]
    public Camera uiCamera;
    [Tooltip("If true, clicking a UI element in front blocks world/pickup clicks.")]
    public bool blockWhenPointerOverUI = false;

    [Header("Debug & Gizmos")]
    public bool showClickAreaGizmos = true;
    public bool logClickDebug = true;

    private ScenePickupEntry awaitingFullInventoryEntry;
    private readonly HashSet<ScenePickupEntry> activeAnimationEntries = new HashSet<ScenePickupEntry>();
    private readonly Vector3[] gizmoCorners = new Vector3[4];
    private bool lastCanInteractState = false;
    private bool hasCachedInteractState = false;
    private BanditEncounterController banditEncounter;

    private bool IsAnyPickupAnimating => activeAnimationEntries.Count > 0;

    private void OnEnable()
    {
        if (player == null) { player = FindAnyObjectByType<Player>(); }
        if (sceneFlow == null) { sceneFlow = FindAnyObjectByType<PlayerSceneFlow>(); }
        if (banditEncounter == null) { banditEncounter = FindAnyObjectByType<BanditEncounterController>(); }
        if (InventoryManager.Instance != null)
        {
            InventoryManager.Instance.OnInventoryChanged += HandleInventoryChangedForPendingPickup;
        }
        ApplyAllVisualStates();
    }

    private void OnDisable()
    {
        if (InventoryManager.Instance != null)
        {
            InventoryManager.Instance.OnInventoryChanged -= HandleInventoryChangedForPendingPickup;
        }
    }

    private void Start()
    {
        if (player == null) { player = FindAnyObjectByType<Player>(); }
        if (sceneFlow == null) { sceneFlow = FindAnyObjectByType<PlayerSceneFlow>(); }
        if (banditEncounter == null) { banditEncounter = FindAnyObjectByType<BanditEncounterController>(); }
        ApplyAllVisualStates();
    }

    private void Update()
    {
        if (interactables == null || interactables.Count == 0) { return; }

        bool canInteract = CanInteractWithPickups();
        if (!hasCachedInteractState || canInteract != lastCanInteractState)
        {
            hasCachedInteractState = true;
            lastCanInteractState = canInteract;
            ApplyAllVisualStates();
        }

        if (banditEncounter != null && banditEncounter.IsWaitingForHandover) { return; }
        if (DialogueManager.Instance != null && DialogueManager.Instance.IsDialogueActive) { return; }

        if (Input.GetMouseButtonDown(0))
        {
            if (MemoryBookUI.IsBlockingWorldClick()) { return; }
            if (IsAnyPickupAnimating) { return; }

            bool isQueuedPickupWalk = player != null &&
                !player.isDead &&
                !player.battleActive &&
                sceneFlow != null &&
                !sceneFlow.IsExitQueued &&
                (player.CurrentState == PlayerFlowState.Waiting ||
                (player.CurrentState == PlayerFlowState.Walking &&
                sceneFlow.IsWalkingForQueue));

            if (!canInteract && !isQueuedPickupWalk) { return; }

            if (blockWhenPointerOverUI && EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())
            {
                return;
            }

            for (int i = 0; i < interactables.Count; i++)
            {
                ScenePickupEntry entry = interactables[i];
                if (entry == null || entry.clickArea == null) { continue; }

                if (RectTransformUtility.RectangleContainsScreenPoint(entry.clickArea, Input.mousePosition, uiCamera))
                {
                    if (entry.isTaken || entry.isPlayingPickupAnimation) { break; }
                    if (entry.targetObject != null && !entry.targetObject.activeInHierarchy) { break; }

                    Vector3 walkDest = GetWalkDestination(entry);
                    if (sceneFlow != null && player != null)
                    {
                        sceneFlow.EnqueuePickupWalk(entry, walkDest, arrivedEntry => StartCoroutine(CollectAfterAnimationRoutine(arrivedEntry)));
                    }
                    else
                    {
                        StartCoroutine(CollectAfterAnimationRoutine(entry));
                    }
                    break;
                }
            }
        }
    }

    private bool CanInteractWithPickups()
    {
        if (IsAnyPickupAnimating) { return false; }
        if (banditEncounter == null) { banditEncounter = FindAnyObjectByType<BanditEncounterController>(); }
        if (banditEncounter != null && banditEncounter.IsWaitingForHandover) { return false; }
        if (DialogueManager.Instance != null && DialogueManager.Instance.IsDialogueActive) { return false; }
        if (player != null && (player.isDead || player.battleActive)) { return false; }
        return player == null || player.CanInteractWithWorld;
    }

    private Vector3 GetWalkDestination(ScenePickupEntry entry)
    {
        if (entry.walkDestination != null) { return entry.walkDestination.position; }
        if (entry.targetObject != null) { return entry.targetObject.transform.position; }
        return entry.clickArea.position;
    }

    private SpriteRenderer ResolveTargetSpriteRenderer(ScenePickupEntry entry)
    {
        if (entry == null || entry.targetObject == null) { return null; }
        return entry.targetObject.GetComponentInChildren<SpriteRenderer>();
    }

    private void RestorePlayerDefaultSprite(ScenePickupEntry entry)
    {
        if (entry == null || entry.pickupSpriteRenderer == null) { return; }
        entry.pickupSpriteRenderer.sprite = entry.playerDefaultSprite;
    }

    private IEnumerator CollectAfterAnimationRoutine(ScenePickupEntry entry)
    {
        if (entry == null || entry.isTaken || entry.isPlayingPickupAnimation) { yield break; }

        if (player != null && (player.isDead || player.battleActive))
        {
            RestorePlayerDefaultSprite(entry);
            yield break;
        }

        entry.isPlayingPickupAnimation = true;
        activeAnimationEntries.Add(entry);
        RestorePlayerDefaultSprite(entry);
        ApplyAllVisualStates();

        try
        {
            yield return StartCoroutine(PlayOptionalPickupAnimation(entry));

            if (entry.isTaken) { yield break; }
            if (player != null && (player.isDead || player.battleActive)) { yield break; }

            TryCollect(entry);
        }
        finally
        {
            RestorePlayerDefaultSprite(entry);
            entry.isPlayingPickupAnimation = false;
            activeAnimationEntries.Remove(entry);
            ApplyAllVisualStates();
        }
    }

    private IEnumerator PlayOptionalPickupAnimation(ScenePickupEntry entry)
    {
        if (entry.pickupSpriteRenderer == null) { yield break; }
        if (entry.pickupAnimationFrames == null || entry.pickupAnimationFrames.Length == 0) { yield break; }

        float frameDuration = 1f / Mathf.Max(0.01f, entry.pickupAnimationFps);

        for (int i = 0; i < entry.pickupAnimationFrames.Length; i++)
        {
            if (player != null && (player.isDead || player.battleActive)) { yield break; }

            Sprite frame = entry.pickupAnimationFrames[i];
            if (frame != null)
            {
                entry.pickupSpriteRenderer.sprite = frame;
            }

            float elapsed = 0f;
            while (elapsed < frameDuration)
            {
                if (player != null && (player.isDead || player.battleActive)) { yield break; }
                elapsed += Time.deltaTime;
                yield return null;
            }
        }
    }

    public void TryCollect(ScenePickupEntry entry)
    {
        if (entry == null || entry.isTaken) { return; }
        if (InventoryManager.Instance == null) { return; }

        awaitingFullInventoryEntry = entry;
        bool added = InventoryManager.Instance.AddItem(entry.itemId, entry.amount);

        if (added)
        {
            MarkEntryTaken(entry);
        }
    }

    private void HandleInventoryChangedForPendingPickup()
    {
        if (awaitingFullInventoryEntry != null && !awaitingFullInventoryEntry.isTaken)
        {
            MarkEntryTaken(awaitingFullInventoryEntry);
        }
        awaitingFullInventoryEntry = null;
    }

    public void MarkEntryTaken(ScenePickupEntry entry)
    {
        if (entry == null) { return; }
        entry.isTaken = true;
        ApplyEntryVisualState(entry);
    }

    public void ResetEntry(ScenePickupEntry entry)
    {
        if (entry == null) { return; }
        entry.isTaken = false;
        entry.isPlayingPickupAnimation = false;
        activeAnimationEntries.Remove(entry);
        RestorePlayerDefaultSprite(entry);
        ApplyEntryVisualState(entry);
    }

    public void ApplyAllVisualStates()
    {
        if (interactables == null) { return; }
        foreach (ScenePickupEntry entry in interactables)
        {
            if (entry != null)
            {
                ApplyEntryVisualState(entry);
            }
        }
    }

    private void ApplyEntryVisualState(ScenePickupEntry entry)
    {
        SpriteRenderer sr = ResolveTargetSpriteRenderer(entry);
        if (sr != null)
        {
            if (entry.isTaken)
            {
                sr.sprite = entry.afterTakenSprite;
            }
            else if (!entry.isPlayingPickupAnimation && entry.beforeTakenSprite != null)
            {
                sr.sprite = entry.beforeTakenSprite;
            }
        }

        bool canInteractNow = CanInteractWithPickups();
        bool showHintEffect = !entry.isTaken && !entry.isPlayingPickupAnimation && canInteractNow;

        if (entry.surroundingAnimator != null)
        {
            entry.surroundingAnimator.enabled = showHintEffect;
            entry.surroundingAnimator.gameObject.SetActive(showHintEffect);

            SpriteRenderer parentSprite = null;
            if (entry.surroundingAnimator.transform.parent != null)
            {
                parentSprite = entry.surroundingAnimator.transform.parent.GetComponent<SpriteRenderer>();
            }
            if (parentSprite == null)
            {
                parentSprite = entry.surroundingAnimator.GetComponent<SpriteRenderer>();
            }

            if (parentSprite != null)
            {
                parentSprite.enabled = showHintEffect;
                parentSprite.color = Color.white;
            }
        }
    }

    private void OnDrawGizmos()
    {
        if (!showClickAreaGizmos || interactables == null) { return; }

        for (int i = 0; i < interactables.Count; i++)
        {
            ScenePickupEntry entry = interactables[i];
            if (entry == null || entry.clickArea == null) { continue; }

            entry.clickArea.GetWorldCorners(gizmoCorners);
            Color lineColor = entry.isTaken
                ? new Color(0.6f, 0.6f, 0.6f, 0.6f)
                : new Color(0.15f, 0.95f, 0.45f, 0.9f);

            Gizmos.color = lineColor;
            Gizmos.DrawLine(gizmoCorners[0], gizmoCorners[1]);
            Gizmos.DrawLine(gizmoCorners[1], gizmoCorners[2]);
            Gizmos.DrawLine(gizmoCorners[2], gizmoCorners[3]);
            Gizmos.DrawLine(gizmoCorners[3], gizmoCorners[0]);
        }
    }
}