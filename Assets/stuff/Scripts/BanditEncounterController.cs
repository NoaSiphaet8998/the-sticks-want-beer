using System;
using UnityEngine;
using UnityEngine.UI;

public class BanditEncounterController : MonoBehaviour
{
    [Header("Scene References")]
    public Player player;
    public PlayerSceneFlow sceneFlow;
    public FightState fightState;
    public ItemSystem itemSystem;

    [Header("Dialogue IDs (DialogueList.json)")]
    public string entryDialogueId = "bandits_intro";
    public string nonValuableDialogueId = "bandits_bioweapon";
    public string valuableDialogueId = "bandits_bye_money";
    public string refuseDialogueId = "bandits_hell_no";

    [Header("Handover Prompt UI")]
    public GameObject handoverPromptRoot;
    public Button refuseButton;
    public bool consumeValuableItemOnHandover = true;

    public bool IsWaitingForHandover { get; private set; }

    private bool entryTriggered = false;
    private Action pendingAfterDialogueAction;
    private string activeDialogueId = "";

    private void OnEnable()
    {
        ResolveRefs();
        if (itemSystem != null) { itemSystem.activeBanditEncounter = this; }
        if (DialogueManager.Instance != null)
        {
            DialogueManager.Instance.OnDialogueStarted += HandleDialogueStarted;
            DialogueManager.Instance.OnDialogueEnded += HandleDialogueEnded;
        }
        if (refuseButton != null)
        {
            refuseButton.onClick.RemoveListener(OnRefuseClicked);
            refuseButton.onClick.AddListener(OnRefuseClicked);
        }
        if (handoverPromptRoot != null) { handoverPromptRoot.SetActive(false); }
    }

    private void OnDisable()
    {
        if (itemSystem != null && itemSystem.activeBanditEncounter == this)
        {
            itemSystem.activeBanditEncounter = null;
        }
        if (DialogueManager.Instance != null)
        {
            DialogueManager.Instance.OnDialogueStarted -= HandleDialogueStarted;
            DialogueManager.Instance.OnDialogueEnded -= HandleDialogueEnded;
        }
    }

    private void Update()
    {
        if (entryTriggered) { return; }
        ResolveRefs();

        bool entranceDone = sceneFlow == null || sceneFlow.EntranceComplete;
        if (entranceDone && DialogueManager.Instance != null && !DialogueManager.Instance.IsDialogueActive)
        {
            entryTriggered = true;
            if (player != null) { player.battleActive = false; }
            if (fightState != null) { fightState.SetControlsChildrenActive(false); }
            DialogueManager.Instance.StartDialogue(entryDialogueId);
        }
    }

    private void HandleDialogueStarted(string id) => activeDialogueId = id;

    private void HandleDialogueEnded(string id)
    {
        if (pendingAfterDialogueAction != null)
        {
            Action cb = pendingAfterDialogueAction;
            pendingAfterDialogueAction = null;
            cb.Invoke();
            return;
        }

        if (string.Equals(id, entryDialogueId, StringComparison.OrdinalIgnoreCase))
        {
            BeginHandoverWait();
            return;
        }

        if (fightState != null)
        {
            fightState.SetControlsChildrenActive(true);
        }
    }

    public void BeginHandoverWait()
    {
        IsWaitingForHandover = true;
        if (handoverPromptRoot != null) { handoverPromptRoot.SetActive(true); }
    }

    public void OnRefuseClicked()
    {
        if (!IsWaitingForHandover) { return; }
        EndHandoverWait();
        pendingAfterDialogueAction = () => fightState?.StartBattleImmediate(playerStartsFirst: true);
        if (fightState != null) { fightState.SetControlsChildrenActive(false); }
        DialogueManager.Instance?.StartDialogue(refuseDialogueId);
    }

    public bool HandleInventoryHandover(string itemId, ItemDefinition def)
    {
        if (!IsWaitingForHandover || def == null) { return false; }
        EndHandoverWait();

        bool isNonValuable = string.Equals(itemId, "suspicious_food", StringComparison.OrdinalIgnoreCase) || !def.valuable;
        if (isNonValuable)
        {
            // Do NOT remove the item; bandits get angry and start first
            pendingAfterDialogueAction = () => fightState?.StartBattleImmediate(playerStartsFirst: false);
            if (fightState != null) { fightState.SetControlsChildrenActive(false); }
            DialogueManager.Instance?.StartDialogue(nonValuableDialogueId);
            return true;
        }

        if (consumeValuableItemOnHandover && InventoryManager.Instance != null)
        {
            InventoryManager.Instance.RemoveItem(itemId, 1);
        }

        pendingAfterDialogueAction = () => fightState?.TriggerImmediateSceneExit();
        if (fightState != null) { fightState.SetControlsChildrenActive(false); }
        DialogueManager.Instance?.StartDialogue(valuableDialogueId);
        return true;
    }

    private void EndHandoverWait()
    {
        IsWaitingForHandover = false;
        if (handoverPromptRoot != null) { handoverPromptRoot.SetActive(false); }
    }

    private void ResolveRefs()
    {
        if (player == null) { player = FindAnyObjectByType<Player>(); }
        if (sceneFlow == null) { sceneFlow = FindAnyObjectByType<PlayerSceneFlow>(); }
        if (fightState == null) { fightState = FindAnyObjectByType<FightState>(); }
        if (itemSystem == null) { itemSystem = FindAnyObjectByType<ItemSystem>(); }
    }
}