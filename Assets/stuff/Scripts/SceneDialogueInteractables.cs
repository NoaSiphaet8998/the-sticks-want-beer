using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

public class SceneDialogueInteractables : MonoBehaviour
{
    [Serializable]
    public class NpcEventAnimation
    {
        [Tooltip("Matches eventKey in DialogueList.json (e.g. 'anim:bart_point').")]
        public string eventKey = "";
        [Tooltip("Animator state name to play when eventKey fires.")]
        public string animatorStateName = "";
    }

    [Serializable]
    public class DialogueInteractableEntry
    {
        public string label = "Bart";
        [Tooltip("Conversation ID in DialogueList.json.")]
        public string dialogueId = "bart_intro";

        [Header("Click Detection")]
        public RectTransform clickArea;
        public GameObject targetObject;

        [Header("Player Walk Destination")]
        [Tooltip("If true, player walks to standLocation/standPosition before dialogue starts.")]
        public bool walkToNpcBeforeTalking = true;
        [Tooltip("Exact spot where the player stands when talking to this NPC.")]
        public Transform standLocation;
        [Tooltip("Fallback world position used if standLocation is left null.")]
        public Vector3 standPosition;

        [Header("Stationary NPC Animations (Optional)")]
        public Animator npcAnimator;
        public List<NpcEventAnimation> eventAnimations = new List<NpcEventAnimation>();

        [Header("Optional Once-Only Flag")]
        public bool triggerOnlyOnce = false;
        [HideInInspector] public bool hasTriggered = false;
    }

    [Header("Scene References")]
    public Player player;
    public PlayerSceneFlow sceneFlow;

    [Header("Bandit Gate (Optional)")]
    [Tooltip("If true, interactables stay locked until the bandits are defeated in combat (NOT when bribed).")]
    public bool requireBanditFightVictory = false;

    [Header("Optional Auto-Start Hint On Scene Entry")]
    [Tooltip("If set, plays this dialogue ID automatically once the scene entrance finishes (e.g. 'bedroom_door_hint').")]
    public string autoStartDialogueIdOnEntry = "";

    [Header("Per-Scene NPCs & Dialogue Triggers")]
    public List<DialogueInteractableEntry> interactables = new List<DialogueInteractableEntry>();

    [Header("Click & Position Settings")]
    public Camera uiCamera;
    public bool blockWhenPointerOverUI = false;
    [Tooltip("If player is already within this distance of standLocation, start dialogue immediately without walking.")]
    public float samePositionThreshold = 0.05f;
    public bool showGizmos = true;
    public bool logInteractableDebug = true;

    private readonly Vector3[] gizmoCorners = new Vector3[4];
    private bool autoStartTriggered = false;
    private BanditEncounterController banditEncounter;

    public bool BanditsDefeatedByFight { get; private set; }
    public bool BanditsBribedAway { get; private set; }

    public void NotifyBanditsDefeatedByFight()
    {
        BanditsDefeatedByFight = true;
        SceneItemPickups pickups = FindAnyObjectByType<SceneItemPickups>();
        if (pickups != null) { pickups.ApplyAllVisualStates(); }
    }

    public void NotifyBanditsBribedAway()
    {
        BanditsBribedAway = true;
        BanditsDefeatedByFight = false;
        SceneItemPickups pickups = FindAnyObjectByType<SceneItemPickups>();
        if (pickups != null) { pickups.ApplyAllVisualStates(); }
    }

    public bool IsBanditGateBlocking()
    {
        if (banditEncounter == null) { banditEncounter = FindAnyObjectByType<BanditEncounterController>(); }
        if (banditEncounter != null && banditEncounter.IsWaitingForHandover) { return true; }
        if (BanditsBribedAway) { return true; }
        if (requireBanditFightVictory && !BanditsDefeatedByFight) { return true; }
        return false;
    }

    private void OnEnable()
    {
        if (player == null) { player = FindAnyObjectByType<Player>(); }
        if (sceneFlow == null) { sceneFlow = FindAnyObjectByType<PlayerSceneFlow>(); }
        if (banditEncounter == null) { banditEncounter = FindAnyObjectByType<BanditEncounterController>(); }
        if (DialogueManager.Instance != null)
        {
            DialogueManager.Instance.OnDialogueEvent += HandleDialogueEvent;
        }
    }

    private void OnDisable()
    {
        if (DialogueManager.Instance != null)
        {
            DialogueManager.Instance.OnDialogueEvent -= HandleDialogueEvent;
        }
    }

