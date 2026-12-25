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
    LaunchProgress progressBar;
    PackageUpdatePanel updates;
    VisualElement dock;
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
        root.style.backgroundColor = (Color)new Color32(7, 17, 35, 255);
        root.style.alignItems = Align.Center;
        root.style.justifyContent = Justify.Center;
        font = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei", "PingFang SC", "Noto Sans CJK SC", "Droid Sans Fallback", "Arial" }, 32);
        if (font) root.style.unityFontDefinition = FontDefinition.FromFont(font);
#if UNITY_6000_0_OR_NEWER
        root.style.unityTextGenerator = TextGeneratorType.Standard;
#endif

        root.Add(new UpdateHorizon());
        dock = new VisualElement();
        dock.style.position = Position.Absolute;
        dock.style.bottom = Length.Percent(6);


        dock.style.width = 620;
        dock.style.alignItems = Align.Center;
        root.Add(dock);

        Label Caption(string text, int size, Color color)
        {
            var label = new Label(text) { enableRichText = false };
            label.style.fontSize = size;
            label.style.color = color;
            label.style.unityTextAlign = TextAnchor.MiddleCenter;
            dock.Add(label);
            return label;
        }
        title = Caption("正在启动", 28, new Color32(249, 244, 223, 255));
        title.style.letterSpacing = 3;
        progressBar = new LaunchProgress(light: true);
        progressBar.style.width = 440;
        progressBar.style.marginTop = 24;
        progressBar.style.marginBottom = 16;
        dock.Add(progressBar);
        status = Caption("", 18, new Color32(192, 213, 235, 255));
        status.style.width = Length.Percent(100);
        status.style.whiteSpace = WhiteSpace.Normal;
        status.style.maxHeight = 320;
        status.style.overflow = Overflow.Hidden;
        quit = new Button(() => Application.Quit()) { text = "退出" };
        quit.style.display = DisplayStyle.None;
        quit.style.marginTop = 16;
        quit.style.width = 160;
        quit.style.height = 46;
        quit.style.fontSize = 18;
        quit.style.backgroundImage = StyleKeyword.None;
        quit.style.backgroundColor = (Color)new Color32(59, 99, 225, 255);
        quit.style.color = Color.white;
        quit.style.borderLeftWidth = quit.style.borderRightWidth = quit.style.borderTopWidth = quit.style.borderBottomWidth = 0;
        quit.style.borderTopLeftRadius = quit.style.borderTopRightRadius = quit.style.borderBottomLeftRadius = quit.style.borderBottomRightRadius = 10;
        dock.Add(quit);
        status.text = "正在读取启动配置…";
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

        updates = new PackageUpdatePanel();
        dock.style.display = DisplayStyle.None;
        dock.parent.Add(updates);
        var shownAt = Time.realtimeSinceStartupAsDouble;
        await AssetPackages.Initialize(start.playMode, start.resUrl, updates.Report, start.fallBackResUrl, versions);
        updates.Complete();
        while (Time.realtimeSinceStartupAsDouble - shownAt < 2)
            await System.Threading.Tasks.Task.Yield();
        updates.RemoveFromHierarchy();
        updates = null;
        status.text = "正在进入游戏…";
        dock.style.display = DisplayStyle.Flex;
        SLoader.Initialize(new YooResourceProvider());

        HotFixLauncher.Start(GameStart.Inst.Runtime);
        Dispose();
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
        updates?.RemoveFromHierarchy();
        dock.style.display = DisplayStyle.Flex;
        progressBar.style.display = DisplayStyle.None;
        dock.style.position = Position.Relative;
        dock.style.bottom = StyleKeyword.Auto;
        dock.style.backgroundColor = (Color)new Color32(15, 27, 51, 245);
        dock.style.paddingTop = dock.style.paddingBottom = 32;
        dock.style.borderTopLeftRadius = dock.style.borderTopRightRadius = dock.style.borderBottomLeftRadius = dock.style.borderBottomRightRadius = 20;
        title.style.marginBottom = 16;
        title.text = "启动失败";
        title.style.color = (Color)new Color32(255, 163, 149, 255);
        status.text = string.IsNullOrWhiteSpace(error) ? "请稍后重试。" : error;
        var details = new ScrollView(ScrollViewMode.Vertical);
        details.style.width = 570;
        details.style.maxHeight = 265;
        details.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
        status.style.maxHeight = StyleKeyword.None;
        status.style.overflow = Overflow.Visible;
        status.style.width = 540;
        status.style.flexShrink = 0;
        status.RemoveFromHierarchy();
        details.Add(status);
        title.parent.Insert(title.parent.IndexOf(quit), details);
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

// Lives in the startup document because the game UI itself may still be downloading.
internal sealed class UpdateHorizon : Image
{
    Material material;
    RenderTexture sky;

    public UpdateHorizon()
    {
        pickingMode = PickingMode.Ignore;
        this.StretchToParentSize();
        RegisterCallback<DetachFromPanelEvent>(_ =>
        {
            image = null;
            if (sky) { sky.Release(); UnityEngine.Object.Destroy(sky); }
            if (material) UnityEngine.Object.Destroy(material);
        });
        var shader = Resources.Load<Shader>("UpdateHorizon");
        if (!shader || !shader.isSupported) return;
        material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
        RegisterCallback<GeometryChangedEvent>(_ => Render());
        schedule.Execute(Render).Every(83);
    }

