using UnityEngine;
using UnityEngine.UI;

public class HeartDisplay : MonoBehaviour
{
    [SerializeField] private Sprite[] sprites;
    [SerializeField] private Image[] objects;
    public Enemies parent;

    public void HeartUpdate(int hp)
    {

        if (objects == null || sprites == null) { return; }
        int full = hp / 2;
        int half = hp % 2;
        foreach (Image obj in objects)
        {
            if (obj == null) continue;
            if (full > 0) { obj.sprite = sprites[2]; full--; }
            else if (half > 0) { obj.sprite = sprites[1]; half--; }
            else { obj.sprite = sprites[0];}
        }
    }
}
