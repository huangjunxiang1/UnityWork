using System;
using UnityEngine;
using UnityEngine.UIElements;
using static Emerge.Tide.TideArtwork;

namespace Emerge.Tide
{
    [UIConfig(0, HideIfOpenOtherUI = false)]
    internal sealed class TUITideHud : TUI
    {
        static readonly string[] Names = { "苇湾", "双礁", "月浦" };
        static readonly Color Paper = Rgb(0xf5e9cb), Muted = Rgb(0x9bbdb6), Gold = Rgb(0xffcb7a);
        static readonly Color Ink = Rgb(0x102b32), Jade = Rgb(0x80d6bc), Line = Rgb(0x365b5c);
        readonly Label[] numbers = new Label[3], gates = new Label[3];
        readonly VisualElement[] lights = new VisualElement[3];
        Label clock, title, hint, count;
        VisualElement frame, charge;
        Font font;
        int lastSecond = -1, lastGate = -1, lastCount = -1, lastLights = -1;
        bool used;
        float lastCharge = -1;

        protected override void Binding()
        {
            var pond = GetParam<TidePoolGame>(0);
            frame = new VisualElement { name = "TidalChoir", pickingMode = PickingMode.Ignore };
            ui.Add(frame);
            font = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei", "PingFang SC", "Noto Sans CJK SC", "Droid Sans Fallback", "Arial" }, 32);
            if (font) frame.style.unityFontDefinition = FontDefinition.FromFont(font);
#if UNITY_6000_0_OR_NEWER
            frame.style.unityTextGenerator = TextGeneratorType.Standard;
#endif

            var seal = Text("潮", 22, 19, 36, 38, 22, Paper);
            seal.style.backgroundColor = Rgb(0xb65339);
            Round(seal, 5);
            Text("归 汐", 73, 10, 105, 53, 32, Paper, TextAnchor.MiddleLeft);
            Strip(194,18,108,40,Color.clear).name = "AtlasBackSlot";
            for (int i = 0; i < 3; i++)
            {
                int x = 357 + i * 140;
                numbers[i] = Text("0" + (i + 1), x, 22, 32, 32, 14, Muted);
                Round(numbers[i], 16);
                gates[i] = Text(Names[i], x + 39, 15, 51, 46, 19, Muted);
                if (i < 2) Strip(x + 99, 38, 31, 1, Line);
            }

            clock = Text("", 804, 15, 100, 46, 22, Paper);
            Command("重新放流", 948, 16, 130, pond.Replay);
            title = Text("", 22, 602, 588, 34, 21, Paper, TextAnchor.MiddleLeft);
            hint = Text("", 22, 635, 620, 30, 16, Muted, TextAnchor.MiddleLeft);
            for (int i = 0; i < lights.Length; ++i)
            {
                lights[i] = Strip(649 + i * 18, 631, 10, 10, Line);
                Round(lights[i], 5);
            }
            Command("收起莲灯", 716, 614, 116, pond.ClearLanterns);
            count = Text("", 857, 606, 219, 36, 19, Gold, TextAnchor.MiddleRight);
            Strip(860, 649, 216, 4, Line);
            charge = Strip(860, 649, 0, 4, Gold);
        }

        internal void Layout(Rect area, float scale)
        {
            if (Disposed) return;
            Place(frame, area.center.x - TideSchool.Width / 2f,
                Screen.height - area.center.y - TidePoolGame.Height / 2f, TideSchool.Width, TidePoolGame.Height);
            frame.style.scale = new Scale(new Vector3(scale, scale, 1));
        }

