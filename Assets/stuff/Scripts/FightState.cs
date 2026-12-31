using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

public enum PlayerActionType
{
    SingleATK,
    AOE
}

public class FightState : MonoBehaviour
{
    public Player player;
    public Enemies ene;
    public PlayerSceneFlow sceneFlow;
    public GameObject cntrls;
    [Tooltip("Optional explicit reference to the ATK Choice panel; auto-finds a child named 'ATK Choice' under cntrls if null.")]
    public GameObject atkChoicePanel;

    [Header("Fight-First Scene & Entry Hint")]
    [Tooltip("True for normal fight-first scenes; leave FALSE for Bandits, Wolf King, and QTE boss scenes.")]
    public bool isFightFirstScene = true;
    public string normalFightHintKey = "norm_fight_hint";
    public bool showHintOnEntry = true;

    [Header("Lunge & Turn Timing")]
    public float playerMoveX = 0.75f;
    public float playerMoveY = 0f;
    public float enemyMoveX = -0.75f;
    public float enemyMoveY = 0f;
    public float moveDuration = 0.12f;
    public float betweenTurnsPause = 2f;

    [Header("Defeat & Shared Fade Settings")]
    public GameObject[] uiToDisableOnEnd;
    public SpriteRenderer blackFadeSprite;
    public float fadeToBlackDuration = 1f;
    public int defeatSceneIndex = 0;

    [Header("Scene End: Victory Exit (Right Edge vs Indoor Door Rect)")]
    [Tooltip("If true (indoor scenes), disables the right-edge viewport exit and requires clicking doorExitRect.")]
    public bool useDoorRectExit = false;
    [Tooltip("RectTransform representing the door out in indoor environments.")]
    public RectTransform doorExitRect;
    public Camera doorExitCamera;

    [Header("Outdoor Right-Edge Viewport Bounds (Used When useDoorRectExit is False)")]
    [Range(0f, 1f)]
    public float rightEdgeMinViewportX = 0.88f;
    [Range(0f, 1f)]
    public float clickAreaMinViewportY = 0f;
    [Range(0f, 1f)]
    public float clickAreaMaxViewportY = 1f;
    public RectTransform allowedClickArea;
    public bool blockWhenOverUI = false;
    public int nextSceneIndexOverride = -1;

    [Header("Debug Gizmos & Logs")]
    public bool showClickZoneGizmo = true;
    public Camera gizmoCamera;
    public bool logFightDebug = true;

    private bool turnInProgress = false;
    private bool sceneEnding = false;
    private bool victoryAdvanceReady = false;
    private bool weaponSwapLocked = false;
    private bool waitingForHintDismissClick = false;
    private float hintDismissUnlockTime = 0f;

    public bool IsTurnInProgress => turnInProgress;
    public bool IsWeaponSwapLocked => weaponSwapLocked;
    public bool IsHandlingVictoryExit => victoryAdvanceReady && !sceneEnding;

    private bool HasLivingEnemies => ene != null && ene.MobCount > 0 && !ene.AllDead;

    private void ResolveAtkChoicePanel()
    {
        if (atkChoicePanel != null || cntrls == null) { return; }
        Transform found = cntrls.transform.Find("ATK Choice");
        if (found != null)
        {
            atkChoicePanel = found.gameObject;
        }
    }

    private void EnsureControlsParentActive()
    {
        if (cntrls != null && !cntrls.activeSelf)
        {
            cntrls.SetActive(true);
        }
    }

    private void HideHintPanels()
    {
        if (DialogueManager.Instance != null)
        {
            if (DialogueManager.Instance.systemHintPanel != null)
            {
                DialogueManager.Instance.systemHintPanel.SetActive(false);
            }
            if (DialogueManager.Instance.characterDialoguePanel != null)
            {
                DialogueManager.Instance.characterDialoguePanel.SetActive(false);
            }
        }
    }

    private void SetAtkChoiceActive(bool active)
    {
        ResolveAtkChoicePanel();

        if (active)
        {
            EnsureControlsParentActive();
            HideHintPanels();
            if (atkChoicePanel != null)
            {
                atkChoicePanel.SetActive(true);
            }
        }
        else
        {
            if (atkChoicePanel != null)
            {
                atkChoicePanel.SetActive(false);
            }
        }
    }

