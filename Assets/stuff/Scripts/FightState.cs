using System.Collections;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;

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

    public bool IsTurnInProgress => turnInProgress;
    public bool IsWeaponSwapLocked => weaponSwapLocked;
    public bool IsHandlingVictoryExit => victoryAdvanceReady && !sceneEnding;

    private bool HasLivingEnemies => ene != null && ene.MobCount > 0 && !ene.AllDead;

    private void Start()
    {
        ResolveSceneReferences();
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
            if (player != null)
            {
                player.battleActive = false;
            }
            if (cntrls != null)
            {
                cntrls.SetActive(false);
            }
            victoryAdvanceReady = true;
            if (logFightDebug)
            {
                Debug.Log("[FightState] No living enemies in scene -> battle inactive, pickups & exit unlocked.");
            }
            return;
        }

        if (player != null)
        {
            player.battleActive = true;
        }

        if (sceneFlow != null && sceneFlow.battleOnlyScene)
        {
            if (cntrls != null) { cntrls.SetActive(false); }
            if (logFightDebug)
            {
                Debug.Log("[FightState] battleOnlyScene=true -> keeping cntrls hidden until entrance & battle walk complete.");
            }
        }
        else if (cntrls != null)
        {
            cntrls.SetActive(true);
            if (logFightDebug)
            {
                Debug.Log("[FightState] Start -> cntrls enabled.");
            }
        }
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
        if (cntrls != null) { cntrls.SetActive(true); }
        if (logFightDebug)
        {
            Debug.Log("[FightState] StartBattleAfterWalk -> battle ready, cntrls enabled.");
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

    private void Update()
    {
        if (!victoryAdvanceReady || sceneEnding) { return; }
        if (player != null && (player.isDead || player.battleActive)) { return; }

        if (Input.GetMouseButtonDown(0))
        {
            if (blockWhenOverUI && EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())
            {
                if (logFightDebug)
                {
                    Debug.Log("[FightState] Victory exit click blocked by EventSystem UI.");
                }
                return;
            }

            if (IsClickInAllowedRightRegion(Input.mousePosition))
            {
                if (logFightDebug)
                {
                    Debug.Log($"[FightState] Victory exit click accepted at {Input.mousePosition}. Starting exit sequence.");
                }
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

            if (targetDoor == null)
            {
                if (logFightDebug) { Debug.LogWarning("[FightState] Door mode active, but doorExitRect is NULL."); }
                return false;
            }
            if (!targetDoor.gameObject.activeInHierarchy)
            {
                if (logFightDebug) { Debug.LogWarning($"[FightState] doorExitRect '{targetDoor.name}' is inactive."); }
                return false;
            }

            Camera resolvedCam = PlayerSceneFlow.ResolveCanvasCamera(targetDoor, cam);
            bool hit = RectTransformUtility.RectangleContainsScreenPoint(targetDoor, screenPos, resolvedCam);
            if (!hit && logFightDebug)
            {
                Debug.Log($"[FightState] Door click missed '{targetDoor.name}' at screenPos={screenPos}, cam={(resolvedCam != null ? resolvedCam.name : "null (Overlay)")}, rectSize={targetDoor.rect.size}.");
            }
            return hit;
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
        sceneEnding = true;
        victoryAdvanceReady = false;
        if (player != null)
        {
            player.battleActive = false;
        }

        int targetIndex = nextSceneIndexOverride >= 0
            ? nextSceneIndexOverride
            : SceneManager.GetActiveScene().buildIndex + 1;

        if (targetIndex >= SceneManager.sceneCountInBuildSettings)
        {
            targetIndex = 0;
        }

        if (sceneFlow != null && player != null)
        {
            sceneFlow.QueueOrBeginExitToNextScene(targetIndex);
        }
        else
        {
            if (logFightDebug)
            {
                Debug.LogWarning("[FightState] No PlayerSceneFlow found; loading next scene directly.");
            }
            SceneManager.LoadScene(targetIndex);
        }
    }

    public void ExecutePlayerAction(PlayerActionType actionType, int targetId = 0)
    {
        if (!HasLivingEnemies || turnInProgress || sceneEnding || (player != null && player.isDead)) { return; }
        LockWeaponSwap($"PlayerAction({actionType})");
        if (logFightDebug)
        {
            Debug.Log($"[FightState] ExecutePlayerAction({actionType}, targetId={targetId}).");
        }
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
        if (cntrls != null)
        {
            cntrls.SetActive(false);
        }

        if (player != null)
        {
            yield return StartCoroutine(player.MoveLunge(playerMoveX, playerMoveY, moveDuration));
            yield return new WaitUntil(() => !player.isMoving);

            if (ene != null)
            {
                if (actionType == PlayerActionType.AOE)
                {
                    for (int idx = 0; idx < ene.MobCount; idx++)
                    {
                        ene.Hurt(idx, player.dmgAOE);
                    }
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

        if (betweenTurnsPause > 0f)
        {
            yield return new WaitForSeconds(betweenTurnsPause);
        }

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

        if (player != null && !player.isDead && !sceneEnding)
        {
            EnemyTurnOver();
        }
        turnInProgress = false;
    }

    private void HandleVictory()
    {
        if (logFightDebug)
        {
            Debug.Log("[FightState] HandleVictory -> battle won, pickups unlocked, waiting for exit click.");
        }
        if (cntrls != null)
        {
            cntrls.SetActive(false);
        }
        if (ene != null)
        {
            ene.HideEmptyHeartDisplays();
        }
        if (player != null)
        {
            player.battleActive = false;
            player.SetState(PlayerFlowState.Waiting);
        }
        if (sceneFlow != null)
        {
            sceneFlow.NotifyBattleEnded();
        }
        victoryAdvanceReady = true;
    }

    private void HandleDefeat()
    {
        if (sceneEnding) { return; }
        sceneEnding = true;

        if (cntrls != null)
        {
            cntrls.SetActive(false);
        }

        if (uiToDisableOnEnd != null)
        {
            foreach (GameObject uiObj in uiToDisableOnEnd)
            {
                if (uiObj != null)
                {
                    uiObj.SetActive(false);
                }
            }
        }

        if (player == null)
        {
            SceneManager.LoadScene(defeatSceneIndex);
        }
    }

    public void EnemyTurnOver()
    {
        if (cntrls != null && !sceneEnding && HasLivingEnemies && (player == null || !player.isDead))
        {
            cntrls.SetActive(true);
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
        if (cntrls != null) { cntrls.SetActive(false); }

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

        if (player != null && !player.isDead && !sceneEnding)
        {
            EnemyTurnOver();
        }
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
    }

    public void CompleteBattleVictory()
    {
        if (sceneEnding) { return; }
        HandleVictory();
    }

    public void TriggerImmediateSceneExit()
    {
        if (sceneEnding) { return; }
        BeginVictoryExitSequence();
    }

    public void StartBattleImmediate(bool playerStartsFirst)
    {
        ResolveSceneReferences();
        if (sceneEnding || (player != null && player.isDead)) { return; }

        victoryAdvanceReady = false;
        weaponSwapLocked = false;
        turnInProgress = false;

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

        if (cntrls == null && logFightDebug)
        {
            Debug.LogWarning("[FightState] StartBattleImmediate: cntrls is NULL.");
        }

        if (playerStartsFirst)
        {
            SetControlsChildrenActive(true);
        }
        else
        {
            SetControlsChildrenActive(false);
            StartAngeredEnemyTurn();
        }
    }

    public void SetControlsChildrenActive(bool active)
    {
        if (cntrls == null) { return; }
        if (!cntrls.activeSelf) { cntrls.SetActive(true); }

        Transform root = cntrls.transform;
        for (int i = 0; i < root.childCount; i++)
        {
            Transform child = root.GetChild(i);
            if (child != null)
            {
                child.gameObject.SetActive(active);
            }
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

        bottomLeft.z = 0f;
        topLeft.z = 0f;
        topRight.z = 0f;
        bottomRight.z = 0f;

        Color zoneColor = victoryAdvanceReady ? new Color(0.2f, 1f, 0.4f, 0.85f) : new Color(0f, 0.85f, 1f, 0.65f);
        Gizmos.color = zoneColor;

        Gizmos.DrawLine(bottomLeft, topLeft);
        Gizmos.DrawLine(topLeft, topRight);
        Gizmos.DrawLine(topRight, bottomRight);
        Gizmos.DrawLine(bottomRight, bottomLeft);

        Vector3 center = (bottomLeft + topRight) * 0.5f;
        Vector3 size = new Vector3(Mathf.Abs(topRight.x - bottomLeft.x), Mathf.Abs(topRight.y - bottomLeft.y), 0.01f);
        Gizmos.color = new Color(zoneColor.r, zoneColor.g, zoneColor.b, 0.15f);
        Gizmos.DrawCube(center, size);
    }
}