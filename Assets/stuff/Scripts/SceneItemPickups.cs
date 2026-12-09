using System;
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
        [Tooltip("Visual target GameObject for the player to click and walk to.")]
        public GameObject targetObject;
        [Tooltip("Animation surrounding the GameObject; hidden when taken or while world interaction is locked.")]
        public Animator surroundingAnimator;
        [Tooltip("Detection range for clicking this pickup.")]
        public RectTransform clickArea;

        [Header("State Sprites")]
        [Tooltip("Sprite shown before the item is taken.")]
        public Sprite beforeTakenSprite;
        [Tooltip("Sprite shown after the item is taken.")]
        public Sprite afterTakenSprite;

        [HideInInspector]
        public bool isTaken = false;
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
    private readonly Vector3[] gizmoCorners = new Vector3[4];
    private bool lastCanInteractState = false;
    private bool hasCachedInteractState = false;

    private void OnEnable()
    {
        if (player == null) { player = FindAnyObjectByType<Player>(); }
        if (sceneFlow == null) { sceneFlow = FindAnyObjectByType<PlayerSceneFlow>(); }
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
        ApplyAllVisualStates();
    }

    private void Update()
    {
        if (interactables == null || interactables.Count == 0) { return; }
        if (DialogueManager.Instance != null && DialogueManager.Instance.IsDialogueActive) { return; }

        bool canInteract = player == null || player.CanInteractWithWorld;
        if (!hasCachedInteractState || canInteract != lastCanInteractState)
        {
            hasCachedInteractState = true;
            lastCanInteractState = canInteract;
            ApplyAllVisualStates();
        }

        if (Input.GetMouseButtonDown(0))
        {
            bool isQueuedPickupWalk = player != null &&
                !player.isDead &&
                !player.battleActive &&
                sceneFlow != null &&
                !sceneFlow.IsExitQueued &&
                (player.CurrentState == PlayerFlowState.Waiting ||
                (player.CurrentState == PlayerFlowState.Walking &&
                sceneFlow.IsWalkingForQueue));

            if (!canInteract && !isQueuedPickupWalk)
            {
                if (logClickDebug)
                {
                    Debug.Log($"[SceneItemPickups] Click ignored; player state='{player?.CurrentState}', battleActive={player?.battleActive}, isDead={player?.isDead}, isQueuedPickupWalk={isQueuedPickupWalk}.");
                }
                return;
            }

            if (blockWhenPointerOverUI && EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())
            {
                if (logClickDebug)
                {
                    Debug.Log("[SceneItemPickups] Click blocked by EventSystem UI.");
                }
                return;
            }

            bool hitAny = false;
            for (int i = 0; i < interactables.Count; i++)
            {
                ScenePickupEntry entry = interactables[i];
                if (entry == null || entry.clickArea == null) { continue; }

                if (RectTransformUtility.RectangleContainsScreenPoint(entry.clickArea, Input.mousePosition, uiCamera))
                {
                    hitAny = true;

                    if (entry.isTaken)
                    {
                        if (logClickDebug)
                        {
                            Debug.Log($"[SceneItemPickups] Hit #{i} ('{entry.itemId}'), already taken.");
                        }
                        break;
                    }

                    if (entry.targetObject != null && !entry.targetObject.activeInHierarchy)
                    {
                        if (logClickDebug)
                        {
                            Debug.Log($"[SceneItemPickups] Hit #{i} ('{entry.itemId}'), targetObject inactive.");
                        }
                        break;
                    }

                    Vector3 walkDest = entry.targetObject != null
                        ? entry.targetObject.transform.position
                        : entry.clickArea.position;

                    if (logClickDebug)
                    {
                        Debug.Log($"[SceneItemPickups] Hit #{i} ('{entry.itemId}' x{entry.amount}). Walking to {walkDest} before collecting.");
                    }

                    if (sceneFlow != null && player != null)
                    {
                        sceneFlow.EnqueuePickupWalk(entry, walkDest, arrivedEntry => TryCollect(arrivedEntry));
                    }
                    else
                    {
                        if (logClickDebug)
                        {
                            Debug.LogWarning("[SceneItemPickups] sceneFlow or player missing; collecting immediately.");
                        }
                        TryCollect(entry);
                    }
                    break;
                }
            }

            if (!hitAny && logClickDebug)
            {
                Debug.Log($"[SceneItemPickups] Click at {Input.mousePosition} hit no pickup clickArea.");
            }
        }
    }

    public void TryCollect(ScenePickupEntry entry)
    {
        if (entry == null || entry.isTaken) { return; }
        if (InventoryManager.Instance == null)
        {
            Debug.LogWarning("[SceneItemPickups] InventoryManager.Instance is missing.");
            return;
        }

        awaitingFullInventoryEntry = entry;
        bool added = InventoryManager.Instance.AddItem(entry.itemId, entry.amount);

        if (added)
        {
            if (logClickDebug)
            {
                Debug.Log($"[SceneItemPickups] Collected '{entry.itemId}' x{entry.amount} on arrival.");
            }
            MarkEntryTaken(entry);
        }
        else if (logClickDebug)
        {
            Debug.Log($"[SceneItemPickups] Inventory full on arrival for '{entry.itemId}' x{entry.amount}; awaiting Throw Out resolution.");
        }
    }

    private void HandleInventoryChangedForPendingPickup()
    {
        if (awaitingFullInventoryEntry != null && !awaitingFullInventoryEntry.isTaken)
        {
            if (logClickDebug)
            {
                Debug.Log($"[SceneItemPickups] Marking '{awaitingFullInventoryEntry.itemId}' taken after inventory change.");
            }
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
        Sprite chosenSprite = entry.isTaken ? entry.afterTakenSprite : entry.beforeTakenSprite;

        if (entry.targetObject != null && chosenSprite != null)
        {
            SpriteRenderer sr = entry.targetObject.GetComponentInChildren<SpriteRenderer>();
            if (sr != null) { sr.sprite = chosenSprite; }
        }

        bool canInteractNow = player == null || player.CanInteractWithWorld;
        bool showVisualEffect = !entry.isTaken && canInteractNow;

        if (entry.surroundingAnimator != null)
        {
            entry.surroundingAnimator.enabled = showVisualEffect;
            entry.surroundingAnimator.gameObject.SetActive(showVisualEffect);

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
                parentSprite.enabled = showVisualEffect;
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