    private void Start()
    {
        ResolveSceneReferences();
        ResolveAtkChoicePanel();

        if (player == null) { player = FindAnyObjectByType<Player>(); }
        if (ene == null) { ene = FindAnyObjectByType<Enemies>(); }
        if (sceneFlow == null) { sceneFlow = FindAnyObjectByType<PlayerSceneFlow>(); }

        if (player != null && ene != null && ene.player == null)
        {
            ene.player = player;
        }
        if (player != null)
        {
            if (player.blackFadeSprite == null && blackFadeSprite != null)
            {
                player.blackFadeSprite = blackFadeSprite;
            }
            player.fadeToBlackDuration = fadeToBlackDuration;
            player.firstSceneBuildIndex = defeatSceneIndex;
        }

        bool preservePreEntranceFade = sceneFlow != null && sceneFlow.fadeInBeforeEntrance;
        if (blackFadeSprite != null && !preservePreEntranceFade)
        {
            Color c = blackFadeSprite.color;
            c.a = 0f;
            blackFadeSprite.color = c;
            blackFadeSprite.gameObject.SetActive(false);
        }

        if (!HasLivingEnemies)
        {
            if (player != null) { player.battleActive = false; }
            SetAtkChoiceActive(false);
            victoryAdvanceReady = true;
            return;
        }

        if (player != null) { player.battleActive = true; }
        SetAtkChoiceActive(false);
        if (cntrls != null) { cntrls.SetActive(false); }
        Debug.Log("HasLivingEnemies: " + HasLivingEnemies + ", ene != null: " + (ene != null) + ", ene.MobCount: " + ene.MobCount + ", ene.AllDead: " + ene.AllDead + ", victoryAdvanceReady: " + victoryAdvanceReady);
    }

    public void ShowNormalFightHintAfterEntrance()
    {
        if (sceneEnding || (player != null && player.isDead)) { return; }
        if (!isFightFirstScene || !showHintOnEntry || !HasLivingEnemies) { return; }

        EnsureControlsParentActive();
        SetAtkChoiceActive(false);

        if (!string.IsNullOrEmpty(normalFightHintKey) &&
            DialogueManager.Instance != null &&
            DialogueManager.Instance.HasDialogue(normalFightHintKey))
        {
            DialogueManager.Instance.StartDialogue(normalFightHintKey);
        }

        waitingForHintDismissClick = true;
        hintDismissUnlockTime = Time.unscaledTime + 0.15f;
    }

    public void ActivateControlsAfterEntrance()
    {
        if (sceneEnding || (player != null && player.isDead)) { return; }
        if (!isFightFirstScene || !HasLivingEnemies) { return; }
        if (player != null) { player.battleActive = true; }
        ShowNormalFightHintAfterEntrance();
    }

    public void StartBattleAfterWalk()
    {
        ResolveSceneReferences();
        if (sceneEnding || (player != null && player.isDead)) { return; }
        if (!HasLivingEnemies)
        {
            HandleVictory();
            return;
        }
        if (player != null) { player.battleActive = true; }
        if (isFightFirstScene)
        {
            ShowNormalFightHintAfterEntrance();
        }
        else
        {
            SetAtkChoiceActive(true);
        }
    }

    public void LockWeaponSwap(string reason)
    {
        if (!HasLivingEnemies || weaponSwapLocked) { return; }
        weaponSwapLocked = true;
        if (logFightDebug)
        {
            Debug.Log($"[FightState] Weapon swapping LOCKED mid-fight (trigger: {reason}).");
        }
    }

    private bool IsClickOnSelectableButton(Vector2 screenPos)
    {
        if (EventSystem.current == null) { return false; }
        PointerEventData ped = new PointerEventData(EventSystem.current) { position = screenPos };
        List<RaycastResult> hits = new List<RaycastResult>();
        EventSystem.current.RaycastAll(ped, hits);
        for (int i = 0; i < hits.Count; i++)
        {
            if (hits[i].gameObject != null && hits[i].gameObject.GetComponentInParent<Selectable>() != null)
            {
                return true;
            }
        }
        return false;
    }

