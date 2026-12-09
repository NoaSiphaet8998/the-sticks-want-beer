using System;
using System.Collections.Generic;
using UnityEngine;

public class ItemSystem : MonoBehaviour
{
    public Player player;
    public Enemies enemies;
    public FightState fightState;

    [Header("Allowed Usable Items In This Scene")]
    [Tooltip("Only item IDs in this list can be used in the current scene/context.")]
    public List<string> usableItemIdsInScene = new List<string>();

    [Header("Special Item: Angered Enemy Type")]
    [Tooltip("Enemy type ID (matching EnemyList.json id) that survives and gets angered instead of killed.")]
    public int angeredEnemyTypeId = 1;
    public string angeredEnemyDialogueKey = "sus_food_anger";

    public event Action<string> OnDialogueTriggered;
    public event Action<int> OnEnemyTypeAngered;

    public bool IsItemUsableInCurrentScene(string itemId)
    {
        if (string.IsNullOrEmpty(itemId)) { return false; }
        if (!usableItemIdsInScene.Contains(itemId))
        {
            Debug.Log($"[ItemSystem] '{itemId}' is NOT in usableItemIdsInScene (count={usableItemIdsInScene.Count}).");
            return false;
        }

        ItemDefinition def = InventoryManager.Instance != null ? InventoryManager.Instance.GetItem(itemId) : null;
        if (def == null)
        {
            Debug.LogWarning($"[ItemSystem] ItemDefinition not found for '{itemId}'.");
            return false;
        }

        if (def.category == "EquipWeapon" && fightState != null && fightState.IsWeaponSwapLocked)
        {
            Debug.Log($"[ItemSystem] Weapon '{itemId}' swap locked mid-fight.");
            return false;
        }

        if (def.category == "Berry")
        {
            bool berryOk = player != null && !player.isDead && player.hp < player.maxHP && InventoryManager.Instance.GetItemCount(itemId) > 0;
            Debug.Log($"[ItemSystem] Berry '{itemId}' check -> hp={player?.hp}/{player?.maxHP}, owned={InventoryManager.Instance.GetItemCount(itemId)}, ok={berryOk}");
            return berryOk;
        }

        return true;
    }

    public int GetMaxBerryUseCount(string itemId)
    {
        if (InventoryManager.Instance == null || player == null) { return 0; }
        int owned = InventoryManager.Instance.GetItemCount(itemId);
        int missingHp = Mathf.Max(0, player.maxHP - player.hp);
        return Mathf.Min(owned, missingHp);
    }

    public bool UseItem(string itemId, int quantity = 1)
    {
        if (!IsItemUsableInCurrentScene(itemId) || InventoryManager.Instance == null) { return false; }

        ItemDefinition def = InventoryManager.Instance.GetItem(itemId);
        if (def == null) { return false; }

        switch (def.category)
        {
            case "Berry":
                int maxAllowed = GetMaxBerryUseCount(itemId);
                int eatCount = Mathf.Clamp(quantity, 1, Mathf.Max(1, maxAllowed));
                if (maxAllowed <= 0) { return false; }

                if (!InventoryManager.Instance.RemoveItem(itemId, eatCount)) { return false; }

                player.SetHP(player.hp + eatCount * def.HP);
                return true;

            case "EquipWeapon":
                InventoryManager.Instance.EquipWeapon(def, player);
                return true;

            case "ClearExceptAngered":
                if (!InventoryManager.Instance.RemoveItem(itemId, 1)) { return false; }
                TriggerClearExceptAngered(def.dialogueKey);
                return true;

            case "Dialogue":
                if (!string.IsNullOrEmpty(def.dialogueKey))
                {
                    OnDialogueTriggered?.Invoke(def.dialogueKey);
                }
                return true;

            default:
                return false;
        }
    }

    private void TriggerClearExceptAngered(string itemDialogueKey)
    {
        bool anyAngeredFound = false;

        if (enemies != null)
        {
            for (int i = 0; i < enemies.MobCount; i++)
            {
                if (enemies.GetMobTypeId(i) == angeredEnemyTypeId)
                {
                    // Any enemy of this type survives and becomes angered instead of being killed
                    anyAngeredFound = true;
                    continue;
                }
                enemies.Hurt(i, 9999);
            }
        }

        if (anyAngeredFound)
        {
            OnEnemyTypeAngered?.Invoke(angeredEnemyTypeId);
        }

        string keyToFire = !string.IsNullOrEmpty(itemDialogueKey) ? itemDialogueKey : angeredEnemyDialogueKey;
        if (!string.IsNullOrEmpty(keyToFire))
        {
            OnDialogueTriggered?.Invoke(keyToFire);
        }

        // Begin battle with the angered enemy's turn rather than the player's
        if (fightState != null)
        {
            fightState.StartAngeredEnemyTurn();
        }
    }
}