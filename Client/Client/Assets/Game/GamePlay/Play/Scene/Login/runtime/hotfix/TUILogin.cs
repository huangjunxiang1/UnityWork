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
    Texture2D _cover;
    SLoader _loader;

    protected override void Binding()
    {
        _loader = Game.Loader;
        _cover = _loader.Load<Texture2D>(AssetAddresses.Res.Module.FGUI_AtlasCoast);
        var image = new Image { image = _cover, scaleMode = ScaleMode.ScaleAndCrop, pickingMode = PickingMode.Ignore };
        image.StretchToParentSize();
        ui.Add(image);
        var card = Card(ui,450,600,.96f);
        Text(card,"山海图鉴",30,19,300,62,43,Paper);
        ActionButton(card,"退出游戏",310,32,110,36,AtlasNavigation.Back).style.fontSize = 15;
        Block(card,30,90,390,1,Field);
        Text(card,"选择玩法",30,98,220,32,16,Gold);
        _scenes = LoginOptions.Scenes;
        _choices = new Button[_scenes.Length];
        var list = new ScrollView(ScrollViewMode.Vertical)
        {
            horizontalScrollerVisibility = ScrollerVisibility.Hidden,
            verticalScrollerVisibility = _scenes.Length > 4 ? ScrollerVisibility.Auto : ScrollerVisibility.Hidden
        };
        Place(list,30,138,390,119);
        card.Add(list);
        list.contentContainer.style.height = ((_scenes.Length+1)/2)*60-6;
        for (int i=0; i<_scenes.Length; i++)
        {
            int index = i;
            var scene = _scenes[i];
            string title = LoginOptions.Title(scene);
            int step = _scenes.Length > 4 ? 183 : 200;
            var button = ActionButton(list.contentContainer,title,i%2*step,i/2*60,step-10,51,() => Select(index));
            _choices[i] = button;
            button.RegisterCallback<PointerLeaveEvent>(_ => Paint(index));
        }
        _description = Text(card,"暂无可进入的玩法",30,263,390,60,16,Mint);
        _description.style.whiteSpace = WhiteSpace.Normal;
        Text(card,"账号（选填）",30,335,180,24,15,Mint);
        Text(card,"密码（选填）",235,335,180,24,15,Mint);
        Input(card,30,SettingL.Account,false,value => SettingL.Account=value);
        Input(card,235,SettingL.Password,true,value => SettingL.Password=value);
        _enter = ActionButton(card,"进入玩法",30,439,390,54,Enter,true);
        Block(card,30,512,390,1,Field);
        VersionRow(card,522,"App",Application.version);
        VersionRow(card,544,"资源",AssetPackages.GetVersion(ResourcePackageName.Res));
        VersionRow(card,566,"配置",AssetPackages.GetVersion(ResourcePackageName.Raw));
        _enter.SetEnabled(_choices.Length > 0);
        if (_choices.Length == 0) return;
        Select(LoginOptions.Selected);
        list.schedule.Execute(() => list.ScrollTo(_choices[_selected]));
    }

    static void VersionRow(VisualElement card, float y, string title, string value)
    {
        Text(card,title,30,y,100,22,15,Mint);
        Text(card,string.IsNullOrWhiteSpace(value) ? "—" : value,130,y,290,22,15,Paper,TextAnchor.MiddleRight);
    }

    static void Input(VisualElement parent, int x, string value, bool password, Action<string> changed)
    {
        var field = new TextField { isPasswordField = password, value = value };
        Apply(field);
        Place(field,x,365,185,43);
        field.style.fontSize = 18;
        field.style.backgroundColor = Field;
        var editor = field.Q("unity-text-input") ?? field.Q(className:TextField.inputUssClassName);
        if (editor != null)
        {
            editor.style.backgroundImage = StyleKeyword.None;
            editor.style.backgroundColor = Field;
            editor.style.borderTopWidth = editor.style.borderLeftWidth = editor.style.borderBottomWidth = editor.style.borderRightWidth = 0;
            editor.style.color = Paper;
            editor.style.paddingLeft = 10;
        }
        field.RegisterValueChangedCallback(e => changed(e.newValue));
        parent.Add(field);
    }

    void Paint(int i)
    {
        _choices[i].style.backgroundColor = i == _selected ? (Color)new Color32(56,100,92,255) : Field;
        _choices[i].style.color = i == _selected ? Gold : Paper;
        _choices[i].style.borderBottomWidth = i == _selected ? 2 : 0;
        _choices[i].style.borderBottomColor = Gold;
    }

    void Select(int index)
    {
        _selected = index;
        for (int i=0; i<_choices.Length; i++) Paint(i);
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

    protected override void OnExit()
    {
        if (_cover) _loader.Release(_cover);
        _cover = null;
    }
}