    private void Start()
    {
        if (player == null) { player = FindAnyObjectByType<Player>(); }
        if (sceneFlow == null) { sceneFlow = FindAnyObjectByType<PlayerSceneFlow>(); }
        if (banditEncounter == null) { banditEncounter = FindAnyObjectByType<BanditEncounterController>(); }
    }

    private void Update()
    {
        if (IsBanditGateBlocking()) { return; }

        bool entranceDone = sceneFlow == null || sceneFlow.EntranceComplete;
        if (!autoStartTriggered && entranceDone && !string.IsNullOrEmpty(autoStartDialogueIdOnEntry))
        {
            if (player != null && player.CanInteractWithWorld && DialogueManager.Instance != null)
            {
                autoStartTriggered = true;
                DialogueManager.Instance.StartDialogue(autoStartDialogueIdOnEntry);
                return;
            }
        }

        if (interactables == null || interactables.Count == 0) { return; }
        if (DialogueManager.Instance != null && DialogueManager.Instance.IsDialogueActive) { return; }
        if (player == null || !player.CanInteractWithWorld) { return; }
        if (MemoryBookUI.IsBlockingWorldClick()) { return; }

        if (Input.GetMouseButtonDown(0))
        {
            if (blockWhenPointerOverUI && EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())
            {
                return;
            }

            for (int i = 0; i < interactables.Count; i++)
            {
                DialogueInteractableEntry entry = interactables[i];
                if (entry == null || entry.clickArea == null) { continue; }
                if (entry.triggerOnlyOnce && entry.hasTriggered) { continue; }
                if (entry.targetObject != null && !entry.targetObject.activeInHierarchy) { continue; }

                Camera cam = PlayerSceneFlow.ResolveCanvasCamera(entry.clickArea, uiCamera);
                if (RectTransformUtility.RectangleContainsScreenPoint(entry.clickArea, Input.mousePosition, cam))
                {
                    entry.hasTriggered = true;

                    Vector3 dest = entry.standLocation != null
                        ? entry.standLocation.position
                        : entry.standPosition;

                    bool alreadyAtSpot = (player.transform.position - dest).sqrMagnitude <= (samePositionThreshold * samePositionThreshold);

                    if (entry.walkToNpcBeforeTalking && !alreadyAtSpot && sceneFlow != null)
                    {
                        sceneFlow.EnqueueDialogueWalk(dest, () =>
                        {
                            player.ResetToStandingVisuals();
                            if (DialogueManager.Instance != null)
                            {
                                DialogueManager.Instance.StartDialogue(entry.dialogueId);
                            }
                        });
                    }
                    else
                    {
                        player.ResetToStandingVisuals();
                        if (DialogueManager.Instance != null)
                        {
                            DialogueManager.Instance.StartDialogue(entry.dialogueId);
                        }
                    }
                    break;
                }
            }
        }
    }

    private void HandleDialogueEvent(string eventKey)
    {
        if (interactables == null || string.IsNullOrEmpty(eventKey)) { return; }

        foreach (DialogueInteractableEntry entry in interactables)
        {
            if (entry == null || entry.npcAnimator == null || entry.eventAnimations == null) { continue; }

            foreach (NpcEventAnimation anim in entry.eventAnimations)
            {
                if (anim != null &&
                    string.Equals(anim.eventKey, eventKey, StringComparison.OrdinalIgnoreCase) &&
                    !string.IsNullOrEmpty(anim.animatorStateName))
                {
                    entry.npcAnimator.enabled = true;
                    entry.npcAnimator.Play(anim.animatorStateName, 0, 0f);
                }
            }
        }
    }

    private void OnDrawGizmos()
    {
        if (!showGizmos || interactables == null) { return; }

        foreach (DialogueInteractableEntry entry in interactables)
        {
            if (entry == null || entry.clickArea == null) { continue; }

            entry.clickArea.GetWorldCorners(gizmoCorners);
            Gizmos.color = new Color(0.25f, 0.75f, 1f, 0.9f);
            Gizmos.DrawLine(gizmoCorners[0], gizmoCorners[1]);
            Gizmos.DrawLine(gizmoCorners[1], gizmoCorners[2]);
            Gizmos.DrawLine(gizmoCorners[2], gizmoCorners[3]);
            Gizmos.DrawLine(gizmoCorners[3], gizmoCorners[0]);
        }
    }
}