using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

public class InventoryUI : MonoBehaviour
{
    public enum DetailsButtonMode
    {
        None,
        UseClose,
        ExitOnly,
        EquipCancel
    }

    [Serializable]
    public class UseCloseButtonGroup
    {
        [Tooltip("Parent object holding the Use and Close buttons for normal usable items.")]
        public GameObject groupRoot;
        public Button useButton;
        public Button closeButton;
    }

    [Serializable]
    public class ExitButtonGroup
    {
        [Tooltip("Parent object holding the single Exit button for items unusable in the current scene.")]
        public GameObject groupRoot;
        public Button exitButton;
    }

    [Serializable]
    public class EquipCancelButtonGroup
    {
        [Tooltip("Parent object holding the Equip and Cancel buttons for equippable items.")]
        public GameObject groupRoot;
        public Button equipButton;
        public Button cancelButton;
    }

    public ItemSystem itemSystem;
    public Player player;
    public PlayerSceneFlow sceneFlow;

    [Header("Lower-Right Inventory List (8 Fixed Slots)")]
    [Tooltip("Drag your 8 pre-placed UI slot Buttons here in the Inspector (no prefabs needed).")]
    public Button[] itemSlotButtons = new Button[8];
    [Tooltip("Optional separate Image per slot for the icon; if left empty, uses the Button's target Image.")]
    public Image[] itemSlotIconImages = new Image[8];

    [Header("Details Panel")]
    public GameObject detailsPanel;
    public TMP_Text nameText;
    public TMP_Text descriptionText;
    [Tooltip("Magnified showcase Image inside detailsPanel using the item's icon sprite.")]
    public Image detailMagnifiedIconImage;
    [Tooltip("Scale multiplier applied to detailMagnifiedIconImage when opened (1 = use RectTransform size as-is).")]
    [Min(0.1f)]
    public float magnifiedScaleMultiplier = 1f;
    private Vector3 baseMagnifiedScale = Vector3.one;
    private bool magnifiedScaleCached = false;

    [Tooltip("Shown only when inspecting a weapon; hidden for non-weapons.")]
    public TMP_Text singleAtkText;
    [Tooltip("Shown only when inspecting a weapon; hidden for non-weapons.")]
    public TMP_Text aoeAtkText;

    [Header("Details Button Groups (Extensible)")]
    public UseCloseButtonGroup useCloseButtons = new UseCloseButtonGroup();
    public ExitButtonGroup exitButtonGroup = new ExitButtonGroup();
    public EquipCancelButtonGroup equipCancelButtons = new EquipCancelButtonGroup();
    public GameObject placeCancelGroupRoot; // <-- Add this field

    private bool chestModeActive = false;
    private Action<string> onChestInspectCallback;

    [Header("Berry Quantity Slider Sub-Panel")]
    public GameObject berrySliderPanel;
    public Slider berryCountSlider;
    public TMP_Text berryCountText;
    public Button confirmBerryUseButton;

    [Header("Inventory Full / Throw Out Popup")]
    [Tooltip("Popup panel shown when trying to pick up an item while all 8 slots are full.")]
    public GameObject throwOutPanel;
    [Tooltip("Prompt text explaining which incoming item needs space.")]
    public TMP_Text throwOutPromptText;
    [Tooltip("8 buttons inside the Throw Out popup representing each current slot to discard.")]
    public Button[] throwOutSlotButtons = new Button[8];
    [Tooltip("Optional separate Image per throw-out slot; if left empty, uses the Button's target Image.")]
    public Image[] throwOutSlotIconImages = new Image[8];
    [Tooltip("Button to cancel picking up the new item (throws out the incoming 9th item onto the game field).")]
    public Button cancelThrowOutButton;

