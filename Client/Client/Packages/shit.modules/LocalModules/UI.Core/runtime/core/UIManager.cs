using UnityEngine;
#if TGUI
using UnityEngine.UIElements;
#endif

#if FairyGUI
using FairyGUI;
#endif

public enum UIStatus
{
    Loading,
    OnTask,
    Success,
}
[SkipSetChangeFlag]
public class UIManager : UIContainer
{
    public void Refresh() => RefreshChildren();

#if FairyGUI
    readonly SLoader resourceOwner;
    void ReleaseTexture(Texture texture) => resourceOwner.Release(texture);
    void ReleaseAudio(AudioClip clip) => resourceOwner.Release(clip);
#endif

    public override void Dispose()
    {
        if (Disposed) return;
        try { base.Dispose(); }
        finally
        {
#if TGUI
            DisposeTGUI();
#endif
#if FairyGUI
            FGUIRoot?.Dispose();
            FGUIRoot_3d?.Dispose();
            NTexture.CustomDestroyMethod -= ReleaseTexture;
            NAudioClip.CustomDestroyMethod -= ReleaseAudio;
#endif
            if (UGUIRoot) UnityEngine.Object.Destroy(UGUIRoot.gameObject);
        }
    }

    public UIManager() : base()
    {
        if (Application.isPlaying)
        {
            GameObject root = new("UIRoot", typeof(RectTransform));
            root.layer = LayerMask.NameToLayer("UI");
            GameObject.DontDestroyOnLoad(root);
            UGUIRoot = root.transform as RectTransform;
            UGUIRoot.sizeDelta = new Vector2(Screen.width, Screen.height);
            UGUIRoot.pivot = Vector2.zero;
            UGUIRoot.position = Vector3.zero;

#if FairyGUI
            resourceOwner = Game.Loader;
            NTexture.CustomDestroyMethod += ReleaseTexture;
            NAudioClip.CustomDestroyMethod += ReleaseAudio;

            this.FGUIRoot_3d = new GComponent();
            GRoot.inst.AddChild(FGUIRoot_3d);
            FGUIRoot_3d.size = GRoot.inst.size;
            FGUIRoot_3d.AddRelation(GRoot.inst, RelationType.Size);
            FGUIRoot_3d.fairyBatching = true;
            FGUIRoot_3d.gameObjectName = nameof(FGUIRoot_3d);

            this.FGUIRoot = new GComponent();
            GRoot.inst.AddChild(FGUIRoot);
            FGUIRoot.size = GRoot.inst.size;
            FGUIRoot.AddRelation(GRoot.inst, RelationType.Size);
            FGUIRoot.gameObjectName = nameof(FGUIRoot);
#endif
        }
    }

    /// <summary>
    /// UGUI模式有效
    /// </summary>
    public RectTransform UGUIRoot { get; }

    public bool IsPointerOverUI(Vector2 screenPosition)
    {
#if TGUI
        var root = _document ? _document.rootVisualElement : null;
        if (root?.panel != null)
        {
            var point = new Vector2(screenPosition.x, Screen.height - screenPosition.y);
            var hit = root.panel.Pick(RuntimePanelUtils.ScreenToPanel(root.panel, point));
            if (hit != null && root.Contains(hit)) return true;
        }
#endif
        return SSetting.ViewSetting.isTouchUIAt?.Invoke(screenPosition) == true;
    }

#if TGUI
    UIDocument _document;
    PanelSettings _panelSettings;
    public ThemeStyleSheet TGUITheme { get; set; }

    public VisualElement TGUIRoot
    {
        get
        {
            if (Disposed) throw new System.ObjectDisposedException(nameof(UIManager));
            if (_document) return _document.rootVisualElement;
            _panelSettings = ScriptableObject.CreateInstance<PanelSettings>();
            _panelSettings.scaleMode = PanelScaleMode.ConstantPixelSize;
            _panelSettings.sortingOrder = UIConfig.SortOrderRange;
            if (TGUITheme) _panelSettings.themeStyleSheet = TGUITheme;
            var host = new GameObject("TGUIRoot");
            host.SetActive(false);
            host.transform.SetParent(UGUIRoot, false);
            _document = host.AddComponent<UIDocument>();
            _document.panelSettings = _panelSettings;
            host.SetActive(true);
            var root = _document.rootVisualElement;
            root.pickingMode = PickingMode.Ignore;
            SetTGUIInput(SSetting.ViewSetting.InputEnabled);
            return root;
        }
    }

    internal void SetTGUIInput(bool enabled)
    {
        if (_document) _document.rootVisualElement?.SetEnabled(enabled);
    }

    void DisposeTGUI()
    {
        if (_document) Object.Destroy(_document.gameObject);
        if (_panelSettings) Object.Destroy(_panelSettings);
    }
#endif

#if FairyGUI
    public GComponent FGUIRoot_3d { get; private set; }
    public GComponent FGUIRoot { get; private set; }
#endif

    protected override bool IsRootContainer => true;

    protected override void OnUIOpened(UIBase ui)
    {
        var children = GetChildren();
        for (int i = children.Count - 1; i >= 0; --i)
        {
            if (children[i] is UIBase previous && previous != ui && !previous.Disposed &&
                previous.isShow && previous.uiConfig?.HideIfOpenOtherUI == true)
            {
                previous.Hide();
                break;
            }
        }
    }

    public T Open3D<T>(params object[] data) where T : UIBase, new() =>
        Create<T>(data, asyncLoad: false, independent: true);

    public STask<T> Open3DAsync<T>(params object[] data) where T : UIBase, new() =>
        OpenAsyncCore<T>(data, independent: true);
}
