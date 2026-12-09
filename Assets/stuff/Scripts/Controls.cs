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

    private bool pendingAOE = false;

    private bool HasCombat => ene != null && ene.MobCount > 0 && !ene.AllDead && fight != null;

    private void OnEnable()
    {
        SceneManager.sceneLoaded += OnSceneLoaded;
        BindSceneReferences();
        RefreshCombatUiState();
    }

    private void OnDisable()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        BindSceneReferences();
        RefreshCombatUiState();
    }

    private void Start()
    {
        BindSceneReferences();
        RefreshCombatUiState();
    }

    public void BindSceneReferences()
    {
        // Always re-find scene-local objects on scene change (don't gate behind == null,
        // because destroyed Unity objects evaluate to null only after end-of-frame)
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

    private void RefreshCombatUiState()
    {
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
        if (ene != null)
        {
            ene.CancelTargetSelection();
        }
        ShowAttackChoices();
    }

    public void UseItem()
    {
        if (player != null && player.isDead) { return; }
    }
}