    private void Update()
    {
        if (waitingForHintDismissClick && !sceneEnding && (player == null || !player.isDead))
        {
            if (Time.unscaledTime >= hintDismissUnlockTime && Input.GetMouseButtonDown(0))
            {
                bool bookBlocking = MemoryBookUI.IsBlockingWorldClick();
                InventoryUI invUi = FindAnyObjectByType<InventoryUI>();
                bool invBlocking = invUi != null && invUi.IsBlockingOverlayOpen;

                if (!bookBlocking && !invBlocking && !IsClickOnSelectableButton(Input.mousePosition))
                {
                    waitingForHintDismissClick = false;
                    if (DialogueManager.Instance != null && DialogueManager.Instance.IsDialogueActive)
                    {
                        DialogueManager.Instance.ForceCloseDialogue();
                    }
                    SetAtkChoiceActive(true);
                }
            }
        }

        if (!victoryAdvanceReady || sceneEnding) { return; }
        if (player != null && (player.isDead || player.battleActive)) { return; }

        if (Input.GetMouseButtonDown(0))
        {
            if (blockWhenOverUI && EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())
            {
                return;
            }

            if (IsClickInAllowedRightRegion(Input.mousePosition))
            {
                BeginVictoryExitSequence();
            }
        }
    }

    private bool IsClickInAllowedRightRegion(Vector2 screenPos)
    {
        bool activeDoorMode = useDoorRectExit || (sceneFlow != null && sceneFlow.useDoorRectExit);
        if (activeDoorMode)
        {
            RectTransform targetDoor = doorExitRect != null
                ? doorExitRect
                : (sceneFlow != null ? sceneFlow.doorExitRect : null);
            Camera cam = doorExitCamera != null
                ? doorExitCamera
                : (sceneFlow != null ? sceneFlow.doorExitCamera : null);

            if (targetDoor == null || !targetDoor.gameObject.activeInHierarchy) { return false; }

            Camera resolvedCam = PlayerSceneFlow.ResolveCanvasCamera(targetDoor, cam);
            return RectTransformUtility.RectangleContainsScreenPoint(targetDoor, screenPos, resolvedCam);
        }

        if (Screen.width <= 0 || Screen.height <= 0) { return false; }

        float vx = screenPos.x / Screen.width;
        float vy = screenPos.y / Screen.height;

        bool inRightViewport = vx >= rightEdgeMinViewportX &&
                               vy >= clickAreaMinViewportY &&
                               vy <= clickAreaMaxViewportY;

        if (!inRightViewport) { return false; }

        if (allowedClickArea != null)
        {
            Camera resolvedCam = PlayerSceneFlow.ResolveCanvasCamera(allowedClickArea, doorExitCamera);
            return RectTransformUtility.RectangleContainsScreenPoint(allowedClickArea, screenPos, resolvedCam);
        }

        return true;
    }

    private void BeginVictoryExitSequence()
    {
        Controls ctrls = FindAnyObjectByType<Controls>();
        ctrls?.ReleasePinnedHintOnSceneExit();
        sceneEnding = true;
        victoryAdvanceReady = false;
        waitingForHintDismissClick = false;
        if (player != null) { player.battleActive = false; }

        int targetIndex = nextSceneIndexOverride >= 0
            ? nextSceneIndexOverride
            : SceneManager.GetActiveScene().buildIndex + 1;

        if (targetIndex >= SceneManager.sceneCountInBuildSettings) { targetIndex = 0; }

        if (sceneFlow != null && player != null)
        {
            sceneFlow.QueueOrBeginExitToNextScene(targetIndex);
        }
        else
        {
            SceneManager.LoadScene(targetIndex);
        }
    }

    public void ExecutePlayerAction(PlayerActionType actionType, int targetId = 0)
    {
        if (!HasLivingEnemies || turnInProgress || sceneEnding || (player != null && player.isDead)) { return; }
        waitingForHintDismissClick = false;
        LockWeaponSwap($"PlayerAction({actionType})");
        StartCoroutine(RunTurnCycle(actionType, targetId));
    }

