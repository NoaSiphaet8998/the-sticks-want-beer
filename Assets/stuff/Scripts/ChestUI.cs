using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public class ChestUI : MonoBehaviour
{
    [Serializable]
    public class ChestSlotData
    {
        public string itemId;
        public int amount;
        public bool IsEmpty => string.IsNullOrEmpty(itemId) || amount <= 0;
    }

    [Header("World Trigger & Walk")]
    public RectTransform chestClickRect;
    public Camera chestClickCamera;
    public Player player;
    public PlayerSceneFlow sceneFlow;
    public Vector3 walkDestination;
    public bool freezePlayerOnFinalWalkFrame = true;

    [Header("Chest Open / Close Animation")]
    public SpriteRenderer chestSpriteRenderer;
    public List<Sprite> chestOpenFrames = new List<Sprite>();
    [Min(0.01f)]
    public float chestOpenFps = 12f;
    public bool keepChestOnFinalFrame = true;
    public Sprite closedChestSprite;

    [Header("Chest UI (8 Slots)")]
    public GameObject chestUIRoot;
    public Button[] chestSlotButtons = new Button[8];
    public Image[] chestSlotIcons = new Image[8];
    public TMP_Text[] chestSlotCounts = new TMP_Text[8];
    public RectTransform chestClickGuardRect;

    [Header("Chest Detail Screen")]
    public GameObject chestDetailPanel;
    public Image chestDetailIcon;
    public TMP_Text chestDetailTitle;
    public TMP_Text chestDetailDesc;
    public Button chestWithdrawButton;
    public Button chestDetailCloseButton;

    [Header("Inventory (DontDestroyOnLoad Auto-Lookup)")]
    public string inventoryRootName = "Inventory";
    public string inventoryDetailsPanelName = "DetailsPanel";
    public string placeCancelPanelName = "PlaceCancelPanel";
    public string placeButtonName = "PlaceButton";
    public string cancelButtonName = "CancelButton";
    public string quantitySliderPanelName = "SliderPanel";
    public string quantitySliderName = "QuantitySlider";
    public string quantityValueTextName = "QuantityValueText";
    public string quantityConfirmButtonName = "ConfirmButton";
    public string quantityCancelButtonName = "CancelQuantityButton";
    public int maxStackSize = 99;

    [Header("Behavior")]
    public bool closeChestWhenClickingOutside = true;
    public bool logDebug = true;

    private readonly ChestSlotData[] chestSlots = new ChestSlotData[8];

    private InventoryUI invUi;
    private GameObject invRoot;
    private GameObject invDetailsPanel;
    private GameObject placeCancelPanel;
    private Button placeButton;
    private Button cancelButton;

    private GameObject sliderPanel;
    private Slider quantitySlider;
    private TMP_Text quantityValueText;
    private Button quantityConfirmButton;
    private Button quantityCancelButton;

    private bool isChestOpen = false;
    private bool isAnimatingChest = false;
    private bool isPlayerActionLocked = false;
    private int selectedChestSlotIndex = -1;

    private string pendingInventoryItemId;
    private int pendingInventoryMaxAmount;
    private Action<int> pendingQuantityCallback;

    public bool IsChestOpen => isChestOpen;
    public bool IsBlockingPlayerActions => isAnimatingChest || isPlayerActionLocked;

    private void Awake()
    {
        for (int i = 0; i < chestSlots.Length; i++)
        {
            chestSlots[i] = new ChestSlotData();
        }

        if (chestUIRoot != null) { chestUIRoot.SetActive(false); }
        if (chestDetailPanel != null) { chestDetailPanel.SetActive(false); }

        WireChestSlotButtons();
        if (chestWithdrawButton != null) { chestWithdrawButton.onClick.AddListener(OnWithdrawSelectedChestItem); }
        if (chestDetailCloseButton != null) { chestDetailCloseButton.onClick.AddListener(CloseChestDetail); }
    }

    private void OnEnable()
    {
        if (player == null) { player = FindAnyObjectByType<Player>(); }
        if (sceneFlow == null) { sceneFlow = FindAnyObjectByType<PlayerSceneFlow>(); }

        ResolvePersistentInventoryReferences();
        if (InventoryManager.Instance != null)
        {
            InventoryManager.Instance.OnInventoryChanged += HandleInventoryChanged;
        }
    }

    private void OnDisable()
    {
        if (InventoryManager.Instance != null)
        {
            InventoryManager.Instance.OnInventoryChanged -= HandleInventoryChanged;
        }
    }

    private void Update()
    {
        if (isAnimatingChest || isPlayerActionLocked)
        {
            Debug.Log("ayayaya");
            //return; 
        }

        if (isChestOpen)
        {
            HandleOpenChestOutsideClick();
            return;
        }

        if (DialogueManager.Instance != null && DialogueManager.Instance.IsDialogueActive) { return; }
        if (MemoryBookUI.IsBlockingWorldClick()) { return; }
        if (player != null && (player.isDead || player.battleActive || player.IsInDialogue)) { return; }

        if (Input.GetMouseButtonDown(0) && chestClickRect != null)
        {
            Camera cam = PlayerSceneFlow.ResolveCanvasCamera(chestClickRect, chestClickCamera);
            if (RectTransformUtility.RectangleContainsScreenPoint(chestClickRect, Input.mousePosition, cam))
            {
                BeginOpenChestSequence();
            }
        }
    }

    private void BeginOpenChestSequence()
    {
        isAnimatingChest = true;
        isPlayerActionLocked = true;

        if (sceneFlow != null && player != null)
        {
            sceneFlow.EnqueueDialogueWalk(walkDestination, () =>
            {
                StartCoroutine(PlayChestOpenAndShowUIRoutine());
            });
        }
        else
        {
            StartCoroutine(PlayChestOpenAndShowUIRoutine());
        }
    }

    private IEnumerator PlayChestOpenAndShowUIRoutine()
    {
        if (player != null && freezePlayerOnFinalWalkFrame)
        {
            player.ResetToStandingVisuals();
        }

        if (chestSpriteRenderer != null && chestOpenFrames != null && chestOpenFrames.Count > 0)
        {
            float delay = 1f / Mathf.Max(0.01f, chestOpenFps);
            for (int i = 0; i < chestOpenFrames.Count; i++)
            {
                if (chestOpenFrames[i] != null)
                {
                    chestSpriteRenderer.sprite = chestOpenFrames[i];
                }
                if (i < chestOpenFrames.Count - 1 || !keepChestOnFinalFrame)
                {
                    yield return new WaitForSeconds(delay);
                }
            }
        }

        OpenChestUI();
        isAnimatingChest = false;
    }

    public void OpenChestUI()
    {
        ResolvePersistentInventoryReferences();

        isChestOpen = true;
        selectedChestSlotIndex = -1;

        if (invUi != null)
        {
            invUi.SetChestMode(true, OnInventoryItemInspectedWhileChestOpen);
        }

        if (chestDetailPanel != null) { chestDetailPanel.SetActive(false); }
        if (sliderPanel != null) { sliderPanel.SetActive(false); }
        if (chestUIRoot != null) { chestUIRoot.SetActive(true); }

        RefreshChestSlotsUI();
    }

    public void RequestCloseChestUI()
    {
        if (!isChestOpen || isAnimatingChest) { Debug.Log("Chest not open."); return; }

        isChestOpen = false;
        selectedChestSlotIndex = -1;
        pendingQuantityCallback = null;
        pendingInventoryItemId = null;
        pendingInventoryMaxAmount = 0;

        if (chestDetailPanel != null) { chestDetailPanel.SetActive(false); }
        if (sliderPanel != null) { sliderPanel.SetActive(false); }
        if (placeCancelPanel != null) { placeCancelPanel.SetActive(false); }
        if (chestUIRoot != null) { chestUIRoot.SetActive(false); }

        if (invUi != null)
        {
            invUi.SetChestMode(false, null);
            invUi.CloseDetails();
        }
        Debug.Log("Playing close anim.");
        StartCoroutine(PlayChestCloseAndUnlockRoutine());
    }

    private IEnumerator PlayChestCloseAndUnlockRoutine()
    {
        isAnimatingChest = true;
        isPlayerActionLocked = true;

        if (chestSpriteRenderer != null && chestOpenFrames != null && chestOpenFrames.Count > 0)
        {
            float delay = 1f / Mathf.Max(0.01f, chestOpenFps);
            for (int i = chestOpenFrames.Count - 1; i >= 0; i--)
            {
                if (chestOpenFrames[i] != null)
                {
                    chestSpriteRenderer.sprite = chestOpenFrames[i];
                }
                yield return new WaitForSeconds(delay);
            }

            if (closedChestSprite != null)
            {
                chestSpriteRenderer.sprite = closedChestSprite;
            }
        }

        if (player != null)
        {
            player.ResetToStandingVisuals();
            if (!player.battleActive && !player.isDead)
            {
                player.SetState(PlayerFlowState.Waiting);
            }
        }

        isAnimatingChest = false;
        isPlayerActionLocked = false;
    }

    private void HandleOpenChestOutsideClick()
    {
        if (!closeChestWhenClickingOutside || !Input.GetMouseButtonDown(0)) { return; }
        if (sliderPanel != null && sliderPanel.activeInHierarchy) { Debug.Log("280"); return; }
        if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject()) { Debug.Log("281"); return; }

        RectTransform guard = chestClickGuardRect != null
            ? chestClickGuardRect
            : (chestUIRoot != null ? chestUIRoot.GetComponent<RectTransform>() : null);

        if (guard != null)
        {
            Camera cam = PlayerSceneFlow.ResolveCanvasCamera(guard, null);
            if (RectTransformUtility.RectangleContainsScreenPoint(guard, Input.mousePosition, cam))
            {
                Debug.Log("292"); return;
            }
        }
        Debug.Log("Attempting Close Chest");
        RequestCloseChestUI();
    }

    private void WireChestSlotButtons()
    {
        for (int i = 0; i < chestSlotButtons.Length; i++)
        {
            int idx = i;
            Button btn = chestSlotButtons[i];
            if (btn == null) { continue; }
            btn.onClick.RemoveAllListeners();
            btn.onClick.AddListener(() => OnChestSlotClicked(idx));
        }
    }

    private void OnChestSlotClicked(int slotIndex)
    {
        if (slotIndex < 0 || slotIndex >= chestSlots.Length) { return; }
        selectedChestSlotIndex = slotIndex;
        ChestSlotData slot = chestSlots[slotIndex];

        if (chestDetailPanel != null) { chestDetailPanel.SetActive(true); }
        if (placeCancelPanel != null) { placeCancelPanel.SetActive(false); }

        if (slot.IsEmpty)
        {
            if (chestDetailTitle != null) { chestDetailTitle.text = "Empty Slot"; }
            if (chestDetailDesc != null) { chestDetailDesc.text = "Select an item from your inventory to place it here."; }
            if (chestDetailIcon != null) { chestDetailIcon.enabled = false; }
            if (chestWithdrawButton != null) { chestWithdrawButton.interactable = false; }
        }
        else
        {
            ItemDefinition def = InventoryManager.Instance != null ? InventoryManager.Instance.GetItem(slot.itemId) : null;
            string displayName = def != null ? def.name : slot.itemId;
            if (chestDetailTitle != null) { chestDetailTitle.text = $"{displayName} x{slot.amount}"; }
            if (chestDetailDesc != null) { chestDetailDesc.text = def != null ? def.description : "Stored in chest."; }
            if (chestDetailIcon != null)
            {
                chestDetailIcon.enabled = true;
                chestDetailIcon.sprite = InventoryManager.Instance != null ? InventoryManager.Instance.GetIconSprite(slot.itemId) : null;
            }
            if (chestWithdrawButton != null) { chestWithdrawButton.interactable = true; }
        }
    }

    private void CloseChestDetail()
    {
        selectedChestSlotIndex = -1;
        if (chestDetailPanel != null) { chestDetailPanel.SetActive(false); }
    }

    private void OnWithdrawSelectedChestItem()
    {
        if (selectedChestSlotIndex < 0 || selectedChestSlotIndex >= chestSlots.Length) { return; }
        ChestSlotData slot = chestSlots[selectedChestSlotIndex];
        if (slot.IsEmpty || InventoryManager.Instance == null) { return; }

        if (InventoryManager.Instance.AddItem(slot.itemId, slot.amount))
        {
            slot.itemId = null;
            slot.amount = 0;
            RefreshChestSlotsUI();
            CloseChestDetail();
        }
    }

    private void OnInventoryItemInspectedWhileChestOpen(string itemId)
    {
        if (!isChestOpen || InventoryManager.Instance == null) { return; }

        ItemDefinition def = InventoryManager.Instance.GetItem(itemId);
        int ownedCount = InventoryManager.Instance.GetItemCount(itemId);
        if (def == null || ownedCount <= 0) { return; }

        pendingInventoryItemId = itemId;
        pendingInventoryMaxAmount = ownedCount;

        if (placeCancelPanel != null) { placeCancelPanel.SetActive(true); }
    }

    private void ResolvePersistentInventoryReferences()
    {
        if (invRoot == null)
        {
            invRoot = FindPersistentObjectByName(inventoryRootName);
        }
        if (invRoot == null) { return; }

        if (invUi == null)
        {
            invUi = invRoot.GetComponentInChildren<InventoryUI>(true);
        }
        if (invDetailsPanel == null)
        {
            invDetailsPanel = invUi != null && invUi.detailsPanel != null
                ? invUi.detailsPanel
                : FindChildByNameRecursive(invRoot.transform, inventoryDetailsPanelName)?.gameObject;
        }
        if (placeCancelPanel == null)
        {
            placeCancelPanel = FindChildByNameRecursive(invRoot.transform, placeCancelPanelName)?.gameObject;
        }
        if (placeButton == null && placeCancelPanel != null)
        {
            placeButton = FindChildByNameRecursive(placeCancelPanel.transform, placeButtonName)?.GetComponent<Button>();
        }
        if (cancelButton == null && placeCancelPanel != null)
        {
            cancelButton = FindChildByNameRecursive(placeCancelPanel.transform, cancelButtonName)?.GetComponent<Button>();
        }

        if (sliderPanel == null)
        {
            sliderPanel = FindChildByNameRecursive(invRoot.transform, quantitySliderPanelName)?.gameObject;
        }
        if (quantitySlider == null && sliderPanel != null)
        {
            quantitySlider = sliderPanel.GetComponentInChildren<Slider>(true);
        }
        if (quantityValueText == null && sliderPanel != null)
        {
            quantityValueText = FindChildByNameRecursive(sliderPanel.transform, quantityValueTextName)?.GetComponent<TMP_Text>();
        }
        if (quantityConfirmButton == null && sliderPanel != null)
        {
            quantityConfirmButton = FindChildByNameRecursive(sliderPanel.transform, quantityConfirmButtonName)?.GetComponent<Button>();
        }
        if (quantityCancelButton == null && sliderPanel != null)
        {
            quantityCancelButton = FindChildByNameRecursive(sliderPanel.transform, quantityCancelButtonName)?.GetComponent<Button>();
        }

        if (placeButton != null)
        {
            placeButton.onClick.RemoveListener(OnInventoryPlaceClicked);
            placeButton.onClick.AddListener(OnInventoryPlaceClicked);
        }
        if (cancelButton != null)
        {
            cancelButton.onClick.RemoveListener(OnInventoryCancelClicked);
            cancelButton.onClick.AddListener(OnInventoryCancelClicked);
        }
        if (quantityConfirmButton != null)
        {
            quantityConfirmButton.onClick.RemoveListener(OnQuantityConfirmClicked);
            quantityConfirmButton.onClick.AddListener(OnQuantityConfirmClicked);
        }
        if (quantityCancelButton != null)
        {
            quantityCancelButton.onClick.RemoveListener(OnQuantityCancelClicked);
            quantityCancelButton.onClick.AddListener(OnQuantityCancelClicked);
        }
        if (quantitySlider != null)
        {
            quantitySlider.onValueChanged.RemoveListener(OnQuantitySliderChanged);
            quantitySlider.onValueChanged.AddListener(OnQuantitySliderChanged);
        }
    }

    private void OnInventoryPlaceClicked()
    {
        if (!isChestOpen || string.IsNullOrEmpty(pendingInventoryItemId) || InventoryManager.Instance == null)
        {
            return;
        }

        int ownedCount = InventoryManager.Instance.GetItemCount(pendingInventoryItemId);
        if (ownedCount <= 0) { return; }
        pendingInventoryMaxAmount = ownedCount;

        ItemDefinition def = InventoryManager.Instance.GetItem(pendingInventoryItemId);
        bool stackable = def != null && def.stackable;

        if (stackable && ownedCount > 1 && sliderPanel != null && quantitySlider != null)
        {
            OpenQuantitySlider(ownedCount, chosenAmount =>
            {
                ExecutePlaceItemIntoChest(pendingInventoryItemId, chosenAmount, true);
            });
        }
        else
        {
            ExecutePlaceItemIntoChest(pendingInventoryItemId, 1, stackable);
        }
    }

    private void OnInventoryCancelClicked()
    {
        pendingInventoryItemId = null;
        pendingInventoryMaxAmount = 0;

        if (sliderPanel != null) { sliderPanel.SetActive(false); }
        if (placeCancelPanel != null) { placeCancelPanel.SetActive(false); }
        if (invUi != null) { invUi.CloseDetails(); }
        else if (invDetailsPanel != null) { invDetailsPanel.SetActive(false); }
    }

    private void OpenQuantitySlider(int maxAmount, Action<int> onConfirm)
    {
        pendingQuantityCallback = onConfirm;
        quantitySlider.wholeNumbers = true;
        quantitySlider.minValue = 1;
        quantitySlider.maxValue = Mathf.Max(1, maxAmount);
        quantitySlider.value = 1;
        OnQuantitySliderChanged(quantitySlider.value);
        sliderPanel.SetActive(true);
    }

    private void OnQuantitySliderChanged(float val)
    {
        if (quantityValueText != null)
        {
            quantityValueText.text = Mathf.RoundToInt(val).ToString();
        }
    }

    private void OnQuantityConfirmClicked()
    {
        int amount = quantitySlider != null ? Mathf.RoundToInt(quantitySlider.value) : 1;
        Action<int> cb = pendingQuantityCallback;
        pendingQuantityCallback = null;
        if (sliderPanel != null) { sliderPanel.SetActive(false); }
        cb?.Invoke(Mathf.Max(1, amount));
    }

    private void OnQuantityCancelClicked()
    {
        pendingQuantityCallback = null;
        if (sliderPanel != null) { sliderPanel.SetActive(false); }
    }

    private void ExecutePlaceItemIntoChest(string itemId, int amount, bool stackable)
    {
        if (InventoryManager.Instance == null || amount <= 0) { return; }

        int ownedCount = InventoryManager.Instance.GetItemCount(itemId);
        int toMove = Mathf.Clamp(amount, 1, ownedCount);

        int overflow = AddToChestSlots(itemId, toMove, stackable);
        int actuallyPlaced = toMove - overflow;
        if (actuallyPlaced <= 0)
        {
            if (logDebug) { Debug.LogWarning($"[ChestUI] Chest is full; could not place '{itemId}'."); }
            return;
        }

        if (!InventoryManager.Instance.RemoveItem(itemId, actuallyPlaced))
        {
            if (logDebug) { Debug.LogWarning($"[ChestUI] Failed to remove {actuallyPlaced}x '{itemId}' from inventory."); }
            return;
        }

        pendingInventoryItemId = null;
        pendingInventoryMaxAmount = 0;

        if (placeCancelPanel != null) { placeCancelPanel.SetActive(false); }
        if (invUi != null) { invUi.CloseDetails(); }
        else if (invDetailsPanel != null) { invDetailsPanel.SetActive(false); }

        RefreshChestSlotsUI();
    }

    private int AddToChestSlots(string itemId, int amount, bool stackable)
    {
        int remaining = amount;

        if (stackable)
        {
            for (int i = 0; i < chestSlots.Length && remaining > 0; i++)
            {
                ChestSlotData slot = chestSlots[i];
                if (slot.itemId == itemId && slot.amount < maxStackSize)
                {
                    int space = maxStackSize - slot.amount;
                    int move = Mathf.Min(space, remaining);
                    slot.amount += move;
                    remaining -= move;
                }
            }
        }

        for (int i = 0; i < chestSlots.Length && remaining > 0; i++)
        {
            ChestSlotData slot = chestSlots[i];
            if (slot.IsEmpty)
            {
                int move = stackable ? Mathf.Min(maxStackSize, remaining) : 1;
                slot.itemId = itemId;
                slot.amount = move;
                remaining -= move;
            }
        }

        return remaining;
    }

    private void RefreshChestSlotsUI()
    {
        for (int i = 0; i < chestSlots.Length; i++)
        {
            ChestSlotData slot = chestSlots[i];
            bool empty = slot.IsEmpty;

            if (chestSlotIcons != null && i < chestSlotIcons.Length && chestSlotIcons[i] != null)
            {
                chestSlotIcons[i].enabled = !empty;
                if (!empty && InventoryManager.Instance != null)
                {
                    chestSlotIcons[i].sprite = InventoryManager.Instance.GetIconSprite(slot.itemId);
                }
            }

            if (chestSlotCounts != null && i < chestSlotCounts.Length && chestSlotCounts[i] != null)
            {
                chestSlotCounts[i].text = empty || slot.amount <= 1 ? "" : slot.amount.ToString();
            }
        }
    }

    private void HandleInventoryChanged()
    {
        if (isChestOpen)
        {
            RefreshChestSlotsUI();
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

    private Transform FindChildByNameRecursive(Transform parent, string targetName)
    {
        if (parent == null) { return null; }
        for (int i = 0; i < parent.childCount; i++)
        {
            Transform child = parent.GetChild(i);
            if (child.name == targetName) { return child; }
            Transform found = FindChildByNameRecursive(child, targetName);
            if (found != null) { return found; }
        }
        return null;
    }
}