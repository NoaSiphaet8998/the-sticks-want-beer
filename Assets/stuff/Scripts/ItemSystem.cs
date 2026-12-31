using System;
using System.Collections;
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

    [Header("Suicide Event (Outside Active Battle)")]
    public SpriteRenderer suicideTargetRenderer;
    public Sprite[] suicideFrames;
    [Min(0.1f)] public float suicideFrameSpeed = 10f;
    public string suicideDeathReason = "suspicious_food_suicide";

    [HideInInspector] public BanditEncounterController activeBanditEncounter;
    private bool isRunningSpecialAction = false;

    public bool IsInActiveBattle()
    {
        bool hasLiving = enemies != null && enemies.MobCount > 0 && !enemies.AllDead;
        bool battleFlag = player != null && player.battleActive;
        bool controlsActive = fightState != null && fightState.cntrls != null && fightState.cntrls.activeSelf;
        return hasLiving && (battleFlag || controlsActive || (fightState != null && fightState.IsTurnInProgress));
    }

    public bool IsItemUsableInCurrentScene(string itemId)
    {
        if (string.IsNullOrEmpty(itemId) || isRunningSpecialAction) { return false; }

        ItemDefinition def = InventoryManager.Instance != null ? InventoryManager.Instance.GetItem(itemId) : null;
        if (def == null) { return false; }

        if (activeBanditEncounter != null && activeBanditEncounter.IsWaitingForHandover)
        {
            return InventoryManager.Instance.GetItemCount(itemId) > 0;
        }

        if (def.category == "ClearExceptAngered" && !IsInActiveBattle())
        {
            return player != null && !player.isDead && InventoryManager.Instance.GetItemCount(itemId) > 0;
        }

        if (!usableItemIdsInScene.Contains(itemId)) { return false; }
        if (def.category == "EquipWeapon" && fightState != null && fightState.IsWeaponSwapLocked) { return false; }

        if (def.category == "Berry")
        {
            return player != null && !player.isDead && player.hp < player.maxHP &&
                   InventoryManager.Instance.GetItemCount(itemId) > 0;
        }

        return true;
    }

    public bool UseItem(string itemId, int quantity = 1)
    {
        if (!IsItemUsableInCurrentScene(itemId) || InventoryManager.Instance == null) { return false; }
        ItemDefinition def = InventoryManager.Instance.GetItem(itemId);
        if (def == null) { return false; }

        if (activeBanditEncounter != null && activeBanditEncounter.IsWaitingForHandover)
        {
            return activeBanditEncounter.HandleInventoryHandover(itemId, def);
        }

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
                if (!IsInActiveBattle())
                {
                    StartCoroutine(SuicideSequence());
                }
                else
                {
                    StartCoroutine(ClearExceptAngeredRoutine(def.dialogueKey));
                }
                return true;

            case "Dialogue":
                if (!string.IsNullOrEmpty(def.dialogueKey)) { OnDialogueTriggered?.Invoke(def.dialogueKey); }
                return true;

            default:
                return false;
        }
    }

    private IEnumerator ClearExceptAngeredRoutine(string itemDialogueKey)
    {
        isRunningSpecialAction = true;
        bool anyAngeredFound = false;

        if (enemies != null)
        {
            for (int i = 0; i < enemies.MobCount; i++)
            {
                if (enemies.GetMobTypeId(i) == angeredEnemyTypeId)
                {
                    anyAngeredFound = true;
                    continue;
                }
                enemies.Hurt(i, 9999);
            }
            yield return new WaitUntil(() => !enemies.isAnyPlayingDeath);
        }
        if (enemies != null && enemies.AllDead)
        {
            if (DialogueManager.Instance != null)
            {
                DialogueManager.Instance.ForceCloseDialogue();
            }
            if (fightState != null)
            {
                fightState.SetControlsChildrenActive(false);
                if (fightState.atkChoicePanel != null) { fightState.atkChoicePanel.SetActive(false); }
                fightState.CompleteBattleVictory();
            }
            SceneItemPickups pickups = FindAnyObjectByType<SceneItemPickups>();
            if (pickups != null)
            {
                pickups.enabled = true;
                pickups.ApplyAllVisualStates();
            }
            isRunningSpecialAction = false;
            yield break;
        }
        if (enemies != null && enemies.AllDead)
        {
            if (fightState != null) { fightState.CompleteBattleVictory(); }
            isRunningSpecialAction = false;
            yield break;
        }

        if (anyAngeredFound) { OnEnemyTypeAngered?.Invoke(angeredEnemyTypeId); }

        string keyToFire = !string.IsNullOrEmpty(itemDialogueKey) ? itemDialogueKey : angeredEnemyDialogueKey;
        if (!string.IsNullOrEmpty(keyToFire)) { OnDialogueTriggered?.Invoke(keyToFire); }

        if (fightState != null) { fightState.StartAngeredEnemyTurn(); }
        isRunningSpecialAction = false;
    }

    public void SetControlsChildUIsActive(bool active)
    {
        if (fightState.cntrls == null) { return; }
        if (!fightState.cntrls.activeSelf) { fightState.cntrls.SetActive(true); }

        Transform root = fightState.cntrls.transform;
        for (int i = 0; i < root.childCount; i++)
        {
            Transform child = root.GetChild(i);
            if (child != null)
            {
                child.gameObject.SetActive(active);
            }
        }
    }

    private IEnumerator SuicideSequence()
    {
        isRunningSpecialAction = true;

        SetControlsChildUIsActive(false);

        SpriteRenderer playerOwnRenderer = player != null ? player.GetComponent<SpriteRenderer>() : null;
        if (playerOwnRenderer != null)
        {
            playerOwnRenderer.enabled = false;
        }

        if (suicideTargetRenderer != null && suicideFrames != null && suicideFrames.Length > 0)
        {
            float delay = 1f / Mathf.Max(0.1f, suicideFrameSpeed);
            for (int i = 0; i < suicideFrames.Length; i++)
            {
                if (suicideFrames[i] != null)
                {
                    suicideTargetRenderer.sprite = suicideFrames[i];
                }
                yield return new WaitForSeconds(delay);
            }
        }

        isRunningSpecialAction = false;
        if (player != null)
        {
            player.Die(suicideDeathReason);
        }
    }

    public int GetMaxBerryUseCount(string itemId)
    {
        if (InventoryManager.Instance == null || player == null) { return 0; }
        int owned = InventoryManager.Instance.GetItemCount(itemId);
        int missingHp = Mathf.Max(0, player.maxHP - player.hp);
        return Mathf.Min(owned, missingHp);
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