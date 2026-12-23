using UnityEngine;
using UnityEngine.InputSystem;
using System.Threading;
using System;
using System.Reflection;
using YooAsset;

public class GameStart : MonoBehaviour
{
    public bool Debug;
    public CodeRuntime Runtime;
    public EPlayMode playMode;
    public string resUrl;
    public string fallBackResUrl;

    public static GameStart Inst { get; private set; }

    float gestureStart = -1f;
    bool gestureHandled;

    void Update()
    {
        if (!Debug || Application.isEditor) return;
        if (!DebugGestureTriggered() && Keyboard.current?.f8Key.wasPressedThisFrame != true) return;
        var console = IngameDebugConsole.DebugLogManager.Instance;
        if (!console || !console.isActiveAndEnabled) return;
        if (console.IsLogWindowVisible) console.HideLogWindow();
        else console.ShowLogWindow();
    }

    bool DebugGestureTriggered()
    {
        var pad = Gamepad.current;
        bool held = pad != null && pad.leftStickButton.isPressed && pad.rightStickButton.isPressed;
        var screen = Touchscreen.current;
        if (!held && screen != null)
        {
            int fingers = 0;
            foreach (var touch in screen.touches)
                if (touch.press.isPressed && ++fingers == 3)
                {
                    held = true;
                    break;
                }
        }

        if (!held)
        {
            gestureStart = -1f;
            gestureHandled = false;
            return false;
        }

        if (gestureStart < 0f) gestureStart = Time.realtimeSinceStartup;
        if (gestureHandled || Time.realtimeSinceStartup - gestureStart < 0.6f) return false;
        gestureHandled = true;
        return true;
    }

    void OnApplicationFocus(bool focused)
    {
        gestureStart = -1f;
        gestureHandled = false;
    }

    // Start is called before the first frame update
    void Start()
    {
        Inst = this;

        DontDestroyOnLoad(this.gameObject);

        GameObject.FindAnyObjectByType<IngameDebugConsole.DebugLogManager>()?.gameObject.SetActive(Debug && !Application.isEditor);

        new Loading().Enter();
    }
}
