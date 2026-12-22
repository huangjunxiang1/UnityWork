using System.ComponentModel;
using System.Linq;
using System.Reflection;
using Event;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

class LoginScene : Scene
{
    public override async STask OnEnterAsync()
    {
        Game.Data.Clear();
        var login = await Game.UI.OpenAsync<TUILogin>();
        if (login == null || login.Disposed || login.uiStates != UIStatus.Success)
            throw new System.InvalidOperationException("Login UI did not finish opening.");
    }
}

static class AtlasNavigation
{
    static InputActionAsset input;
    static InputAction backAction;

    [Event]
    static async STask EnterLogin(EC_GameStart _)
    {
        await Game.InScene<LoginScene>();
        if (input != null || Game.World == null) return;
        input = Game.Loader.Load<InputActionAsset>(AssetAddresses.Res.Module.FGUI_ESCInput);
        backAction = input.FindAction("esc/onEsc", true);
        backAction.Enable();
        backAction.performed += OnBack;
        Game.UI.TGUIRoot.RegisterCallback<NavigationCancelEvent>(Cancel,TrickleDown.TrickleDown);
    }

    static int _lastBackFrame = -1;

    static void Cancel(NavigationCancelEvent e)
    {
        e.StopPropagation();
        Back();
    }

    static void OnBack(InputAction.CallbackContext context) => Back();

    [Event]
    static void AddBackButton(EC_SceneEntered _)
    {
        if (Game.Scene is not LoginScene) Game.UI.Open<TUIBack>();
    }

    internal static void Back()
    {
        if (_lastBackFrame == Time.frameCount || Game.IsChangingScene || Game.Scene == null) return;
        _lastBackFrame = Time.frameCount;
        if (Box.TryCloseTop()) return;
        if (Game.Scene is LoginScene)
        {
            Box.Op_YesOrNo("退出游戏".ToLanx(), "是否退出游戏?".ToLanx(),
                "确定".ToLanx(), "取消".ToLanx(), () => Application.Quit());
            return;
        }
        Game.InScene<LoginScene>().Forget();
    }

    [Event]
    static void OnQuit(EC_GameQuit _)
    {
        if (input == null) return;
        if (Game.UI != null && !Game.UI.Disposed)
            Game.UI.TGUIRoot.UnregisterCallback<NavigationCancelEvent>(Cancel,TrickleDown.TrickleDown);
        backAction.performed -= OnBack;
        backAction.Disable();
        backAction = null;
        Game.Loader.Release(input);
        input = null;
    }
}

static class LoginOptions
{
    const string Key = "Module.LastScene";
    public static readonly System.Type[] Scenes = typeof(LoginScene).Assembly.GetTypes()
        .Where(t => t.IsClass && !t.IsAbstract && t.IsSubclassOf(typeof(Scene)) && t != typeof(LoginScene))
        .OrderBy(t => t.Name, System.StringComparer.Ordinal).ToArray();

    public static string Title(System.Type scene) => scene.GetCustomAttribute<DisplayNameAttribute>()?.DisplayName ?? scene.Name;
    public static int Selected
    {
        get
        {
            var saved = PlayerPrefs.GetString(Key, PlayerPrefs.GetString("Gameplay.LastScene"));
            int index = System.Array.FindIndex(Scenes, t => t.FullName == saved);
            return Scenes.Length == 0 ? -1 : Mathf.Clamp(index >= 0 ? index : PlayerPrefs.GetInt("_sceneTypes"), 0, Scenes.Length - 1);
        }
        set
        {
            if (value >= 0 && value < Scenes.Length) PlayerPrefs.SetString(Key, Scenes[value].FullName);
        }
    }

    public static async STask Enter(int index)
    {
        if (Game.IsChangingScene || index < 0 || index >= Scenes.Length) return;
        Selected = index;
        var method = typeof(Game).GetMethod(nameof(Game.InScene), BindingFlags.Public | BindingFlags.Static);
        await (STask)method.MakeGenericMethod(Scenes[index]).Invoke(null, new object[] { System.Array.Empty<object>() });
    }
}

[UIConfig(0)]
partial class FUILogin
{
    protected override void OnEnter()
    {
        _acc.text = SettingL.Account;
        _pw.GetTextField().asTextInput.displayAsPassword = true;
        _pw.text = SettingL.Password;
        _scenes.items = LoginOptions.Scenes.Select(LoginOptions.Title).ToArray();
        _scenes.selectedIndex = LoginOptions.Selected;
        _btnLogin.enabled = LoginOptions.Scenes.Length > 0;
        _btnLogin.onClick.Add(Enter);
    }

    void Enter()
    {
        SettingL.Account = _acc.text;
        SettingL.Password = _pw.text;
        LoginOptions.Enter(_scenes.selectedIndex).Forget();
    }

    protected override void OnExit() => _btnLogin.onClick.Remove(Enter);
}

[UIConfig(0)]
partial class UUILogin
{
    protected override void OnEnter()
    {
        _acInputField.text = SettingL.Account;
        _pwInputField.contentType = UnityEngine.UI.InputField.ContentType.Password;
        _pwInputField.text = SettingL.Password;
        _UITypeDropdown.gameObject.SetActive(false);
        _sceneIDText.gameObject.SetActive(false);
        _GameTypeDropdown.ClearOptions();
        _GameTypeDropdown.AddOptions(LoginOptions.Scenes.Select(LoginOptions.Title).ToList());
        _GameTypeDropdown.value = LoginOptions.Selected;
        _loginButton.interactable = LoginOptions.Scenes.Length > 0;
        _loginButton.onClick.AddListener(Enter);
    }

    void Enter()
    {
        SettingL.Account = _acInputField.text;
        SettingL.Password = _pwInputField.text;
        LoginOptions.Enter(_GameTypeDropdown.value).Forget();
    }

    protected override void OnExit() => _loginButton.onClick.RemoveListener(Enter);
}