    [Tooltip("Prefab with DroppedItemWorldPickup instantiated when items are thrown out.")]
    public DroppedItemWorldPickup droppedItemPrefab;
    [Tooltip("Reference object whose world position and scale are used for dropped items.")]
    public Transform thrownSpawnPoint;
    [Tooltip("Offset to the right, multiplied by thrownSpawnPoint's scale/size.")]
    public float dropOffsetRightMultiplier = 0.5f;
    [Tooltip("Offset downward, multiplied by thrownSpawnPoint's scale/size.")]
    public float dropOffsetDownMultiplier = 0.5f;
    [Tooltip("Multiplier applied to thrownSpawnPoint's scale before adding droppedScaleOffset.")]
    public float droppedScaleMultiplier = 1f;
    [Tooltip("Additive scale offset added to the dropped object's scale.")]
    public Vector3 droppedScaleOffset = Vector3.zero;
    [Tooltip("Optional separate GameObject whose lossyScale multiplies the dropped item's scale AFTER droppedScaleOffset.")]
    public Transform scaleReferenceObject;

    [Header("Dropped Item Walk-To Offsets")]
    [Tooltip("Fallback offset from the dropped item's position for the player to walk to.")]
    public Vector3 defaultDroppedWalkOffset = new Vector3(-24f, 0f, 0f);
    [Tooltip("Per-item walk-to offsets for items with different sprite sizes.")]
    public List<ItemWalkOffsetEntry> itemWalkOffsets = new List<ItemWalkOffsetEntry>();

    public Camera worldOrUiCamera;
    [Serializable]
    public class ItemWalkOffsetEntry
    {
        [Tooltip("Must match item id in ItemList.json (e.g. 'berry', 'old_axe', 'sword').")]
        public string itemId;
        [Tooltip("Offset from the dropped item's world position that the player walks to.")]
        public Vector3 walkToOffset = new Vector3(-24f, 0f, 0f);
    }

    [Header("Debug")]
    public bool logUiDebug = true;

    private string inspectedItemId;
    private string pendingIncomingItemId;
    private int pendingIncomingAmount;
    private bool isThrowOutActive = false;

    public bool IsBlockingOverlayOpen =>
        isThrowOutActive || (detailsPanel != null && detailsPanel.activeInHierarchy);

    private void OnEnable()
    {
        SceneManager.sceneLoaded += OnSceneLoaded;

        if (InventoryManager.Instance != null)
        {
            InventoryManager.Instance.OnInventoryChanged += RefreshSlots;
            InventoryManager.Instance.OnInventoryFull += OpenThrowOutPopup;
            InventoryManager.Instance.OnItemThrownOut += SpawnThrownItemInGameField;
        }

        WireButtonListeners();
        BindSceneReferences();
        CloseDetails();
        CloseThrowOutPopup();
        RefreshSlots();
    }

    private void OnDisable()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;

