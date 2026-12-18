#if TGUI
using UnityEngine.UIElements;

public abstract class TUIBase : UIBase
{
    sealed class ViewLayer : VisualElement
    {
        public int sortOrder;
    }

    ViewLayer _ui;
    public VisualElement ui => _ui;

    protected void CreateRoot()
    {
        _ui = new ViewLayer { name = GetType().Name, pickingMode = PickingMode.Ignore };
        _ui.StretchToParentSize();
        _ui.style.display = DisplayStyle.None;
        var parent = (Parent as TUIBase)?.ui ?? Game.UI.TGUIRoot;
        parent.Add(_ui);
    }

    protected void RemoveRoot()
    {
        _ui?.RemoveFromHierarchy();
        _ui = null;
    }

    public sealed override bool isShow
    {
        get => base.isShow;
        set
        {
            base.isShow = value;
            if (_ui != null) _ui.style.display = value ? DisplayStyle.Flex : DisplayStyle.None;
        }
    }

    public sealed override int sortOrder
    {
        get => base.sortOrder;
        set
        {
            base.sortOrder = value;
            OrderLayer();
        }
    }

    void OrderLayer()
    {
        if (_ui?.parent == null) return;
        _ui.sortOrder = sortOrder;
        _ui.BringToFront();
        var parent = _ui.parent;
        for (int i = 0; i < parent.childCount; i++)
        {
            if (parent[i] is ViewLayer other && other.sortOrder > _ui.sortOrder)
            {
                _ui.PlaceBehind(other);
                break;
            }
        }
    }

    public sealed override STask ShowAsync(bool playAnimation = true)
    {
        OrderLayer();
        return base.ShowAsync(playAnimation);
    }
}
#endif
