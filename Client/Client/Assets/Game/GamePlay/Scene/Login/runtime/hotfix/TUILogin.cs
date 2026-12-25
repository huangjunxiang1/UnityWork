using System;
using System.ComponentModel;

using System.Reflection;
using UnityEngine;
using UnityEngine.UIElements;
using static TUIStyle;

[UIConfig(0, HideIfOpenOtherUI = false)]
internal sealed class TUILogin : TUI
{
    Type[] _scenes;
    Button[] _choices;
    Button _enter;
    Label _description;
    int _selected;
    static readonly Color Panel = new Color32(7, 19, 35, 213);
    static readonly Color Primary = new Color32(109, 229, 249, 255);
    static readonly Color Heading = new Color32(245, 249, 255, 255);
    static readonly Color Secondary = new Color32(186, 205, 239, 255);
    static readonly Color Line = new Color32(137, 171, 240, 80);
    static readonly Color Selected = new Color32(12, 49, 68, 255);
    static readonly Color Surface = new Color32(4, 13, 28, 210);

    protected override void Binding()
    {
        Apply(ui);
        ui.Add(new LoginBackdrop());
        _scenes = LoginOptions.Scenes;
        bool multiple = _scenes.Length > 1;
        const int width = 552;
        int height = multiple ? 634 : 578;
        var frame = Block(ui, 0, 0, width, height, Color.clear);
        frame.pickingMode = PickingMode.Position;
        void Layout()
        {
            if (ui.contentRect.width <= 0 || ui.contentRect.height <= 0) return;
            var safe = Screen.safeArea;
            float sx = ui.contentRect.width / Screen.width, sy = ui.contentRect.height / Screen.height;
            safe = new Rect(safe.x*sx, safe.y*sy, safe.width*sx, safe.height*sy);
            float scale = Mathf.Min(safe.height / 750f, safe.width / (width + 40f));
            bool wide = safe.width > safe.height * 1.37f;
            if (wide) scale = Mathf.Min(scale, safe.width * .46f / width);
            float center = wide ? safe.x + safe.width * .75f : safe.center.x;
            frame.style.left = center - width / 2;
            frame.style.top = ui.contentRect.height - safe.center.y - height / 2;
            frame.style.scale = new Scale(new Vector3(scale, scale, 1));
        }
        Layout();
        ui.RegisterCallback<GeometryChangedEvent>(_ => Layout());
        BindAudio(frame);
        var panel = Block(frame, 0, 0, width, height, Panel);
        Outline(panel, Line);
        Block(frame, 0, 0, 80, 3, Primary);
        Block(frame, 0, 0, 3, 20, Primary);
        for (int i = 0; i < 5; i++)
            Block(frame, 86+i*7, 0, 4, 3, Color.Lerp(Primary, Line, i*.23f));
        Block(frame, width-80, height-3, 80, 3, Primary);
        Block(frame, width-3, height-20, 3, 20, Primary);
        Text(frame, "O R B I T   /   0 1", 40, 22, 210, 19, 12, Primary);
        Text(frame, "游戏登录", 38, 43, 260, 48, 36, Heading).style.unityFontStyleAndWeight = FontStyle.Bold;
        var sound = MakeButton(frame, SoundLabel, 338, 26, 100, 32, ToggleSound, Surface, Primary);
        sound.clicked += () => sound.text = SoundLabel;
        MakeButton(frame, "退出", 446, 26, 66, 32, AtlasNavigation.Back, Surface, Secondary);
        Block(frame, 40, 101, 472, 1, Line);
        Text(frame, "选择玩法", 40, 111, 200, 24, 15, Secondary);
        _choices = new Button[_scenes.Length];
        var list = new ScrollView(ScrollViewMode.Vertical)
        {
            horizontalScrollerVisibility = ScrollerVisibility.Hidden,
            verticalScrollerVisibility = ScrollerVisibility.Auto
        };
        Place(list, 40, 142, 472, multiple ? 112 : 52);
        frame.Add(list);
        list.contentContainer.style.height = ((_scenes.Length + 1) / 2) * 60 - (_scenes.Length > 0 ? 8 : 0);
        for (int i = 0; i < _scenes.Length; i++)
        {
            int index = i;
            int step = !multiple ? 484 : _scenes.Length > 4 ? 228 : 242;
            var choice = MakeButton(list.contentContainer, LoginOptions.Title(_scenes[i]),
                i % 2 * step, i / 2 * 60, step - 12, 52, () => Select(index), Surface, Heading);
            _choices[i] = choice;
            choice.RegisterCallback<PointerLeaveEvent>(_ => Paint(index));
        }
        _description = Text(frame, "暂无可进入的玩法", 40, multiple ? 260 : 202, 472, 58, 16, Secondary);
        _description.style.whiteSpace = WhiteSpace.Normal;
        int y = multiple ? 322 : 264;
        Text(frame, "账号（选填）", 40, y, 115, 42, 16, Heading);
        Text(frame, "密码（选填）", 40, y + 52, 115, 42, 16, Heading);
        Input(frame, 161, y, SettingL.Account, false, value => SettingL.Account = value);
        Input(frame, 161, y + 52, SettingL.Password, true, value => SettingL.Password = value);
        _enter = MakeButton(frame, "进入游戏", 40, y + 112, 472, 54, Enter, Primary, Surface);
        _enter.style.fontSize = 20;
        _enter.style.unityFontStyleAndWeight = FontStyle.Bold;
        Text(_enter, "››", 411, 0, 42, 50, 25, Surface, TextAnchor.MiddleCenter);
        _enter.SetEnabled(_choices.Length > 0);
        Block(frame, 40, height - 92, 472, 1, Line);
        Version(frame, height, 40, "客户端", Application.version);
        Version(frame, height, 201, "资源", AssetPackages.GetVersion(ResourcePackageName.Res));
        Version(frame, height, 362, "配置", AssetPackages.GetVersion(ResourcePackageName.Raw));
        if (_choices.Length == 0) return;
        Select(LoginOptions.Selected);
        list.schedule.Execute(() => list.ScrollTo(_choices[_selected]));
    }