        internal void Refresh(TideSchool school, bool hasUsedLamp)
        {
            if (Disposed) return;
            int seconds = Mathf.FloorToInt(school.Elapsed);
            if (seconds != lastSecond)
            {
                clock.text = $"{seconds / 60:00}:{seconds % 60:00}";
                lastSecond = seconds;
            }
            if (lastGate != school.Gate || used != hasUsedLamp)
            {
                lastGate = school.Gate;
                used = hasUsedLamp;
                lastCount = -1;
                for (int i = 0; i < gates.Length; ++i)
                {
                    Color tone = i < lastGate ? Jade : i == lastGate ? Gold : Muted;
                    gates[i].style.color = tone;
                    numbers[i].style.backgroundColor = i > lastGate ? Line : tone;
                    numbers[i].style.color = i > lastGate ? Paper : Ink;
                }
                title.text = school.Complete ? "三汀已亮，鱼群归汐" : $"引鱼入汀   /   {Names[lastGate]}";
                hint.text = school.Complete ? "可以继续赏鱼，也可点「重新放流」再试一次。" :
                    used ? "最多留三盏灯。把最后一盏放进金环，保持鱼群聚集直到蓄满。" :
                    "按住水面拖灯引鱼，松手放下莲灯。沿途放灯，把鱼群带进金环。";
            }
            if (lastLights != school.LanternCount)
            {
                lastLights = school.LanternCount;
                for (int i = 0; i < lights.Length; ++i)
                    lights[i].style.backgroundColor = i < lastLights ? Gold : Line;
            }
            if (lastCount != school.Gathering)
            {
                lastCount = school.Gathering;
                count.text = school.Complete ? "潮门   3 / 3" : $"环内   {lastCount:00} / {TideSchool.Quotas[lastGate]} 尾";
            }
            float progress = school.Complete ? 1 : school.Charge;
            if (lastCharge != progress)
            {
                lastCharge = progress;
                charge.style.width = 216 * progress;
            }
        }

        static void Place(VisualElement e, float x, float y, float w, float h)
        {
            var s = e.style;
            s.position = Position.Absolute;
            s.left = x; s.top = y; s.width = w; s.height = h;
            s.marginLeft = s.marginRight = s.marginTop = s.marginBottom = 0;
            s.paddingLeft = s.paddingRight = s.paddingTop = s.paddingBottom = 0;
        }

        static void Round(VisualElement e, int radius)
        {
            var s = e.style;
            s.borderTopLeftRadius = s.borderTopRightRadius = s.borderBottomLeftRadius = s.borderBottomRightRadius = radius;
        }

        Label Text(string value, int x, int y, int w, int h, int size, Color color, TextAnchor align = TextAnchor.MiddleCenter)
        {
            var label = new Label(value) { pickingMode = PickingMode.Ignore };
            Place(label, x, y, w, h);
            label.style.fontSize = size;
            label.style.color = color;
            label.style.unityTextAlign = align;
            frame.Add(label);
            return label;
        }

        VisualElement Strip(int x, int y, int w, int h, Color color)
        {
            var e = new VisualElement { pickingMode = PickingMode.Ignore };
            Place(e, x, y, w, h);
            e.style.backgroundColor = color;
            frame.Add(e);
            return e;
        }

        void Command(string caption, int x, int y, int width, Action click)
        {
            var button = new Button(click) { text = caption };
            Place(button, x, y, width, 44);
            Round(button, 22);
            var s = button.style;
            if (font) s.unityFontDefinition = FontDefinition.FromFont(font);
            s.fontSize = 17;
            s.color = Paper;
            s.backgroundColor = Rgb(0x204248);
            s.borderLeftWidth = s.borderRightWidth = s.borderTopWidth = s.borderBottomWidth = 1;
            s.borderLeftColor = s.borderRightColor = s.borderTopColor = s.borderBottomColor = Rgb(0x527576);
            button.RegisterCallback<PointerEnterEvent>(_ => s.backgroundColor = Rgb(0x34625f));
            button.RegisterCallback<PointerLeaveEvent>(_ => s.backgroundColor = Rgb(0x204248));
            frame.Add(button);
        }

        protected override void OnExit()
        {
            if (font) UnityEngine.Object.Destroy(font);
        }
    }
}