    public void PlayerTurnOver()
    {
        if (!HasLivingEnemies || turnInProgress || sceneEnding || (player != null && player.isDead)) { return; }
        LockWeaponSwap("PlayerTurnOver");
        StartCoroutine(RunTurnCycle(PlayerActionType.SingleATK, 0));
    }

    private IEnumerator RunTurnCycle(PlayerActionType actionType, int targetId)
    {
        turnInProgress = true;
        SetAtkChoiceActive(false);

        if (player != null)
        {
            yield return StartCoroutine(player.MoveLunge(playerMoveX, playerMoveY, moveDuration));
            yield return new WaitUntil(() => !player.isMoving);

            if (ene != null)
            {
                if (actionType == PlayerActionType.AOE)
                {
                    for (int idx = 0; idx < ene.MobCount; idx++) { ene.Hurt(idx, player.dmgAOE); }
                }
                else
                {
                    ene.Hurt(targetId, player.dmgATK);
                }

                yield return new WaitUntil(() => !ene.isAnyPlayingDeath);

                if (ene.AllDead)
                {
                    HandleVictory();
                    turnInProgress = false;
                    yield break;
                }
            }
        }

        if (betweenTurnsPause > 0f) { yield return new WaitForSeconds(betweenTurnsPause); }

        if (ene != null && player != null && !player.isDead)
        {
            yield return StartCoroutine(ene.MoveAllLunge(enemyMoveX, enemyMoveY, moveDuration));
            yield return new WaitUntil(() => !ene.isMoving);

            ene.Attack();
            yield return new WaitUntil(() => !player.isPlayingDeath);

            if (player.isDead)
            {
                HandleDefeat();
                turnInProgress = false;
                yield break;
            }
        }

        if (player != null && !player.isDead && !sceneEnding) { EnemyTurnOver(); }
        turnInProgress = false;
    }

    private void HandleVictory()
    {
        waitingForHintDismissClick = false;
        SetAtkChoiceActive(false);
        if (ene != null) { ene.HideEmptyHeartDisplays(); }
        if (player != null)
        {
            player.battleActive = false;
            player.SetState(PlayerFlowState.Waiting);
        }
        if (sceneFlow != null) { sceneFlow.NotifyBattleEnded(); }
        SceneItemPickups pickups = FindAnyObjectByType<SceneItemPickups>();
        if (pickups != null) { pickups.ApplyAllVisualStates(); }
        victoryAdvanceReady = true;
        FindAnyObjectByType<SceneDialogueInteractables>()?.NotifyBanditsDefeatedByFight();
        Debug.Log("HasLivingEnemies: " + HasLivingEnemies + ", ene != null: " + (ene != null) + ", ene.MobCount: " + ene.MobCount + ", ene.AllDead: " + ene.AllDead + ", victoryAdvanceReady: "+ victoryAdvanceReady);
    }

    private void HandleDefeat()
    {
        if (sceneEnding) { return; }
        sceneEnding = true;
        waitingForHintDismissClick = false;
        SetAtkChoiceActive(false);

        if (uiToDisableOnEnd != null)
        {
            foreach (GameObject uiObj in uiToDisableOnEnd)
            {
                if (uiObj != null) { uiObj.SetActive(false); }
            }
        }

        if (player == null) { SceneManager.LoadScene(defeatSceneIndex); }
    }

    public void EnemyTurnOver()
    {
        if (!sceneEnding && HasLivingEnemies && (player == null || !player.isDead))
        {
            SetAtkChoiceActive(true);
        }
    }

    public void StartAngeredEnemyTurn()
    {
        if (!HasLivingEnemies || turnInProgress || sceneEnding || (player != null && player.isDead)) { return; }
        StartCoroutine(RunEnemyOnlyTurn());
    }

    private IEnumerator RunEnemyOnlyTurn()
    {
        turnInProgress = true;
        SetAtkChoiceActive(false);

        if (ene != null && player != null && !player.isDead)
        {
            yield return StartCoroutine(ene.MoveAllLunge(enemyMoveX, enemyMoveY, moveDuration));
            yield return new WaitUntil(() => !ene.isMoving);

            ene.Attack();
            yield return new WaitUntil(() => !player.isPlayingDeath);

            if (player.isDead)
            {
                HandleDefeat();
                turnInProgress = false;
                yield break;
            }
        }

        if (player != null && !player.isDead && !sceneEnding) { EnemyTurnOver(); }
        turnInProgress = false;
    }