        if (InventoryManager.Instance != null)
        {
            InventoryManager.Instance.OnInventoryChanged -= RefreshSlots;
            InventoryManager.Instance.OnInventoryFull -= OpenThrowOutPopup;
            InventoryManager.Instance.OnItemThrownOut -= SpawnThrownItemInGameField;
        }
    }

    private void WireButtonListeners()
    {
        if (useCloseButtons.useButton != null)
        {
            useCloseButtons.useButton.onClick.RemoveListener(OnUseClicked);
            useCloseButtons.useButton.onClick.AddListener(OnUseClicked);
        }
        if (useCloseButtons.closeButton != null)
        {
            useCloseButtons.closeButton.onClick.RemoveListener(CloseDetails);
            useCloseButtons.closeButton.onClick.AddListener(CloseDetails);
        }

        if (exitButtonGroup.exitButton != null)
        {
            exitButtonGroup.exitButton.onClick.RemoveListener(CloseDetails);
            exitButtonGroup.exitButton.onClick.AddListener(CloseDetails);
        }

        if (equipCancelButtons.equipButton != null)
        {
            equipCancelButtons.equipButton.onClick.RemoveListener(OnUseClicked);
            equipCancelButtons.equipButton.onClick.AddListener(OnUseClicked);
        }
        if (equipCancelButtons.cancelButton != null)
        {
            equipCancelButtons.cancelButton.onClick.RemoveListener(CloseDetails);
            equipCancelButtons.cancelButton.onClick.AddListener(CloseDetails);
        }

        if (berryCountSlider != null)
        {
            berryCountSlider.onValueChanged.RemoveListener(OnSliderChanged);
            berryCountSlider.onValueChanged.AddListener(OnSliderChanged);
        }
        if (confirmBerryUseButton != null)
        {
            confirmBerryUseButton.onClick.RemoveListener(OnConfirmBerryClicked);
            confirmBerryUseButton.onClick.AddListener(OnConfirmBerryClicked);
        }

        if (throwOutSlotButtons != null)
        {
            for (int i = 0; i < throwOutSlotButtons.Length; i++)
            {
                Button btn = throwOutSlotButtons[i];
                if (btn == null) { continue; }

                int slotIndex = i;
                btn.onClick.RemoveAllListeners();
                btn.onClick.AddListener(() => OnConfirmThrowOutSlot(slotIndex));
            }
        }

        if (cancelThrowOutButton != null)
        {
            cancelThrowOutButton.onClick.RemoveListener(OnCancelThrowOutClicked);
            cancelThrowOutButton.onClick.AddListener(OnCancelThrowOutClicked);
        }
    }

    private Transform ResolveSpawnPoint(string namae)
    {
        if (player != null && player.legsSpriteRenderer != null)
        {
            return player.legsSpriteRenderer.transform;
        }

        SpriteRenderer[] allSprites = FindObjectsByType<SpriteRenderer>();
        for (int i = 0; i < allSprites.Length; i++)
        {
            if (allSprites[i] != null && allSprites[i].gameObject.name == namae)
            {
                return allSprites[i].transform;
            }
        }

        GameObject foundObj = GameObject.Find(namae);
        return foundObj != null ? foundObj.transform : null;
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        BindSceneReferences();
        CloseDetails();
        CloseThrowOutPopup();
        RefreshSlots();
    }

    public void BindSceneReferences()
    {
        if (itemSystem == null) { itemSystem = FindAnyObjectByType<ItemSystem>(); }
        if (player == null) { player = FindAnyObjectByType<Player>(); }
        if (sceneFlow == null) { sceneFlow = FindAnyObjectByType<PlayerSceneFlow>(); }
        if (itemSystem != null && itemSystem.fightState == null) { itemSystem.fightState = FindAnyObjectByType<FightState>(); }
        if (itemSystem != null && itemSystem.player == null) { itemSystem.player = player; }

        if (logUiDebug)
        {
            Debug.Log($"[InventoryUI] BindSceneReferences -> itemSystem={(itemSystem != null)}, fightState={(itemSystem?.fightState != null)}, player={(player != null)}");
        }
        Transform legsTransform = ResolveSpawnPoint("Legs");
        if (legsTransform != null)
        {
            thrownSpawnPoint = legsTransform;
        }
        Transform playerTransform = ResolveSpawnPoint("Player");
        if (playerTransform != null)
        {
            scaleReferenceObject = playerTransform;
        }
    }

    public void RefreshSlots()
    {
        if (itemSlotButtons == null) { return; }

        List<InventorySlot> validSlots = new List<InventorySlot>();
        if (InventoryManager.Instance != null && InventoryManager.Instance.ownedItems != null)
        {
            foreach (InventorySlot slot in InventoryManager.Instance.ownedItems)
            {
                if (slot != null && slot.count > 0 && !string.IsNullOrEmpty(slot.itemId))
                {
                    validSlots.Add(slot);
                }
            }
        }

        for (int i = 0; i < itemSlotButtons.Length; i++)
        {
            Button btn = itemSlotButtons[i];
            if (btn == null) { continue; }

            if (!isThrowOutActive)
            {
                btn.onClick.RemoveAllListeners();
            }

            Image targetIcon = (itemSlotIconImages != null && i < itemSlotIconImages.Length && itemSlotIconImages[i] != null)
                ? itemSlotIconImages[i]
                : btn.image;

            TMP_Text txt = btn.GetComponentInChildren<TMP_Text>();

            if (i < validSlots.Count)
            {
                InventorySlot slot = validSlots[i];
                ItemDefinition def = InventoryManager.Instance.GetItem(slot.itemId);

                btn.interactable = !isThrowOutActive;
                if (targetIcon != null)
                {
                    Sprite iconSprite = InventoryManager.Instance.GetIconSprite(slot.itemId);
                    targetIcon.sprite = iconSprite;
                    targetIcon.enabled = iconSprite != null;
                }

                if (txt != null)
                {
                    txt.text = (def != null && def.stackable) ? $"x({slot.count})" : "";
                }

                if (!isThrowOutActive)
                {
                    string idCopy = slot.itemId;
                    btn.onClick.AddListener(() => OpenDetails(idCopy));
                }
            }
            else
            {
                btn.interactable = false;
                if (targetIcon != null)
                {
                    targetIcon.sprite = null;
                    targetIcon.enabled = false;
                }
                if (txt != null)
                {
                    txt.text = "";
                }
            }
        }
    }

    public Vector3 GetWalkToOffsetForItem(string itemId)
    {
        if (!string.IsNullOrEmpty(itemId) && itemWalkOffsets != null)
        {
            for (int i = 0; i < itemWalkOffsets.Count; i++)
            {
                ItemWalkOffsetEntry entry = itemWalkOffsets[i];
                if (entry != null && string.Equals(entry.itemId, itemId, StringComparison.OrdinalIgnoreCase))
                {
                    return entry.walkToOffset;
                }
            }
        }
        return defaultDroppedWalkOffset;
    }

    public void SpawnThrownItemInGameField(string thrownItemId, int amount)
    {
        if (InventoryManager.Instance == null || string.IsNullOrEmpty(thrownItemId)) { return; }
        if (droppedItemPrefab == null)
        {
            Debug.LogWarning("[InventoryUI] droppedItemPrefab is not assigned; cannot spawn ground pickup.");
            return;
        }

        Sprite gameSprite = InventoryManager.Instance.GetGameSprite(thrownItemId);
        if (gameSprite == null)
        {
            gameSprite = InventoryManager.Instance.GetIconSprite(thrownItemId);
        }

        Vector3 basePos = thrownSpawnPoint != null ? thrownSpawnPoint.position : Vector3.zero;
        Vector3 refScale = thrownSpawnPoint != null ? thrownSpawnPoint.lossyScale : Vector3.one;

        float unitWidth = Mathf.Abs(refScale.x) > 0.0001f ? Mathf.Abs(refScale.x) : 1f;
        float unitHeight = Mathf.Abs(refScale.y) > 0.0001f ? Mathf.Abs(refScale.y) : 1f;

        RectTransform spawnRect = thrownSpawnPoint != null ? thrownSpawnPoint.GetComponent<RectTransform>() : null;
        if (spawnRect != null && spawnRect.GetComponentInParent<Canvas>() != null)
        {
            if (Mathf.Abs(spawnRect.rect.width) > 0.001f) { unitWidth = Mathf.Abs(spawnRect.rect.width * refScale.x); }
            if (Mathf.Abs(spawnRect.rect.height) > 0.001f) { unitHeight = Mathf.Abs(spawnRect.rect.height * refScale.y); }
        }

        Vector3 offset = new Vector3(
            dropOffsetRightMultiplier * unitWidth,
            -dropOffsetDownMultiplier * unitHeight,
            0f
        );

        Vector3 scaledWithOffset = new Vector3(
            refScale.x * droppedScaleMultiplier + droppedScaleOffset.x,
            refScale.y * droppedScaleMultiplier + droppedScaleOffset.y,
            refScale.z * droppedScaleMultiplier + droppedScaleOffset.z
        );

        Vector3 multScale = scaleReferenceObject != null ? scaleReferenceObject.lossyScale : Vector3.one;
        Vector3 finalScale = new Vector3(
            scaledWithOffset.x * multScale.x,
            scaledWithOffset.y * multScale.y,
            scaledWithOffset.z * multScale.z
        );

        Vector3 spawnPos = basePos + offset;
        Vector3 walkDest = spawnPos + GetWalkToOffsetForItem(thrownItemId);

        DroppedItemWorldPickup instance = Instantiate(droppedItemPrefab, spawnPos, Quaternion.identity);
        instance.Initialize(thrownItemId, amount, gameSprite, spawnPos, walkDest, finalScale, player, sceneFlow, worldOrUiCamera);
    }

    public void OpenThrowOutPopup(string incomingItemId, int incomingAmount)
    {
        if (InventoryManager.Instance == null || throwOutPanel == null) { return; }

        CloseDetails();
        isThrowOutActive = true;
        pendingIncomingItemId = incomingItemId;
        pendingIncomingAmount = incomingAmount;

        ItemDefinition incomingDef = InventoryManager.Instance.GetItem(incomingItemId);
        string incomingName = incomingDef != null ? incomingDef.name : incomingItemId;
        string incomingLabel = (incomingDef != null && incomingDef.stackable && incomingAmount > 1)
            ? $"{incomingName} ({incomingAmount})"
            : incomingName;

        if (throwOutPromptText != null)
        {
            throwOutPromptText.text = $"Inventory full! Choose an item to throw out for {incomingLabel}:";
        }

        List<InventorySlot> currentSlots = InventoryManager.Instance.ownedItems;
        for (int i = 0; i < throwOutSlotButtons.Length; i++)
        {
            Button btn = throwOutSlotButtons[i];
            if (btn == null) { continue; }

            Image targetIcon = (throwOutSlotIconImages != null && i < throwOutSlotIconImages.Length && throwOutSlotIconImages[i] != null)
                ? throwOutSlotIconImages[i]
                : btn.image;

            TMP_Text txt = btn.GetComponentInChildren<TMP_Text>();

            if (i < currentSlots.Count && currentSlots[i] != null && currentSlots[i].count > 0)
            {
                InventorySlot slot = currentSlots[i];
                ItemDefinition def = InventoryManager.Instance.GetItem(slot.itemId);

                btn.gameObject.SetActive(true);
                btn.interactable = true;

                if (targetIcon != null)
                {
                    Sprite iconSprite = InventoryManager.Instance.GetIconSprite(slot.itemId);
                    targetIcon.sprite = iconSprite;
                    targetIcon.enabled = iconSprite != null;
                }

                if (txt != null)
                {
                    txt.text = (def != null && def.stackable) ? $"x(slot.count)" : "";
                }
            }
            else
            {
                btn.interactable = false;
                if (targetIcon != null)
                {
                    targetIcon.sprite = null;
                    targetIcon.enabled = false;
                }
                if (txt != null)
                {
                    txt.text = "";
                }
            }
        }

        throwOutPanel.SetActive(true);
        RefreshSlots();
    }

    private void OnConfirmThrowOutSlot(int slotIndex)
    {
        if (InventoryManager.Instance != null && !string.IsNullOrEmpty(pendingIncomingItemId))
        {
            InventoryManager.Instance.ReplaceSlotWithItem(slotIndex, pendingIncomingItemId, pendingIncomingAmount);
        }
        CloseThrowOutPopup();
    }

    private void OnCancelThrowOutClicked()
    {
        if (InventoryManager.Instance != null && !string.IsNullOrEmpty(pendingIncomingItemId))
        {
            int thrownAmount = Mathf.Max(1, pendingIncomingAmount);
            InventoryManager.Instance.NotifyItemThrownOut(pendingIncomingItemId, thrownAmount);
        }
        CloseThrowOutPopup();
    }

    public void CloseThrowOutPopup()
    {
        bool wasActive = isThrowOutActive;
        isThrowOutActive = false;
        pendingIncomingItemId = null;
        pendingIncomingAmount = 0;
        if (throwOutPanel != null)
        {
            throwOutPanel.SetActive(false);
        }
        if (wasActive)
        {
            RefreshSlots();
        }
    }

    public void OpenDetails(string itemId)
    {
        if (isThrowOutActive || InventoryManager.Instance == null) { return; }
        ItemDefinition def = InventoryManager.Instance.GetItem(itemId);
        if (def == null) { return; }

        if (itemSystem == null || player == null || sceneFlow == null)
        {
            BindSceneReferences();
        }

        inspectedItemId = itemId;

        if (detailsPanel != null){ detailsPanel.SetActive(true); }
        if (berrySliderPanel != null) { berrySliderPanel.SetActive(false); }
        if (nameText != null) { nameText.text = def.name; }
        if (descriptionText != null) { descriptionText.text = def.description; }

        if (detailMagnifiedIconImage != null)
        {
            if (!magnifiedScaleCached)
            {
                baseMagnifiedScale = detailMagnifiedIconImage.rectTransform.localScale;
                magnifiedScaleCached = true;
            }

            Sprite iconSprite = InventoryManager.Instance.GetIconSprite(itemId);
            detailMagnifiedIconImage.sprite = iconSprite;
            detailMagnifiedIconImage.enabled = iconSprite != null;
            detailMagnifiedIconImage.rectTransform.localScale = baseMagnifiedScale * magnifiedScaleMultiplier;
        }

        bool isWeapon = def.category == "EquipWeapon";
        if (singleAtkText != null)
        {
            singleAtkText.gameObject.SetActive(isWeapon);
            if (isWeapon) { singleAtkText.text = $"ATK: {def.ATK}"; }
        }
        if (aoeAtkText != null)
        {
            aoeAtkText.gameObject.SetActive(isWeapon);
            if (isWeapon) { aoeAtkText.text = $"AOE: {def.AOE}"; }
        }

        if (chestModeActive)
        {
            SetGroupActive(useCloseButtons.groupRoot, false);
            SetGroupActive(exitButtonGroup.groupRoot, false);
            SetGroupActive(equipCancelButtons.groupRoot, false);
            SetGroupActive(placeCancelGroupRoot, true);
            onChestInspectCallback?.Invoke(itemId);
        }
        else
        {
            SetGroupActive(placeCancelGroupRoot, false);
            DetailsButtonMode mode = ResolveButtonMode(def, itemId);
            ApplyDetailsButtonGroup(mode);
        }
    }

    private DetailsButtonMode ResolveButtonMode(ItemDefinition def, string itemId)
    {
        if (itemSystem == null || player == null || sceneFlow == null)
        {
            BindSceneReferences();
        }
        if (itemSystem != null && itemSystem.activeBanditEncounter != null &&
    itemSystem.activeBanditEncounter.IsWaitingForHandover)
        {
            return DetailsButtonMode.UseClose;
        }

        bool inBattle = (player != null && player.battleActive) ||
                        (itemSystem != null && itemSystem.fightState != null &&
                         (itemSystem.fightState.IsWeaponSwapLocked || itemSystem.fightState.IsTurnInProgress ||
                          (itemSystem.fightState.cntrls != null && itemSystem.fightState.cntrls.activeSelf)));

        if (def.category == "EquipWeapon")
        {
            if (inBattle)
            {
                if (logUiDebug)
                {
                    Debug.Log($"[InventoryUI] Inspecting weapon '{itemId}' during battle -> forcing ExitOnly.");
                }
                return DetailsButtonMode.ExitOnly;
            }
            return DetailsButtonMode.EquipCancel;
        }

        bool usable = itemSystem != null && itemSystem.IsItemUsableInCurrentScene(itemId);
        if (logUiDebug)
        {
            Debug.Log($"[InventoryUI] ResolveButtonMode item='{itemId}', cat='{def.category}', inBattle={inBattle}, usable={usable}");
        }
        return usable ? DetailsButtonMode.UseClose : DetailsButtonMode.ExitOnly;
    }

    private void ApplyDetailsButtonGroup(DetailsButtonMode mode)
    {
        if (logUiDebug)
        {
            Debug.Log($"[InventoryUI] ApplyDetailsButtonGroup mode={mode}");
        }
        SetGroupActive(useCloseButtons.groupRoot, mode == DetailsButtonMode.UseClose);
        SetGroupActive(exitButtonGroup.groupRoot, mode == DetailsButtonMode.ExitOnly);
        SetGroupActive(equipCancelButtons.groupRoot, mode == DetailsButtonMode.EquipCancel);
    }

    public void SetChestMode(bool active, Action<string> onInspectWhileChestOpen)
    {
        chestModeActive = active;
        onChestInspectCallback = active ? onInspectWhileChestOpen : null;
        if (!active && placeCancelGroupRoot != null)
        {
            placeCancelGroupRoot.SetActive(false);
        }
    }

    private void SetGroupActive(GameObject groupRoot, bool active)
    {
        if (groupRoot != null)
        {
            groupRoot.SetActive(active);
        }
    }

    public void CloseDetails()
    {
        inspectedItemId = null;
        if (berrySliderPanel != null) { berrySliderPanel.SetActive(false); }
        if (singleAtkText != null) { singleAtkText.gameObject.SetActive(false); }
        if (aoeAtkText != null) { aoeAtkText.gameObject.SetActive(false); }
        if (detailMagnifiedIconImage != null)
        {
            detailMagnifiedIconImage.sprite = null;
            detailMagnifiedIconImage.enabled = false;
        }
        ApplyDetailsButtonGroup(DetailsButtonMode.None);
        SetGroupActive(placeCancelGroupRoot, false);
        if (detailsPanel != null) { detailsPanel.SetActive(false); }
    }

    private void OnUseClicked()
    {
        if (string.IsNullOrEmpty(inspectedItemId) || InventoryManager.Instance == null) { return; }
        if (itemSystem == null) { BindSceneReferences(); }
        if (itemSystem == null) { return; }

        ItemDefinition def = InventoryManager.Instance.GetItem(inspectedItemId);
        if (def == null) { return; }

        if (def.category == "Berry" && berrySliderPanel != null && berryCountSlider != null)
        {
            int maxBerry = itemSystem.GetMaxBerryUseCount(inspectedItemId);
            berryCountSlider.wholeNumbers = true;
            berryCountSlider.minValue = 1;
            berryCountSlider.maxValue = Mathf.Max(1, maxBerry);
            berryCountSlider.value = 1;
            OnSliderChanged(berryCountSlider.value);
            berrySliderPanel.SetActive(true);
            return;
        }

        itemSystem.UseItem(inspectedItemId, 1);
        CloseDetails();
    }

    private void OnSliderChanged(float val)
    {
        if (berryCountText != null)
        {
            berryCountText.text = $"Use: {Mathf.RoundToInt(val)}";
        }
    }

    private void OnConfirmBerryClicked()
    {
        if (string.IsNullOrEmpty(inspectedItemId) || berryCountSlider == null) { return; }
        if (itemSystem == null) { BindSceneReferences(); }
        if (itemSystem == null) { return; }

        int amount = Mathf.RoundToInt(berryCountSlider.value);
        itemSystem.UseItem(inspectedItemId, amount);
        CloseDetails();
    }
}