    const string AudioKey = "Login.Muted";
    AudioSource music, effects;
    AudioClip clickClip;
    bool muted;
    float nextHover;
    string SoundLabel => muted ? "声音 · 关" : "声音 · 开";

    void BindAudio(VisualElement frame)
    {
        muted = PlayerPrefs.GetInt(AudioKey) != 0;
        var host = new GameObject("Login audio");
#if UNITY_2022_2_OR_NEWER
        if (!UnityEngine.Object.FindAnyObjectByType<AudioListener>())
#else
        if (!UnityEngine.Object.FindObjectOfType<AudioListener>())
#endif
            host.AddComponent<AudioListener>();
        music = host.AddComponent<AudioSource>();
        effects = host.AddComponent<AudioSource>();
        music.loop = true;
        music.volume = 0;
        music.mute = effects.mute = muted;
        var loader = Game.Loader;
        var track = loader.Load<AudioClip>("Module_Login_LoginOrbit");
        music.clip = track;
        clickClip = loader.Load<AudioClip>("Module_Login_LoginClick");
        if (music.clip) music.Play();
        float start = Time.unscaledTime;
        frame.schedule.Execute(() =>
        {
            if (music) music.volume = .29f * Mathf.Clamp01((Time.unscaledTime-start)/1.5f);
        }).Every(40).Until(() => !music || music.volume >= .29f);
        frame.RegisterCallback<DetachFromPanelEvent>(_ =>
        {
            if (host) UnityEngine.Object.Destroy(host);
            loader.Release(track);
            loader.Release(clickClip);
        });
    }

    void ToggleSound()
    {
        muted = !muted;
        music.mute = effects.mute = muted;
        PlayerPrefs.SetInt(AudioKey, muted ? 1 : 0);
        if (!muted) Cue(1, .52f);
    }

    void Cue(float pitch, float volume)
    {
        if (muted || !effects || !clickClip) return;
        effects.pitch = pitch;
        effects.PlayOneShot(clickClip, volume);
    }

    static void Round(VisualElement item, int radius)
    {
        var s = item.style;
        s.borderTopLeftRadius = s.borderTopRightRadius = s.borderBottomLeftRadius = s.borderBottomRightRadius = radius;
    }

