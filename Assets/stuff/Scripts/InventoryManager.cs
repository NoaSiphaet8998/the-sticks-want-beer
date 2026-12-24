using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

[Serializable]
public class ItemDefinition
{
    public string id;
    public string name;
    public string description;
    public bool stackable = false;
    public string category; // "Berry", "EquipWeapon", "ClearExceptAngered", "Dialogue"
    public int HP = 1;
    public int ATK = 0;
    public int AOE = 0;
    public bool valuable = true;
    public string dialogueKey = "";
    public string iconImagePath = "";
    public string gameImagePath = "";
}

[Serializable]
public class ItemCatalogData
{
    public List<ItemDefinition> items = new List<ItemDefinition>();
}

[Serializable]
public class InventorySlot
{
    public string itemId;
    public int count;
}

public class InventoryManager : MonoBehaviour
{
    public static InventoryManager Instance { get; private set; }

    public const int MaxSlots = 8;
    public string jsonFileName = "ItemList.json";

    [Header("Debug & Inspector Visibility")]
    public bool logInventoryDebug = true;
    [SerializeField] private int loadedCatalogCount = 0;
    [SerializeField] private int usedSlotCount = 0;

    [Header("Persistent Inventory & Equipped")]
    public List<InventorySlot> ownedItems = new List<InventorySlot>();
    public string equippedItemId = "";

    public event Action OnInventoryChanged;
    /// <summary>
    /// Fired when trying to pick up a new item while all 8 slots are full.
    /// Parameters: (incomingItemId, incomingAmount)
    /// </summary>
    public event Action<string, int> OnInventoryFull;
    /// <summary>
    /// Fired when an item is thrown out so it can appear on the game field.
    /// Parameters: (thrownItemId, thrownAmount)
    /// </summary>
    public event Action<string, int> OnItemThrownOut;

    /// <summary>
    /// Fired after a full-inventory throw-out choice is made.
    /// Parameters: (incomingItemId, incomingWasKept)
    /// </summary>
    public event Action<string, bool> OnThrowOutResolved;
    public void NotifyThrowOutResolved(string incomingItemId, bool incomingKept) => OnThrowOutResolved?.Invoke(incomingItemId, incomingKept);

