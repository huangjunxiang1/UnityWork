using FairyGUI;
using UnityEngine;

partial class FUILogin
{
    void BuildAtlas()
    {
        var paper = new Color32(250, 233, 197, 255);
        var mint = new Color32(170, 205, 190, 255);
        var ink = new Color32(15, 40, 43, 255);
        var brass = new Color32(231, 180, 111, 255);
        var line = new Color32(79, 112, 103, 255);
        var field = new Color32(35, 64, 64, 255);

        var cover = new GLoader
        {
            touchable = false, fill = FillType.ScaleNoBorder,
            align = AlignType.Center, verticalAlign = VertAlignType.Middle
        };
        ui.AddChildAt(cover, 1);
        _ = Game.Loader.SetTexture(cover, AssetAddresses.Res.Module.FGUI_AtlasCoast);

        const float width = 410, height = 398, margin = 30;
        var panel = new GComponent();
        panel.SetSize(width, height);
        ui.AddChild(panel);

        void Box(float x, float y, float w, float h, Color fill)
        {
            var shape = new GGraph { touchable = false };
            shape.DrawRect(w, h, 0, fill, fill);
            shape.SetXY(x, y);
            panel.AddChild(shape);
        }

        GTextField Text(string value, float x, float y, float w, float h, int size, Color color)
        {
            var label = new GTextField { touchable = false, autoSize = AutoSizeType.None };
            label.textFormat.size = size;
            label.color = color;
            label.SetXY(x, y);
            label.SetSize(w, h);
            label.text = value;
            panel.AddChild(label);
            return label;
        }

        Box(0, 0, width, height, new Color32(15, 39, 40, 245));
        Box(0, 0, width, 2, line);
        Box(margin, 0, 56, 3, brass);
        Text("山海图鉴", margin, 20, 324, 63, 44, paper);
        if (UnityEngine.InputSystem.Keyboard.current != null)
            Text("Esc 返回图鉴", 275, 49, 112, 24, 15, mint);
        Box(margin, 92, width - margin * 2, 1, line);
        Text("选择玩法", margin, 111, 350, 24, 16, mint);
        var hint = Text("", margin, 194, 352, 45, 16, mint);
        Text("账号（选填）", margin, 251, 162, 23, 16, mint);
        Text("密码（选填）", 214, 251, 162, 23, 16, mint);

        void Place(GComponent control, float x, float y, float w, float h)
        {
            control.group = null;
            control.relations.ClearAll();
            panel.AddChild(control);
            control.SetXY(x, y);
            control.SetSize(w, h);
        }

        Place(_scenes, margin, 140, 350, 49);
        Place(_acc, margin, 278, 167, 39);
        Place(_pw, 214, 278, 166, 39);
        Place(_btnLogin, margin, 335, 350, 44);
        _scenes.titleFontSize = 23;
        _scenes.titleColor = paper;
        _btnLogin.title = "进入玩法";
        _btnLogin.titleFontSize = 21;
        _btnLogin.titleColor = ink;
        _acc.titleFontSize = _pw.titleFontSize = 17;
        _acc.titleColor = _pw.titleColor = paper;
        _acc.GetTextField().asTextInput.promptText = "";
        _pw.GetTextField().asTextInput.promptText = "";
        _pw.GetTextField().asTextInput.displayAsPassword = true;

        // The authored controls keep their hover/pressed states and input handling.
        for (int i = 0; i < 3; i++)
        {
            ((GGraph)_scenes.GetChildAt(i)).color = Color.Lerp(field, mint, i * .11f);
            ((GGraph)_btnLogin.GetChildAt(i)).color = Color.Lerp(brass, paper, i * .21f);
        }
        foreach (var input in new[] { _acc, _pw })
            ((GGraph)input.GetChildAt(0)).DrawRect(input.width, input.height, 1, line, field);

        _scenes.UpdateDropdownList();
        var popup = _scenes.dropdown;
        ((GGraph)popup.GetChildAt(0)).DrawRect(popup.width, popup.height, 1, line, ink);
        var choices = popup.GetChild("list").asList;
        for (int i = 0; i < choices.numChildren; i++)
        {
            var row = choices.GetChildAt(i).asButton;
            row.titleColor = paper;
            row.titleFontSize = 21;
            ((GGraph)row.GetChildAt(0)).color = field;
            ((GGraph)row.GetChildAt(1)).color = line;
        }

        var arrow = new GGraph { touchable = false };
        arrow.DrawPolygon(12, 7, new[] { new Vector2(0,0), new Vector2(12,0), new Vector2(6,7) }, brass);
        arrow.SetXY(351, 162);
        panel.AddChild(arrow);

        void Describe() => hint.text = SelectedDescription();
        void Layout()
        {
            cover.SetSize(ui.width, ui.height);
            float scale = Mathf.Min(1f, (ui.width - 24f) / width, (ui.height - 24f) / height);
            scale = Mathf.Max(.1f, scale);
            panel.SetScale(scale, scale);
            float left = ui.width >= 760 ? ui.width - width * scale - Mathf.Clamp(ui.width * .065f, 32, 112)
                : (ui.width - width * scale) * .5f;
            panel.SetXY(left, (ui.height - height * scale) * .5f);
        }
        Describe();
        Layout();
        _scenes.onChanged.Add(Describe);
        ui.onSizeChanged.Add(Layout);
    }
}
