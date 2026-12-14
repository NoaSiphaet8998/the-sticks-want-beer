using UnityEngine;
using UnityEngine.UI;

public class PlayerHearts : MonoBehaviour
{
    [SerializeField] private Sprite[] sprites;
    [SerializeField] private Image[] objects;
    public Player parent;
    private int hp;

    private void Start()
    {
        BindToPlayer();
        HeartUpdate();
    }

    private void Update()
    {
        if (parent == null || parent.gameObject == null || !parent.gameObject.scene.IsValid())
        {
            BindToPlayer(FindAnyObjectByType<Player>());
            HeartUpdate();
        }
    }

    private void OnDestroy()
    {
        if (parent != null)
        {
            parent.OnHealthChanged -= HandleHealthChanged;
        }
    }

    public void BindToPlayer(Player target = null)
    {
        Player resolved = target != null ? target : (parent != null ? parent : FindAnyObjectByType<Player>());
        if (resolved == null) { return; }

        if (parent != null && parent != resolved)
        {
            parent.OnHealthChanged -= HandleHealthChanged;
        }

        parent = resolved;
        if (parent.hpDis == null)
        {
            parent.hpDis = this;
        }

        parent.OnHealthChanged -= HandleHealthChanged;
        parent.OnHealthChanged += HandleHealthChanged;
    }

    private void HandleHealthChanged(int currentHp, int maxHp)
    {
        HeartUpdate();
    }

    public void HeartUpdate()
    {
        if (parent == null || parent.gameObject == null || !parent.gameObject.scene.IsValid())
        {
            BindToPlayer(FindAnyObjectByType<Player>());
        }
        if (parent == null || objects == null || sprites == null || sprites.Length < 3) { return; }

        hp = parent.hp;
        int full = hp / 2;
        int half = hp % 2;

        foreach (Image obj in objects)
        {
            if (obj == null) continue;
            if (full > 0) { obj.sprite = sprites[2]; full--; }
            else if (half > 0) { obj.sprite = sprites[1]; half--; }
            else { obj.sprite = sprites[0]; }
        }
    }
}