    private Dictionary<string, ItemDefinition> catalog = new Dictionary<string, ItemDefinition>();
    private Dictionary<string, Sprite> spriteCache = new Dictionary<string, Sprite>();

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        DontDestroyOnLoad(gameObject);
        LoadCatalog();
        SyncDebugFields();
    }

    public void LoadCatalog()
    {
        catalog.Clear();
        string path = Path.Combine(Application.streamingAssetsPath, jsonFileName);
        if (!File.Exists(path))
        {
            Debug.LogWarning($"[InventoryManager] ItemList.json not found at {path}");
            loadedCatalogCount = 0;
            return;
        }

        ItemCatalogData data = JsonUtility.FromJson<ItemCatalogData>(File.ReadAllText(path));
        if (data == null || data.items == null)
        {
            Debug.LogWarning($"[InventoryManager] Failed to parse items from {path}");
            loadedCatalogCount = 0;
            return;
        }

        foreach (ItemDefinition item in data.items)
        {
            if (!string.IsNullOrEmpty(item.id) && !catalog.ContainsKey(item.id))
            {
                catalog.Add(item.id, item);
            }
        }

        loadedCatalogCount = catalog.Count;
        if (logInventoryDebug)
        {
            Debug.Log($"[InventoryManager] Loaded {loadedCatalogCount} items from {path}");
        }
    }

    private void SyncDebugFields()
    {
        loadedCatalogCount = catalog.Count;
        usedSlotCount = GetUsedSlotCount();
    }

    public ItemDefinition GetItem(string itemId)
    {
        if (string.IsNullOrEmpty(itemId)) { return null; }
        catalog.TryGetValue(itemId, out ItemDefinition def);
        return def;
    }

    private string ResolveAssetRelativePath(string assetPath)
    {
        if (string.IsNullOrEmpty(assetPath)) { return ""; }
        if (Path.IsPathRooted(assetPath)) { return assetPath; }

        string normalized = assetPath.Replace('\\', '/');
        if (normalized.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase))
        {
            normalized = normalized.Substring("Assets/".Length);
        }
        else if (string.Equals(normalized, "Assets", StringComparison.OrdinalIgnoreCase))
        {
            normalized = "";
        }

        return Path.Combine(Application.dataPath, normalized);
    }

    public Sprite LoadSpriteFromPath(string assetPath)
    {
        if (string.IsNullOrEmpty(assetPath)) { return null; }

        if (spriteCache.TryGetValue(assetPath, out Sprite cached))
        {
            return cached;
        }

        string fullPath = ResolveAssetRelativePath(assetPath);

        if (!string.IsNullOrEmpty(fullPath) && File.Exists(fullPath))
        {
            byte[] bytes = File.ReadAllBytes(fullPath);
            Texture2D tex = new Texture2D(2, 2);
            if (tex.LoadImage(bytes))
            {
                Sprite created = Sprite.Create(
                    tex,
                    new Rect(0, 0, tex.width, tex.height),
                    new Vector2(0.5f, 0.5f)
                );
                spriteCache[assetPath] = created;
                return created;
            }
        }

        string resourcePath = Path.ChangeExtension(assetPath, null)?.Replace('\\', '/');
        if (!string.IsNullOrEmpty(resourcePath))
        {
            if (resourcePath.StartsWith("Assets/Resources/", StringComparison.OrdinalIgnoreCase))
            {
                resourcePath = resourcePath.Substring("Assets/Resources/".Length);
            }
            else if (resourcePath.StartsWith("Resources/", StringComparison.OrdinalIgnoreCase))
            {
                resourcePath = resourcePath.Substring("Resources/".Length);
            }

            Sprite resSprite = Resources.Load<Sprite>(resourcePath);
            if (resSprite != null)
            {
                spriteCache[assetPath] = resSprite;
                return resSprite;
            }
        }

        if (logInventoryDebug)
        {
            Debug.LogWarning($"[InventoryManager] Sprite not found for path '{assetPath}' (resolved to '{fullPath}').");
        }
        return null;
    }

    public Sprite GetIconSprite(string itemId)
    {
        ItemDefinition def = GetItem(itemId);
        return def != null ? LoadSpriteFromPath(def.iconImagePath) : null;
    }

    public Sprite GetGameSprite(string itemId)
    {
        ItemDefinition def = GetItem(itemId);
        return def != null ? LoadSpriteFromPath(def.gameImagePath) : null;
    }

    public int GetItemCount(string itemId)
    {
        foreach (InventorySlot slot in ownedItems)
        {
            if (slot != null && slot.itemId == itemId) { return slot.count; }
        }
        return 0;
    }

    public int GetUsedSlotCount()
    {
        int count = 0;
        foreach (InventorySlot slot in ownedItems)
        {
            if (slot != null && slot.count > 0 && !string.IsNullOrEmpty(slot.itemId))
            {
                count++;
            }
        }
        return count;
    }

    public bool AddItem(string itemId, int amount = 1)
    {
        ItemDefinition def = GetItem(itemId);
        if (def == null || amount <= 0)
        {
            if (logInventoryDebug)
            {
                Debug.LogWarning($"[InventoryManager] AddItem failed for '{itemId}' (amount={amount}). Found in catalog: {def != null}, catalogCount={catalog.Count}");
            }
            return false;
        }

        int currentUsed = GetUsedSlotCount();

        if (!def.stackable)
        {
            int addCount = Mathf.Max(1, amount);
            int addedNow = 0;

            for (int n = 0; n < addCount; n++)
            {
                if (GetUsedSlotCount() >= MaxSlots)
                {
                    SyncDebugFields();
                    if (logInventoryDebug)
                    {
                        Debug.LogWarning($"[InventoryManager] Inventory full ({GetUsedSlotCount()}/{MaxSlots}) when adding non-stackable '{itemId}'. Firing OnInventoryFull.");
                    }
                    OnInventoryFull?.Invoke(itemId, addCount - addedNow);
                    if (addedNow > 0)
                    {
                        OnInventoryChanged?.Invoke();
                    }
                    return false;
                }

                ownedItems.Add(new InventorySlot { itemId = itemId, count = 1 });
                addedNow++;
            }

            SyncDebugFields();
            if (logInventoryDebug)
            {
                Debug.Log($"[InventoryManager] Added {addedNow} non-stackable slot(s) of '{itemId}'. Slots used: {usedSlotCount}/{MaxSlots}");
            }
            OnInventoryChanged?.Invoke();
            return true;
        }

        foreach (InventorySlot slot in ownedItems)
        {
            if (slot != null && slot.itemId == itemId)
            {
                slot.count += amount;
                SyncDebugFields();
                if (logInventoryDebug)
                {
                    Debug.Log($"[InventoryManager] Stacked '{itemId}' (+{amount} -> {slot.count}). Slots used: {usedSlotCount}/{MaxSlots}");
                }
                OnInventoryChanged?.Invoke();
                return true;
            }
        }

        if (currentUsed >= MaxSlots)
        {
            SyncDebugFields();
            if (logInventoryDebug)
            {
                Debug.LogWarning($"[InventoryManager] Inventory full ({currentUsed}/{MaxSlots}) when adding '{itemId}' x{amount}. Firing OnInventoryFull.");
            }
            OnInventoryFull?.Invoke(itemId, amount);
            return false;
        }

        ownedItems.Add(new InventorySlot { itemId = itemId, count = amount });
        SyncDebugFields();
        if (logInventoryDebug)
        {
            Debug.Log($"[InventoryManager] Added '{itemId}' x{amount} to new slot. Slots used: {usedSlotCount}/{MaxSlots}");
        }
        OnInventoryChanged?.Invoke();
        return true;
    }

    public void NotifyItemThrownOut(string itemId, int amount = 1)
    {
        if (string.IsNullOrEmpty(itemId) || amount <= 0) { return; }
        OnItemThrownOut?.Invoke(itemId, amount);
    }

    public bool ReplaceSlotWithItem(int slotIndex, string incomingItemId, int incomingAmount = 1)
    {
        if (slotIndex < 0 || slotIndex >= ownedItems.Count) { return false; }
        ItemDefinition incomingDef = GetItem(incomingItemId);
        if (incomingDef == null || incomingAmount <= 0) { return false; }

        InventorySlot discarded = ownedItems[slotIndex];
        if (discarded != null)
        {
            if (discarded.itemId == equippedItemId)
            {
                equippedItemId = "";
            }
            if (!string.IsNullOrEmpty(discarded.itemId) && discarded.count > 0)
            {
                NotifyItemThrownOut(discarded.itemId, discarded.count);
            }
        }

        ownedItems[slotIndex] = new InventorySlot
        {
            itemId = incomingItemId,
            count = incomingDef.stackable ? incomingAmount : 1
        };

        SyncDebugFields();
        if (logInventoryDebug)
        {
            Debug.Log($"[InventoryManager] Replaced slot {slotIndex} with '{incomingItemId}'. Slots used: {usedSlotCount}/{MaxSlots}");
        }
        OnInventoryChanged?.Invoke();
        OnThrowOutResolved?.Invoke(incomingItemId, true);
        return true;
    }

    public bool RemoveItem(string itemId, int amount = 1)
    {
        if (string.IsNullOrEmpty(itemId) || amount <= 0) { return false; }

        for (int i = ownedItems.Count - 1; i >= 0; i--)
        {
            if (ownedItems[i] != null && ownedItems[i].itemId == itemId)
            {
                if (ownedItems[i].count < amount) { return false; }
                ownedItems[i].count -= amount;
                if (ownedItems[i].count <= 0)
                {
                    if (itemId == equippedItemId)
                    {
                        equippedItemId = "";
                    }
                    ownedItems.RemoveAt(i);
                }
                SyncDebugFields();
                OnInventoryChanged?.Invoke();
                return true;
            }
        }
        return false;
    }

    public void EquipWeapon(ItemDefinition def, Player player)
    {
        if (def == null) { return; }

        if (def.ATK > 0 || def.AOE > 0)
        {
            equippedItemId = def.id;
            if (player != null) { player.dmgATK = def.ATK; player.dmgAOE = def.AOE; }
        }

        OnInventoryChanged?.Invoke();
    }
}