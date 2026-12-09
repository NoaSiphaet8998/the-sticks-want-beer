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

    [Header("Optional Auto-Start Hint On Scene Entry")]
    [Tooltip("If set, plays this dialogue ID automatically once the scene entrance finishes (e.g. 'bedroom_door_hint').")]
    public string autoStartDialogueIdOnEntry = "";

    [Header("Per-Scene NPCs & Dialogue Triggers")]
    public List<DialogueInteractableEntry> interactables = new List<DialogueInteractableEntry>();

    [Header("Click Settings")]
    public Camera uiCamera;
    public bool blockWhenPointerOverUI = false;
    public bool showGizmos = true;
    public bool logInteractableDebug = true;

    private readonly Vector3[] gizmoCorners = new Vector3[4];
    private bool autoStartTriggered = false;

    private void OnEnable()
    {
        if (player == null) { player = FindAnyObjectByType<Player>(); }
        if (sceneFlow == null) { sceneFlow = FindAnyObjectByType<PlayerSceneFlow>(); }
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
    }

    private void Update()
    {
        if (!autoStartTriggered && !string.IsNullOrEmpty(autoStartDialogueIdOnEntry))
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
                    if (logInteractableDebug)
                    {
                        Debug.Log($"[SceneDialogueInteractables] Clicked '{entry.label}' -> dialogue '{entry.dialogueId}'.");
                    }

                    entry.hasTriggered = true;

                    if (entry.walkToNpcBeforeTalking && sceneFlow != null)
                    {
                        Vector3 dest = entry.standLocation != null
                            ? entry.standLocation.position
                            : entry.standPosition;

                        sceneFlow.EnqueueDialogueWalk(dest, () =>
                        {
                            if (DialogueManager.Instance != null)
                            {
                                DialogueManager.Instance.StartDialogue(entry.dialogueId);
                            }
                        });
                    }
                    else if (DialogueManager.Instance != null)
                    {
                        DialogueManager.Instance.StartDialogue(entry.dialogueId);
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
                    if (logInteractableDebug)
                    {
                        Debug.Log($"[SceneDialogueInteractables] Played '{anim.animatorStateName}' on '{entry.label}'.");
                    }
                }
            }
        }
    }

    private void OnDrawGizmos()
    {
        if (!showGizmos || interactables == null) { return; }

        foreach (DialogueInteractableEntry entry in interactables)
        {
            if (entry == null) { continue; }

            if (entry.clickArea != null)
            {
                entry.clickArea.GetWorldCorners(gizmoCorners);
                Gizmos.color = new Color(0.25f, 0.75f, 1f, 0.9f);
                Gizmos.DrawLine(gizmoCorners[0], gizmoCorners[1]);
                Gizmos.DrawLine(gizmoCorners[1], gizmoCorners[2]);
                Gizmos.DrawLine(gizmoCorners[2], gizmoCorners[3]);
                Gizmos.DrawLine(gizmoCorners[3], gizmoCorners[0]);
            }

            if (entry.walkToNpcBeforeTalking)
            {
                Vector3 standPos = entry.standLocation != null ? entry.standLocation.position : entry.standPosition;
                Gizmos.color = new Color(1f, 0.85f, 0.2f, 0.95f);
                Gizmos.DrawWireSphere(standPos, 10f);
            }
        }
    }
}