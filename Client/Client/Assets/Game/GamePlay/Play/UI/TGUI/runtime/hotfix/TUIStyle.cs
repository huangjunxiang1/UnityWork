using System;
using UnityEngine;
using UnityEngine.UIElements;

internal static class TUIStyle
{
    public static readonly Color Paper = new Color32(249,235,203,255), Mint = new Color32(169,206,194,255),
        Gold = new Color32(239,191,122,255), Ink = new Color32(12,36,40,249), Field = new Color32(33,66,68,255);
    static Font _font;

    public static void Apply(VisualElement root)
    {
        if (!_font) _font = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei", "PingFang SC", "Noto Sans CJK SC", "Droid Sans Fallback", "Arial" }, 32);
        if (_font) root.style.unityFontDefinition = FontDefinition.FromFont(_font);
#if UNITY_6000_0_OR_NEWER
        root.style.unityTextGenerator = TextGeneratorType.Standard;
#endif
        root.style.color = Paper;
    }

    [Event]
    static void Quit(Event.EC_QuitGame _)
    {
        if (_font) UnityEngine.Object.Destroy(_font);
        _font = null;
    }

    public static void Place(VisualElement element, float x, float y, float width, float height)
    {
        var s = element.style;
        s.position = Position.Absolute;
        s.left = x; s.top = y; s.width = width; s.height = height;
        s.marginLeft = s.marginTop = s.marginRight = s.marginBottom = 0;
        s.paddingLeft = s.paddingRight = s.paddingTop = s.paddingBottom = 0;
    }

    public static VisualElement Block(VisualElement parent, float x, float y, float w, float h, Color color)
    {
        var item = new VisualElement { pickingMode = PickingMode.Ignore };
        Place(item,x,y,w,h);
        item.style.backgroundColor = color;
        parent.Add(item);
        return item;
    }

    public static Label Text(VisualElement parent, string text, float x, float y, float w, float h, int size, Color color, TextAnchor align = TextAnchor.MiddleLeft)
    {
        var item = new Label(text) { pickingMode = PickingMode.Ignore, enableRichText = false };
        Place(item,x,y,w,h);
        item.style.fontSize = size;
        item.style.color = color;
        item.style.unityTextAlign = align;
        parent.Add(item);
        return item;
    }

    public static Button ActionButton(VisualElement parent, string text, float x, float y, float w, float h, Action action, bool primary = false)
    {
        var item = new Button(action) { text = text };
        Apply(item);
        Place(item,x,y,w,h);
        var s = item.style;
        Color normal = primary ? Gold : Field;
        s.color = primary ? Ink : Paper;
        s.backgroundColor = normal;
        s.fontSize = 18;
        s.borderLeftWidth = s.borderRightWidth = s.borderTopWidth = s.borderBottomWidth = 0;
        s.borderTopLeftRadius = s.borderTopRightRadius = s.borderBottomLeftRadius = s.borderBottomRightRadius = 5;
        item.RegisterCallback<PointerEnterEvent>(_ => s.backgroundColor = Color.Lerp(normal,Color.white,.14f));
        item.RegisterCallback<PointerLeaveEvent>(_ => s.backgroundColor = normal);
        parent.Add(item);
        return item;
    }

    public static VisualElement Card(VisualElement root, float w, float h, float horizontal = .5f, float vertical = .5f)
    {
        Apply(root);
        var card = Block(root,0,0,w,h,Ink);
        card.pickingMode = PickingMode.Position;
        Block(card,0,0,62,3,Gold);
        void Resize()
        {
            Rect safe = Screen.safeArea;
            float scale = Mathf.Min(Mathf.Max(Screen.height/800f,1),safe.width/(w+32),safe.height/(h+32));
            float margin = Mathf.Min(48*scale, Mathf.Max(0,(safe.width-w*scale)/2));
            float x = Mathf.Lerp(safe.xMin+margin+w*scale/2,safe.xMax-margin-w*scale/2,horizontal);
            float y = Mathf.Lerp(Screen.height-safe.yMax+16*scale+h*scale/2,Screen.height-safe.yMin-16*scale-h*scale/2,vertical);
            card.style.left = x-w/2;
            card.style.top = y-h/2;
            card.style.scale = new Scale(new Vector3(scale,scale,1));
        }
        Resize();
        root.RegisterCallback<GeometryChangedEvent>(_ => Resize());
        return card;
    }
}
