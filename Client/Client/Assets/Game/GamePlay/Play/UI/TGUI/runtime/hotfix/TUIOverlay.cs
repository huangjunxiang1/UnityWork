using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

// Reuse the visible labels and bars across frames, including projected world markers.
internal abstract class TUIOverlay : TUI
{
    readonly List<VisualElement> _items = new();
    int _used;
    Action _draw;

    protected override void Binding()
    {
        TUIStyle.Apply(ui);
        _draw = GetParam<Action>(0);
        ui.schedule.Execute(Render).Every(1);
    }

    void Render()
    {
        if (Disposed || !isShow) return;
        _used = 0;
        _draw();
        for (int i = _used; i < _items.Count; i++)
            _items[i].style.display = DisplayStyle.None;
    }

    T Next<T>(Rect rect) where T : VisualElement, new()
    {
        if (_used == _items.Count) _items.Add(null);
        var item = _items[_used] as T;
        if (item == null || item.GetType() != typeof(T))
        {
            _items[_used]?.RemoveFromHierarchy();
            item = new T { pickingMode = PickingMode.Ignore };
            if (item is Label label) label.enableRichText = false;
            _items[_used] = item;
            ui.Insert(_used,item);
        }
        _used++;
        item.style.display = DisplayStyle.Flex;
        TUIStyle.Place(item,rect.x,rect.y,rect.width,rect.height);
        return item;
    }

    public void Fill(Rect rect, Color color) => Next<VisualElement>(rect).style.backgroundColor = color;

    public void Text(Rect rect, string value, int size, Color color, TextAnchor align = TextAnchor.MiddleCenter)
    {
        var label = Next<Label>(rect);
        label.text = value;
        label.style.fontSize = size;
        label.style.color = color;
        label.style.unityTextAlign = align;
    }

    protected override void OnExit()
    {
        _draw = null;
        _items.Clear();
    }
}