    void Render()
    {
        if (!material || contentRect.height < 1 || contentRect.width < 1) return;
        float aspect = contentRect.width / contentRect.height;
        int width = Mathf.Clamp(Mathf.RoundToInt(900 * aspect), 480, 1920);
        if (!sky || sky.width != width)
        {
            if (sky) { sky.Release(); UnityEngine.Object.Destroy(sky); }
            sky = new RenderTexture(width, 900, 0) { hideFlags = HideFlags.HideAndDontSave };
        }
        material.SetFloat("_Aspect", aspect);
        material.SetFloat("_Drift", Time.unscaledTime);
        var previous = RenderTexture.active;
        try { Graphics.Blit(null, sky, material); }
        finally { RenderTexture.active = previous; }
        image = sky;
        MarkDirtyRepaint();
    }
}

internal sealed class PackageUpdatePanel : VisualElement
{
    readonly Label heading, version, phase, percentage, count, size, speed;
    readonly LaunchProgress bar = new LaunchProgress(light: true);
    readonly VisualElement metrics;
    readonly IVisualElementScheduledItem sample;
    long bytes, previousBytes;
    float previousTime;
    bool downloading;

    public PackageUpdatePanel()
    {
        style.position = Position.Absolute;
        style.bottom = Length.Percent(5);
        style.width = Length.Percent(76);
        style.maxWidth = 1024;
        Color soft = new Color32(192, 213, 235, 255);
        Color bright = new Color32(255, 210, 135, 255);
        VisualElement Row()
        {
            var row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.Center;
            row.style.justifyContent = Justify.SpaceBetween;
            Add(row);
            return row;
        }
        Label Text(VisualElement parent, int fontSize, Color color)
        {
            var label = new Label { enableRichText = false };
            label.style.fontSize = fontSize;
            label.style.color = color;
            parent.Add(label);
            return label;
        }
        var header = Row();
        header.style.justifyContent = Justify.Center;
        heading = Text(header, 28, new Color32(249, 244, 223, 255));
        heading.style.letterSpacing = 6;
        heading.style.unityFontStyleAndWeight = FontStyle.Bold;

        var current = Row();
        current.style.marginTop = 10;
        version = Text(current, 15, soft);
        phase = Text(current, 16, soft);
        phase.style.position = Position.Absolute;
        phase.style.width = Length.Percent(100);
        phase.style.unityTextAlign = TextAnchor.MiddleCenter;
        RegisterCallback<GeometryChangedEvent>(_ =>
        {
            bool narrow = contentRect.width < 620;
            phase.style.position = narrow ? Position.Relative : Position.Absolute;
            phase.style.width = narrow ? new StyleLength(StyleKeyword.Auto) : new StyleLength(Length.Percent(100));
            version.style.display = narrow ? DisplayStyle.None : DisplayStyle.Flex;
        });
        percentage = Text(current, 22, bright);
        bar.style.marginTop = 12;
        Add(bar);
        metrics = Row();
        metrics.style.marginTop = 10;
        count = Text(metrics, 16, soft);
        size = Text(metrics, 16, new Color32(249, 244, 223, 255));
        speed = Text(metrics, 16, bright);
        sample = schedule.Execute(SampleSpeed).Every(500);
        sample.Pause();
    }

    public void Report(PackageUpdate update)
    {
        if (update.Stage != PackageUpdateStage.Download || !downloading)
        {
            heading.text = update.Package switch
            {
                ResourcePackageName.Raw => "配置更新",
                ResourcePackageName.Res => "资源更新",
                _ => update.Package + " 更新"
            };
            version.text = string.IsNullOrEmpty(update.Version) ? "" : "版本  " + update.Version;
            phase.text = update.Stage switch
            {
                PackageUpdateStage.Initialize => "正在检查本地版本",
                PackageUpdateStage.Manifest => "正在核对文件清单",
                PackageUpdateStage.Download => "正在下载更新",
                PackageUpdateStage.Cleanup => "正在整理本地缓存",
                _ => ""
            };
            downloading = update.Stage == PackageUpdateStage.Download;
            metrics.style.display = downloading ? DisplayStyle.Flex : DisplayStyle.None;
            if (!downloading)
            {
                sample.Pause();
                percentage.text = "";
                bar.Show(null);
                return;
            }
            previousTime = Time.realtimeSinceStartup;
            previousBytes = update.Bytes;
            speed.text = "— /s";
            sample.Resume();
        }
        bytes = update.Bytes;
        bar.Show(update.Progress);
        percentage.text = Mathf.FloorToInt(Mathf.Clamp01(update.Progress) * 100) + "%";
        count.text = $"文件  {update.Files} / {update.TotalFiles}";
        size.text = $"{Size(bytes)} / {Size(update.TotalBytes)}";
    }

    public void Complete()
    {
        sample.Pause();
        heading.text = "更新完成";
        version.text = "";
        phase.text = "正在进入游戏…";
        percentage.text = "100%";
        metrics.style.display = DisplayStyle.None;
        bar.Show(1);
    }

    void SampleSpeed()
    {
        float now = Time.realtimeSinceStartup;
        if (now <= previousTime) return;
        speed.text = Size(Math.Max(0, bytes - previousBytes) / (now - previousTime)) + "/s";
        previousTime = now;
        previousBytes = bytes;
    }

    static string Size(double bytes)
    {
        if (bytes >= 1073741824) return $"{bytes / 1073741824:0.00} GB";
        if (bytes >= 1048576) return $"{bytes / 1048576:0.0} MB";
        if (bytes >= 1024) return $"{bytes / 1024:0.0} KB";
        return $"{bytes:0} B";
    }
}
