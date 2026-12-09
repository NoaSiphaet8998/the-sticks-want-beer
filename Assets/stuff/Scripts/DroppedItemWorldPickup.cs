using UnityEngine;
using UnityEngine.EventSystems;

public class DroppedItemWorldPickup : MonoBehaviour
{
    public string itemId;
    public int amount = 1;
    public SpriteRenderer spriteRenderer;
    public RectTransform clickArea;
    public Camera uiCamera;
    public Player player;
    public PlayerSceneFlow sceneFlow;
    public bool logDroppedDebug = true;

    private void Awake()
    {
        if (spriteRenderer == null) { spriteRenderer = GetComponentInChildren<SpriteRenderer>(); }
        if (clickArea == null) { clickArea = GetComponentInChildren<RectTransform>(); }
        if (player == null) { player = FindAnyObjectByType<Player>(); }
        if (sceneFlow == null) { sceneFlow = FindAnyObjectByType<PlayerSceneFlow>(); }
    }

    public void Initialize(string id, int qty, Sprite gameSprite, Vector3 spawnPos, Player p, PlayerSceneFlow flow, Camera cam)
    {
        itemId = id;
        amount = Mathf.Max(1, qty);
        transform.position = spawnPos;
        player = p != null ? p : FindAnyObjectByType<Player>();
        sceneFlow = flow != null ? flow : FindAnyObjectByType<PlayerSceneFlow>();
        uiCamera = cam;

        if (spriteRenderer != null && gameSprite != null)
        {
            spriteRenderer.sprite = gameSprite;
            spriteRenderer.enabled = true;
        }

        if (logDroppedDebug)
        {
            Debug.Log($"[DroppedItemWorldPickup] Spawned '{itemId}' x{amount} at {spawnPos}.");
        }
    }

    private void Update()
    {
        if (!Input.GetMouseButtonDown(0)) { return; }
        if (player != null && (player.isDead || player.battleActive)) { return; }
        if (sceneFlow != null && sceneFlow.IsExitQueued) { return; }
        if (DialogueManager.Instance != null && DialogueManager.Instance.IsDialogueActive) { return; }

        bool canClick = player == null || player.CanInteractWithWorld ||
                        (player.CurrentState == PlayerFlowState.Walking && sceneFlow != null && sceneFlow.IsWalkingForQueue);
        if (!canClick) { return; }

        if (clickArea != null && RectTransformUtility.RectangleContainsScreenPoint(clickArea, Input.mousePosition, uiCamera))
        {
            if (logDroppedDebug)
            {
                Debug.Log($"[DroppedItemWorldPickup] Clicked dropped '{itemId}' x{amount}; queueing walk to {transform.position}.");
            }
            if (sceneFlow != null && player != null)
            {
                sceneFlow.EnqueueDroppedItemWalk(this, transform.position);
            }
            else
            {
                CollectDroppedItem();
            }
        }
    }

    public void CollectDroppedItem()
    {
        if (InventoryManager.Instance == null || string.IsNullOrEmpty(itemId)) { return; }

        if (logDroppedDebug)
        {
            Debug.Log($"[DroppedItemWorldPickup] Attempting to re-collect '{itemId}' x{amount}.");
        }

        bool added = InventoryManager.Instance.AddItem(itemId, amount);
        if (added)
        {
            if (logDroppedDebug)
            {
                Debug.Log($"[DroppedItemWorldPickup] Re-collected '{itemId}' x{amount}; destroying ground object.");
            }
            Destroy(gameObject);
        }
        else if (logDroppedDebug)
        {
            Debug.Log($"[DroppedItemWorldPickup] Could not re-collect '{itemId}' x{amount} (inventory full or invalid).");
        }
    }
}