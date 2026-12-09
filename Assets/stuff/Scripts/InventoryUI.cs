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
    [Tooltip("Shown only when inspecting a weapon; hidden for non-weapons.")]
    public TMP_Text singleAtkText;
    [Tooltip("Shown only when inspecting a weapon; hidden for non-weapons.")]
    public TMP_Text aoeAtkText;

    [Header("Details Button Groups (Extensible)")]
    public UseCloseButtonGroup useCloseButtons = new UseCloseButtonGroup();
    public ExitButtonGroup exitButtonGroup = new ExitButtonGroup();
    public EquipCancelButtonGroup equipCancelButtons = new EquipCancelButtonGroup();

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

    [Header("Dropped Item Prefab Spawn (Supports Multiple Simultaneous Drops)")]
    [Tooltip("Prefab with DroppedItemWorldPickup instantiated when items are thrown out.")]
    public DroppedItemWorldPickup droppedItemPrefab;
    public Transform thrownSpawnPoint;
    public float multiDropHorizontalSpacing = 24f;
    public Camera worldOrUiCamera;

    [Header("Debug")]
    public bool logUiDebug = true;

    private string inspectedItemId;
    private string pendingIncomingItemId;
    private int pendingIncomingAmount;
    private bool isThrowOutActive = false;
    private int activeDroppedCount = 0;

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

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        activeDroppedCount = 0;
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

    public void SpawnThrownItemInGameField(string thrownItemId, int amount)
    {
        if (InventoryManager.Instance == null || string.IsNullOrEmpty(thrownItemId)) { return; }
        if (droppedItemPrefab == null)
        {
            Debug.LogWarning("[InventoryUI] droppedItemPrefab is not assigned; cannot spawn ground pickup.");
            return;
        }

        Sprite gameSprite = InventoryManager.Instance.GetGameSprite(thrownItemId);
        Vector3 basePos = thrownSpawnPoint != null ? thrownSpawnPoint.position : Vector3.zero;
        Vector3 offset = new Vector3(activeDroppedCount * multiDropHorizontalSpacing, 0f, 0f);
        activeDroppedCount++;

        DroppedItemWorldPickup instance = Instantiate(droppedItemPrefab, basePos + offset, Quaternion.identity);
        instance.Initialize(thrownItemId, amount, gameSprite, basePos + offset, player, sceneFlow, worldOrUiCamera);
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

        if (detailsPanel != null) { detailsPanel.SetActive(true); }
        if (berrySliderPanel != null) { berrySliderPanel.SetActive(false); }
        if (nameText != null) { nameText.text = def.name; }
        if (descriptionText != null) { descriptionText.text = def.description; }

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

        DetailsButtonMode mode = ResolveButtonMode(def, itemId);
        ApplyDetailsButtonGroup(mode);
    }

    private DetailsButtonMode ResolveButtonMode(ItemDefinition def, string itemId)
    {
        if (itemSystem == null || player == null || sceneFlow == null)
        {
            BindSceneReferences();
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
        ApplyDetailsButtonGroup(DetailsButtonMode.None);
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