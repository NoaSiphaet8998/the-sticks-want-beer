using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

public class Controls : MonoBehaviour
{
    public Enemies ene;
    public Player player;
    public FightState fight;

    [Header("Action UI Panels")]
    [Tooltip("Parent or container holding the ATK and AOE buttons.")]
    public GameObject attackChoiceGroup;
    [Tooltip("Parent or container holding the Confirm and Cancel buttons.")]
    public GameObject confirmCancelGroup;

    [Header("DDOL Hint Panel Control")]
    [Tooltip("Optional override; if empty, Controls searches DDOL and active scenes for the hint panel.")]
    public GameObject hintPanelOverride;
    public string hintPanelObjectName = "HintPanel";
    public bool logControlsDebug = true;

    private bool pendingAOE = false;
    private bool keepHintVisibleUntilExit = false;
    private string activePinnedHintKey = "";

    private bool HasCombat => ene != null && ene.MobCount > 0 && !ene.AllDead && fight != null;

    private void OnEnable()
    {
        SceneManager.sceneLoaded += OnSceneLoaded;
        BindSceneReferences();
        RefreshCombatUiState();
        LogState("OnEnable");
    }

    private void OnDisable()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        LogState("OnDisable");
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        keepHintVisibleUntilExit = false;
        activePinnedHintKey = "";
        BindSceneReferences();
        RefreshCombatUiState();
        LogState($"OnSceneLoaded({scene.name})");
    }

    private void Start()
    {
        BindSceneReferences();
        RefreshCombatUiState();
        LogState("Start");
    }

    public void BindSceneReferences()
    {
        player = FindAnyObjectByType<Player>();
        ene = FindAnyObjectByType<Enemies>();
        fight = FindAnyObjectByType<FightState>();

        if (fight != null)
        {
            fight.cntrls = gameObject;
            if (player != null && fight.player == null) { fight.player = player; }
            if (ene != null && fight.ene == null) { fight.ene = ene; }
        }

        if (ene != null)
        {
            if (player != null && ene.player == null) { ene.player = player; }
            if (fight != null && ene.fight == null) { ene.fight = fight; }
        }
    }

    public GameObject ResolveHintPanel()
    {
        if (hintPanelOverride != null) { return hintPanelOverride; }

        if (DialogueManager.Instance != null && DialogueManager.Instance.systemHintPanel != null)
        {
            return DialogueManager.Instance.systemHintPanel;
        }

        List<GameObject> candidates = new List<GameObject>();
        GameObject[] all = Resources.FindObjectsOfTypeAll<GameObject>();
        for (int i = 0; i < all.Length; i++)
        {
            GameObject go = all[i];
            if (go == null) { continue; }
            if (go.hideFlags != HideFlags.None && go.hideFlags != HideFlags.NotEditable) { continue; }
            if (!go.scene.IsValid() || go.scene.name == "DontDestroyOnLoad")
            {
                if (go.name == hintPanelObjectName || go.name.ToLower().Contains("hint"))
                {
                    candidates.Add(go);
                }
            }
        }

        if (logControlsDebug)
        {
            Debug.Log($"[Controls][DBG] ResolveHintPanel found {candidates.Count} DDOL hint candidates.");
        }
        return candidates.Count > 0 ? candidates[0] : null;
    }

    public void ShowPinnedHint(string hintKey)
    {
        keepHintVisibleUntilExit = true;
        activePinnedHintKey = hintKey ?? "";
        if (!gameObject.activeSelf) { gameObject.SetActive(true); }

        if (attackChoiceGroup != null) { attackChoiceGroup.SetActive(false); }
        if (confirmCancelGroup != null) { confirmCancelGroup.SetActive(false); }

        GameObject panel = ResolveHintPanel();
        if (panel != null)
        {
            Transform cur = panel.transform;
            while (cur != null)
            {
                if (!cur.gameObject.activeSelf) { cur.gameObject.SetActive(true); }
                cur = cur.parent;
            }
            panel.SetActive(true);
        }

        DialogueManager dm = DialogueManager.Instance;
        if (dm != null && !string.IsNullOrEmpty(hintKey))
        {
            if (dm.HasDialogue(hintKey))
            {
                dm.StartDialogue(hintKey);
            }
            else if (dm.systemHintText != null)
            {
                dm.systemHintText.text = hintKey;
            }
        }

        if (logControlsDebug)
        {
            Debug.Log($"[Controls][DBG] ShowPinnedHint('{hintKey}') panel={(panel != null ? panel.name : "NULL")} active={panel?.activeSelf} dmActive={dm?.IsDialogueActive}");
        }
    }

    public void ReleasePinnedHintOnSceneExit()
    {
        keepHintVisibleUntilExit = false;
        activePinnedHintKey = "";
        GameObject panel = ResolveHintPanel();
        if (panel != null) { panel.SetActive(false); }
        if (logControlsDebug)
        {
            Debug.Log("[Controls][DBG] ReleasePinnedHintOnSceneExit -> hint panel deactivated.");
        }
    }

    private void RefreshCombatUiState()
    {
        if (keepHintVisibleUntilExit)
        {
            if (attackChoiceGroup != null) { attackChoiceGroup.SetActive(false); }
            if (confirmCancelGroup != null) { confirmCancelGroup.SetActive(false); }
            return;
        }

        if (!HasCombat)
        {
            if (attackChoiceGroup != null) { attackChoiceGroup.SetActive(false); }
            if (confirmCancelGroup != null) { confirmCancelGroup.SetActive(false); }
            return;
        }
        ShowAttackChoices();
    }

    public void ShowAttackChoices()
    {
        if (keepHintVisibleUntilExit) { return; }
        if (!HasCombat)
        {
            if (attackChoiceGroup != null) { attackChoiceGroup.SetActive(false); }
            if (confirmCancelGroup != null) { confirmCancelGroup.SetActive(false); }
            return;
        }
        if (attackChoiceGroup != null) { attackChoiceGroup.SetActive(true); }
        if (confirmCancelGroup != null) { confirmCancelGroup.SetActive(false); }
    }

    private void ShowConfirmCancel()
    {
        if (attackChoiceGroup != null) { attackChoiceGroup.SetActive(false); }
        if (confirmCancelGroup != null) { confirmCancelGroup.SetActive(true); }
    }

    public void ATK()
    {
        if (player == null || ene == null || fight == null) { BindSceneReferences(); }
        if (!HasCombat || (player != null && player.isDead)) { return; }
        if (fight.IsTurnInProgress) { return; }

        if (ene.BeginTargetSelection(false))
        {
            pendingAOE = false;
            ShowConfirmCancel();
        }
    }

    public void AOE()
    {
        if (player == null || ene == null || fight == null) { BindSceneReferences(); }
        if (!HasCombat || (player != null && player.isDead)) { return; }
        if (fight.IsTurnInProgress) { return; }

        if (ene.BeginTargetSelection(true))
        {
            pendingAOE = true;
            ShowConfirmCancel();
        }
    }

    public void ConfirmAttack()
    {
        if (player == null || ene == null || fight == null) { BindSceneReferences(); }
        if (!HasCombat || (player != null && player.isDead)) { return; }

        int chosenTarget = ene.SelectedEnemyIndex;
        bool isAOE = pendingAOE;

        ene.CancelTargetSelection();
        ShowAttackChoices();

        if (isAOE)
        {
            fight.ExecutePlayerAction(PlayerActionType.AOE);
        }
        else if (chosenTarget >= 0)
        {
            fight.ExecutePlayerAction(PlayerActionType.SingleATK, chosenTarget);
        }
    }

    public void CancelAttack()
    {
        if (ene != null) { ene.CancelTargetSelection(); }
        ShowAttackChoices();
    }

    public void UseItem()
    {
        if (player != null && player.isDead) { return; }
    }

    private void LogState(string tag)
    {
        if (!logControlsDebug) { return; }
        Debug.Log($"[Controls][DBG:{tag}] scene={SceneManager.GetActiveScene().name} keepHint={keepHintVisibleUntilExit} pinnedKey='{activePinnedHintKey}' hasCombat={HasCombat} atkGroup={attackChoiceGroup?.activeSelf}");
    }
}