    static void Outline(VisualElement item, Color color)
    {
        var s = item.style;
        s.borderLeftWidth = s.borderRightWidth = s.borderTopWidth = s.borderBottomWidth = 1;
        s.borderLeftColor = s.borderRightColor = s.borderTopColor = s.borderBottomColor = color;
    }

    Button MakeButton(VisualElement parent, string text, int x, int y, int w, int h, Action click, Color bg, Color ink)
    {
        var button = new Button(() => { Cue(h >= 54 ? .78f : 1f, .52f); click(); }) { text = text };
        Place(button, x, y, w, h);
        var s = button.style;
        s.backgroundImage = StyleKeyword.None;
        s.backgroundColor = bg;
        s.color = ink;
        s.fontSize = h < 40 ? 15 : 18;
        Round(button, 3);
        Outline(button, bg == Primary ? Primary : Line);
        button.RegisterCallback<PointerEnterEvent>(e =>
        {
            if (e.pointerType == UnityEngine.UIElements.PointerType.mouse && Time.unscaledTime > nextHover)
            {
                Cue(1.32f, .12f);
                nextHover = Time.unscaledTime + .14f;
            }
            s.backgroundColor = bg == Primary ? Color.Lerp(bg, Color.white, .35f) : Selected;
        });
        button.RegisterCallback<PointerDownEvent>(_ => s.opacity = .7f, TrickleDown.TrickleDown);
        button.RegisterCallback<PointerCaptureOutEvent>(_ => s.opacity = 1);
        button.RegisterCallback<PointerLeaveEvent>(_ => s.backgroundColor = bg);
        parent.Add(button);
        return button;
    }

    static void Version(VisualElement frame, int height, int x, string name, string value)
    {
        Text(frame, name, x, height - 76, 150, 22, 14, Secondary, TextAnchor.MiddleCenter);
        Text(frame, string.IsNullOrWhiteSpace(value) ? "—" : value, x, height - 53, 150, 25, 15, Heading, TextAnchor.MiddleCenter);
    }

    static void Input(VisualElement parent, int x, int y, string value, bool password, Action<string> changed)
    {
        var field = new TextField { isPasswordField = password, value = value };
        Apply(field);
        Place(field, x, y, 351, 42);
        Round(field, 3);
        Outline(field, Line);
        field.style.color = Heading;
        field.style.fontSize = 18;
        field.style.backgroundColor = Surface;
        var editor = field.Q("unity-text-input") ?? field.Q(className: TextField.inputUssClassName);
        if (editor != null)
        {
            editor.style.backgroundImage = StyleKeyword.None;
            editor.style.backgroundColor = Color.clear;
            editor.style.borderTopWidth = editor.style.borderLeftWidth = editor.style.borderBottomWidth = editor.style.borderRightWidth = 0;
            editor.style.color = Heading;
            foreach (var text in editor.Query<TextElement>().ToList()) text.style.color = Heading;
            editor.style.paddingLeft = 12;
        }
        field.RegisterCallback<FocusInEvent>(_ => Outline(field, Primary));
        field.RegisterCallback<FocusOutEvent>(_ => Outline(field, Line));
        field.RegisterValueChangedCallback(e => changed(e.newValue));
        parent.Add(field);
    }

    void Paint(int i)
    {
        var choice = _choices[i];
        choice.style.backgroundColor = i == _selected ? Selected : Surface;
        choice.style.color = i == _selected ? (Color)new Color32(161, 240, 255, 255) : Heading;
        Outline(choice, i == _selected ? new Color32(123, 215, 255, 255) : Line);
    }

    void Select(int index)
    {
        _selected = index;
        for (int i = 0; i < _choices.Length; i++) Paint(i);
        _description.text = _scenes[index].GetCustomAttribute<DescriptionAttribute>()?.Description ?? "";
        LoginOptions.Selected = index;
    }

    async void Enter()
    {
        if (Disposed || Game.IsChangingScene || !_enter.enabledSelf) return;
        _enter.SetEnabled(false);
        try
        {
            await LoginOptions.Enter(_selected);
        }
        finally { if (!Disposed) _enter.SetEnabled(true); }
    }
}