    private void ResolveSceneReferences()
    {
        if (player == null) { player = FindAnyObjectByType<Player>(); }
        if (ene == null) { ene = FindAnyObjectByType<Enemies>(); }
        if (sceneFlow == null) { sceneFlow = FindAnyObjectByType<PlayerSceneFlow>(); }
        if (cntrls == null)
        {
            Controls foundControls = FindAnyObjectByType<Controls>(FindObjectsInactive.Include);
            if (foundControls != null)
            {
                cntrls = foundControls.gameObject;
                foundControls.BindSceneReferences();
            }
        }
        ResolveAtkChoicePanel();
    }

    public void CompleteBattleVictory() { if (!sceneEnding) { HandleVictory(); } }
    public void TriggerImmediateSceneExit() { if (!sceneEnding) { BeginVictoryExitSequence(); } }

    public void StartBattleImmediate(bool playerStartsFirst)
    {
        ResolveSceneReferences();
        if (sceneEnding || (player != null && player.isDead)) { return; }

        victoryAdvanceReady = false;
        weaponSwapLocked = false;
        turnInProgress = false;
        waitingForHintDismissClick = false;

        if (player != null)
        {
            player.battleActive = true;
            player.SetState(PlayerFlowState.Waiting);
        }

        if (!HasLivingEnemies)
        {
            HandleVictory();
            return;
        }

        if (playerStartsFirst) { SetControlsChildrenActive(true); }
        else
        {
            SetControlsChildrenActive(false);
            StartAngeredEnemyTurn();
        }
    }

    public void SetControlsChildrenActive(bool active)
    {
        if (cntrls == null) { return; }
        if (active) { EnsureControlsParentActive(); }

        ResolveAtkChoicePanel();
        if (atkChoicePanel != null)
        {
            SetAtkChoiceActive(active);
            return;
        }

        Transform root = cntrls.transform;
        for (int i = 0; i < root.childCount; i++)
        {
            Transform child = root.GetChild(i);
            if (child != null) { child.gameObject.SetActive(active); }
        }
    }

    private void OnDrawGizmos()
    {
        if (!showClickZoneGizmo) { return; }
        if (useDoorRectExit || (sceneFlow != null && sceneFlow.useDoorRectExit)) { return; }

        Camera cam = gizmoCamera != null ? gizmoCamera : Camera.main;
        if (cam == null) { return; }

        float zDepth = Mathf.Abs(cam.transform.position.z);
        float minX = Mathf.Clamp01(rightEdgeMinViewportX);
        float minY = Mathf.Clamp01(Mathf.Min(clickAreaMinViewportY, clickAreaMaxViewportY));
        float maxY = Mathf.Clamp01(Mathf.Max(clickAreaMinViewportY, clickAreaMaxViewportY));

        Vector3 bottomLeft = cam.ViewportToWorldPoint(new Vector3(minX, minY, zDepth));
        Vector3 topLeft = cam.ViewportToWorldPoint(new Vector3(minX, maxY, zDepth));
        Vector3 topRight = cam.ViewportToWorldPoint(new Vector3(1f, maxY, zDepth));
        Vector3 bottomRight = cam.ViewportToWorldPoint(new Vector3(1f, minY, zDepth));

        bottomLeft.z = topLeft.z = topRight.z = bottomRight.z = 0f;

        Color zoneColor = victoryAdvanceReady ? new Color(0.2f, 1f, 0.4f, 0.85f) : new Color(0f, 0.85f, 1f, 0.65f);
        Gizmos.color = zoneColor;
        Gizmos.DrawLine(bottomLeft, topLeft);
        Gizmos.DrawLine(topLeft, topRight);
        Gizmos.DrawLine(topRight, bottomRight);
        Gizmos.DrawLine(bottomRight, bottomLeft);
    }
}