using UnityEngine.UIElements;
using Newtonsoft.Json;
using System;
using UnityEngine;
using UnityEngine.Networking;
using YooAsset;

public class Loading
{
    GameObject host;
    PanelSettings panel;
    Font font;
    VisualElement fill;
    Label title;
    Label status;
    Button quit;

    void CreateView()
    {
        panel = ScriptableObject.CreateInstance<PanelSettings>();
        panel.themeStyleSheet = Resources.Load<ThemeStyleSheet>("GameTGUITheme");
        panel.scaleMode = PanelScaleMode.ScaleWithScreenSize;
        panel.referenceResolution = new Vector2Int(1334, 750);
        panel.screenMatchMode = PanelScreenMatchMode.Expand;
        host = new GameObject("TUIStartup");
        host.SetActive(false);
        host.transform.SetParent(GameStart.Inst.transform, false);
        var document = host.AddComponent<UIDocument>();
        document.panelSettings = panel;
        host.SetActive(true);

        var root = document.rootVisualElement;
        root.style.flexGrow = 1;
        root.style.backgroundColor = (Color)new Color32(12, 36, 40, 255);
        root.style.alignItems = Align.Center;
        root.style.justifyContent = Justify.Center;
        font = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei", "PingFang SC", "Noto Sans CJK SC", "Droid Sans Fallback", "Arial" }, 32);
        if (font) root.style.unityFontDefinition = FontDefinition.FromFont(font);
#if UNITY_6000_0_OR_NEWER
        root.style.unityTextGenerator = TextGeneratorType.Standard;
#endif
        Color gold = new Color32(239, 191, 122, 255);
        title = new Label("正在启动");
        title.style.color = gold;
        title.style.fontSize = 46;
        root.Add(title);
        var track = new VisualElement();
        track.style.width = 480;
        track.style.height = 5;
        track.style.marginTop = 32;
        track.style.backgroundColor = (Color)new Color32(48, 81, 80, 255);
        root.Add(track);
        fill = new VisualElement();
        fill.style.height = Length.Percent(100);
        fill.style.backgroundColor = gold;
        track.Add(fill);
        status = new Label();
        status.style.marginTop = 16;
        status.style.width = Length.Percent(85);
        status.style.whiteSpace = WhiteSpace.Normal;
        status.style.unityTextAlign = TextAnchor.MiddleCenter;
        status.style.fontSize = 20;
        status.style.color = (Color)new Color32(249, 235, 203, 255);
        root.Add(status);
        quit = new Button(() => Application.Quit()) { text = "退出" };
        quit.style.display = DisplayStyle.None;
        quit.style.marginTop = 24;
        quit.style.width = 160;
        quit.style.height = 48;
        quit.style.fontSize = 20;
        quit.style.backgroundColor = gold;
        quit.style.color = Color.black;
        root.Add(quit);
        ReportProgress("正在准备资源…", 0);
    }

    public async void Enter()
    {
        CreateView();
        try
        {
            await Initialize();
        }
        catch (Exception error)
        {
            Debug.LogException(error);
            ShowError(error.Message);
        }
    }

    async STask Initialize()
    {
        var start = GameStart.Inst;
#if UNITY_STANDALONE && !UNITY_EDITOR
        const string modePrefix = "--game-mode=";
        foreach (var arg in Environment.GetCommandLineArgs())
        {
            if (arg.StartsWith(modePrefix, StringComparison.Ordinal))
            {
                var name = arg.Substring(modePrefix.Length);
                if (!Enum.TryParse<GameMode>(name, true, out var mode) ||
                    !string.Equals(mode.ToString(), name, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"启动器环境无效：{name}");
                start.Mode = mode;
            }
        }
#endif
        if (!Enum.IsDefined(typeof(GameMode), start.Mode))
            throw new InvalidOperationException("游戏启动时必须指定一个环境。");
        System.Collections.Generic.Dictionary<string, string> versions = null;
        HotFixLauncher.PrepareMetadata(GameStart.Inst.Runtime);
        if (start.playMode == EPlayMode.HostPlayMode || start.playMode == EPlayMode.WebPlayMode)
        {
            var primary = GameStart.Inst.resUrl;
            var fallback = GameStart.Inst.fallBackResUrl;
            var origin = "origin/" + start.Mode.ToString().ToLowerInvariant();
            Uri Bootstrap(string root) => new Uri($"{root.TrimEnd('/')}/{origin}/bootstrap.json");
            var config = Bootstrap(primary);

            BootstrapConfig main = null;
            string reason = "无法读取 bootstrap.json";
            var urls = string.IsNullOrWhiteSpace(fallback) || primary == fallback
                ? new[] { config } : new[] { config, Bootstrap(fallback) };
            foreach (var url in urls)
            {
                using var www = UnityWebRequest.Get(url.AbsoluteUri);
                www.timeout = 15;
                await www.SendWebRequest().AsTask();
                if (!string.IsNullOrEmpty(www.error))
                {
                    reason = www.error;
                    continue;
                }
                try { main = JsonConvert.DeserializeObject<BootstrapConfig>(www.downloadHandler.text); }
                catch (JsonException e) { reason = e.Message; }
                if (main != null) break;
            }
            if (main == null)
            {
                this.ShowError(reason);
                return;
            }
            versions = main.versions;
            if (!Application.isEditor && start.Mode != GameMode.Test && !main.open)
            {
                this.ShowError(main.text);
                return;
            }
            if (!Application.isEditor) GameStart.Inst.SetLogConsole(main.debug);
            if (!Application.isEditor && new Version(Application.version) < new Version(main.app))
            {
                this.ShowError($"app {Application.version} < {main.app}");
                return;
            }
        }

        await AssetPackages.Initialize(GameStart.Inst.playMode, GameStart.Inst.resUrl, ReportProgress, GameStart.Inst.fallBackResUrl, versions);
        SLoader.Initialize(new YooResourceProvider());

        HotFixLauncher.Start(GameStart.Inst.Runtime);
        Dispose();
    }

    private void ReportProgress(string message, float? progress)
    {
        status.text = message;
        if (progress.HasValue) fill.style.width = Length.Percent(Mathf.Clamp01(progress.Value) * 100);
    }

    void Dispose()
    {
        host.SetActive(false);
        UnityEngine.Object.Destroy(host);
        UnityEngine.Object.Destroy(panel);
        if (font) UnityEngine.Object.Destroy(font);
    }

    void ShowError(string error)
    {
        title.text = "启动失败";
        status.text = string.IsNullOrWhiteSpace(error) ? "请稍后重试。" : error;
        quit.style.display = DisplayStyle.Flex;
    }

    class BootstrapConfig
    {
        public bool open;
        public bool debug;
        public string text;
        public string app;
        public System.Collections.Generic.Dictionary<string, string> versions;
    }
}
