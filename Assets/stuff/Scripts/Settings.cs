using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;

public class Settings : MonoBehaviour
{
    public static Settings Instance { get; private set; }
    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        // Display 0 is always active
        for (int i = 1; i < Display.displays.Length; i++)
            Display.displays[i].Activate();

        Instance = this;
        DontDestroyOnLoad(gameObject);
    }
}