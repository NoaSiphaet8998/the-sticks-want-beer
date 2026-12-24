using UnityEngine;

public class DroppedItemWorldPickup : MonoBehaviour
{
    public string itemId;
    public int amount = 1;
    public Vector3 walkDestination;
    public SpriteRenderer spriteRenderer;
    public RectTransform clickArea;
    public Camera uiCamera;
    public Player player;
    public PlayerSceneFlow sceneFlow;
    [Tooltip("If true, ensures spriteRenderer renders above default ground/background sprites.")]
    public bool ensureVisibleSortingOrder = true;
    public int minSortingOrder = 10;
    public bool logDroppedDebug = true;

    private bool isCollected = false;
    private bool awaitingThrowOutResolution = false;

    private void Awake()
    {
        if (spriteRenderer == null) { spriteRenderer = GetComponentInChildren<SpriteRenderer>(); }
        if (clickArea == null) { clickArea = GetComponentInChildren<RectTransform>(); }
        if (player == null) { player = FindAnyObjectByType<Player>(); }
        if (sceneFlow == null) { sceneFlow = FindAnyObjectByType<PlayerSceneFlow>(); }
    }

    public void Initialize(
        string id,
        int qty,
        Sprite gameSprite,
        Vector3 spawnPos,
        Vector3 walkDest,
        Vector3 targetScale,
        Player p,
        PlayerSceneFlow flow,
        Camera cam)
    {
        itemId = id;
        amount = Mathf.Max(1, qty);
        transform.position = spawnPos;
        walkDestination = walkDest;
        transform.localScale = targetScale;

        player = p != null ? p : FindAnyObjectByType<Player>();
        sceneFlow = flow != null ? flow : FindAnyObjectByType<PlayerSceneFlow>();
        uiCamera = cam;

        if (spriteRenderer == null) { spriteRenderer = GetComponentInChildren<SpriteRenderer>(); }
        if (spriteRenderer != null)
        {
            if (gameSprite != null)
            {
                spriteRenderer.sprite = gameSprite;
            }
            spriteRenderer.color = Color.white;
            spriteRenderer.enabled = true;

            if (ensureVisibleSortingOrder && spriteRenderer.sortingOrder < minSortingOrder)
            {
                spriteRenderer.sortingOrder = minSortingOrder;
            }
        }

        if (logDroppedDebug)
        {
            Debug.Log($"[DroppedItemWorldPickup] Spawned '{itemId}' x{amount} at pos={spawnPos}, walkDest={walkDestination}, scale={targetScale}.");
        }
    }

    private void Update()
    {
        if (isCollected) { return; }
        if (!Input.GetMouseButtonDown(0)) { return; }
        if (MemoryBookUI.IsBlockingWorldClick()) { return; }
        if (player != null && (player.isDead || player.battleActive)) { return; }
        if (sceneFlow != null && sceneFlow.IsExitQueued) { return; }
        if (DialogueManager.Instance != null && DialogueManager.Instance.IsDialogueActive) { return; }

        bool canClick = player == null || player.CanInteractWithWorld ||
                        (player.CurrentState == PlayerFlowState.Walking && sceneFlow != null && sceneFlow.IsWalkingForQueue);
        if (!canClick) { return; }

        if (IsClickedAt(Input.mousePosition))
        {
            if (logDroppedDebug)
            {
                Debug.Log($"[DroppedItemWorldPickup] Clicked dropped '{itemId}' x{amount}; queueing walk to {walkDestination}.");
            }
            if (sceneFlow != null && player != null)
            {
                sceneFlow.EnqueueDroppedItemWalk(this, walkDestination);
            }
            else
            {
                CollectDroppedItem();
            }
        }
    }

    private void OnEnable()
    {
        if (InventoryManager.Instance != null)
        {
            InventoryManager.Instance.OnThrowOutResolved += HandleThrowOutResolved;
        }
    }

    private void OnDisable()
    {
        if (InventoryManager.Instance != null)
        {
            InventoryManager.Instance.OnThrowOutResolved -= HandleThrowOutResolved;
        }
    }

    public void CollectDroppedItem()
    {
        if (isCollected || awaitingThrowOutResolution) { return; }
        if (InventoryManager.Instance == null || string.IsNullOrEmpty(itemId)) { return; }

        if (logDroppedDebug)
        {
            Debug.Log($"[DroppedItemWorldPickup] Attempting to re-collect '{itemId}' x{amount}.");
        }

        bool added = InventoryManager.Instance.AddItem(itemId, amount);
        if (added)
        {
            ConsumeAndDestroy();
        }
        else if (InventoryManager.Instance.GetUsedSlotCount() >= InventoryManager.MaxSlots)
        {
            awaitingThrowOutResolution = true;
            if (logDroppedDebug)
            {
                Debug.Log($"[DroppedItemWorldPickup] Inventory full for '{itemId}' x{amount}; waiting for throw-out choice.");
            }
        }
    }

    private void HandleThrowOutResolved(string resolvedItemId, bool incomingKept)
    {
        if (!awaitingThrowOutResolution || isCollected) { return; }
        if (!string.Equals(resolvedItemId, itemId, System.StringComparison.OrdinalIgnoreCase)) { return; }

        awaitingThrowOutResolution = false;

        if (logDroppedDebug)
        {
            Debug.Log($"[DroppedItemWorldPickup] Throw-out resolved for '{itemId}' (kept={incomingKept}); removing original ground object.");
        }

        // Whether kept (replaced by discarded slot's ground item) or canceled (replaced by identical copy),
        // remove the original ground object so there are no duplicate/stale objects left behind.
        ConsumeAndDestroy();
    }

    private void ConsumeAndDestroy()
    {
        isCollected = true;
        if (spriteRenderer != null) { spriteRenderer.enabled = false; }
        Collider2D col2D = GetComponentInChildren<Collider2D>();
        if (col2D != null) { col2D.enabled = false; }

        gameObject.SetActive(false);
        Destroy(gameObject);
    }

    private bool IsClickedAt(Vector2 screenPos)
    {
        if (clickArea != null && clickArea.GetComponentInParent<Canvas>() != null)
        {
            Camera canvasCam = PlayerSceneFlow.ResolveCanvasCamera(clickArea, uiCamera);
            if (RectTransformUtility.RectangleContainsScreenPoint(clickArea, screenPos, canvasCam))
            {
                return true;
            }
        }

        Camera worldCam = uiCamera != null ? uiCamera : Camera.main;
        if (worldCam == null) { return false; }

        float zDist = Mathf.Abs(worldCam.transform.position.z - transform.position.z);
        Vector3 worldPoint = worldCam.ScreenToWorldPoint(new Vector3(screenPos.x, screenPos.y, zDist));
        Vector2 point2D = new Vector2(worldPoint.x, worldPoint.y);

        Collider2D col2D = GetComponentInChildren<Collider2D>();
        if (col2D != null && col2D.OverlapPoint(point2D))
        {
            return true;
        }

        if (spriteRenderer != null && spriteRenderer.sprite != null)
        {
            Bounds b = spriteRenderer.bounds;
            if (point2D.x >= b.min.x && point2D.x <= b.max.x &&
                point2D.y >= b.min.y && point2D.y <= b.max.y)
            {
                return true;
            }
        }

        return false;
    }
}