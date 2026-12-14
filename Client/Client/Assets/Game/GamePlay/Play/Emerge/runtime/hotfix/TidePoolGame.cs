using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Emerge.Tide
{
    internal sealed class TidePoolGame
    {
        const int Width = TideSchool.Width, Height = 674, WaterY = 78;
        static readonly string[] Names = { "苇湾", "双礁", "月浦" };
        static readonly Color Paper = TideArtwork.Rgb(0xf1e8cd), Muted = TideArtwork.Rgb(0xa6bdb1);
        static readonly Color Gold = TideArtwork.Rgb(0xf3c174), Ink = TideArtwork.Rgb(0x102b32);
        readonly TideSchool school = new TideSchool();
        readonly Text[] stationNames = new Text[3];
        readonly AudioClip[] bells = new AudioClip[3];
        RectTransform board, progress;
        Rect safeArea;
        Vector2 screenSize, lamp;
        Text status, count, clockText, instruction;
        TideArtwork moving;
        Font displayFont, textFont;
        AudioSource audioSource;
        Camera pondCamera;
        float accumulator;
        int lastSecond = -1, lastGather = -1;
        bool dragging, hasUsedLamp;

        public void Open(GameObject root)
        {
            school.Reset();
            var cameraObject = new GameObject("Pond camera", typeof(Camera));
            cameraObject.transform.SetParent(root.transform, false);
            pondCamera = cameraObject.GetComponent<Camera>();
            pondCamera.orthographic = true;
            pondCamera.clearFlags = CameraClearFlags.SolidColor;
            pondCamera.backgroundColor = Ink;
            pondCamera.cullingMask = 1 << 5; // Unity's built-in UI layer.
            pondCamera.depth = 20;
            if (Object.FindAnyObjectByType<AudioListener>() == null) root.AddComponent<AudioListener>();
            audioSource = root.AddComponent<AudioSource>();
            audioSource.playOnAwake = false;
            for (int i = 0; i < bells.Length; i++) bells[i] = MakeBell(i);
            displayFont = Font.CreateDynamicFontFromOSFont(new[] { "SimSun", "Songti SC", "Noto Serif CJK SC", "serif" }, 40);
            textFont = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei", "PingFang SC", "Noto Sans CJK SC", "Droid Sans Fallback", "Arial" }, 22);

            var canvas = new GameObject("Tidal choir", typeof(RectTransform), typeof(Canvas)).GetComponent<Canvas>();
            canvas.transform.SetParent(root.transform, false);
            canvas.gameObject.layer = 5;
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = pondCamera;
            canvas.planeDistance = 1;
            canvas.sortingOrder = 20;
            canvas.vertexColorAlwaysGammaSpace = true;
            var backing = new GameObject("Ink", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            backing.gameObject.layer = canvas.gameObject.layer;
            var stretch = backing.rectTransform;
            stretch.SetParent(canvas.transform, false);
            stretch.anchorMin = Vector2.zero; stretch.anchorMax = Vector2.one;
            stretch.offsetMin = stretch.offsetMax = Vector2.zero;
            backing.color = Ink; backing.raycastTarget = false;

            board = Box("Pond print",canvas.transform,0,0,Width,Height);
            Layout();
            AddArtwork("Woodcut", true);
            moving = AddArtwork("School and tide gates", false);

            Label("归 汐",24,611,119,55,43,Paper,TextAnchor.MiddleLeft,displayFont);
            Label("T I D A L   C H O I R",147,632,180,22,14,Gold);
            Label("灯 引 鱼 行",148,608,160,25,15,Muted);
            for (int i = 0; i < 3; i++)
            {
                stationNames[i] = Label($"0{i+1}   {Names[i]}",375+i*132,612,128,44,20,Muted);
            }
            clockText = Label("",805,610,100,50,24,Paper,TextAnchor.MiddleCenter);
            Label("重新放流",947,615,120,39,17,Paper,TextAnchor.MiddleCenter);
            Bar("Restart underline",965,615,85,1,Muted);
            status = Label("",24,39,330,32,22,Paper);
            instruction = Label("",24,8,815,30,17,Muted);
            count = Label("",833,32,243,37,20,Gold,TextAnchor.MiddleRight);
            Bar("Quota track",859,22,216,3,TideArtwork.Rgb(0x355756));
            progress = Bar("School inside gate",859,22,216,3,Gold);
            RefreshStage();
            RefreshCounts();
            Application.focusChanged += OnApplicationFocus;
        }

        static RectTransform Box(string name, Transform parent, float x, float y, float width, float height)
        {
            var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(parent,false);
            rect.gameObject.layer = parent.gameObject.layer;
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.zero;
            rect.anchoredPosition = new Vector2(x,y);
            rect.sizeDelta = new Vector2(width,height);
            return rect;
        }
        Text Label(string value, float x, float y, float width, float height, int size, Color color,
            TextAnchor alignment = TextAnchor.MiddleLeft, Font font = null)
        {
            var label = Box(value.Length == 0 ? "Readout" : value,board,x,y,width,height).gameObject.AddComponent<Text>();
            label.font = font ? font : textFont;
            label.text = value; label.fontSize = size; label.color = color; label.alignment = alignment;
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            label.verticalOverflow = VerticalWrapMode.Overflow;
            label.raycastTarget = false;
            return label;
        }
        RectTransform Bar(string name, float x, float y, float width, float height, Color color)
        {
            var rect = Box(name,board,x,y,width,height);
            var image = rect.gameObject.AddComponent<Image>();
            image.color = color; image.raycastTarget = false;
            return rect;
        }
        TideArtwork AddArtwork(string name, bool scenery)
        {
            var graphic = Box(name,board,0,WaterY,Width,TideSchool.Height).gameObject.AddComponent<RuntimeMeshGraphic>();
            graphic.raycastTarget = false;
            return new TideArtwork(school, scenery, graphic);
        }
        void Layout()
        {
            safeArea = Screen.safeArea;
            screenSize = new Vector2(Screen.width,Screen.height);
            Rect area = safeArea.width > 0 && safeArea.height > 0 ? safeArea : new Rect(Vector2.zero,screenSize);
            float scale = Mathf.Min(area.width/Width,area.height/Height);
            board.localScale = new Vector3(scale,scale,1);
            board.anchoredPosition = area.center - new Vector2(Width,Height)*(.5f*scale);
        }
        public void Tick()
        {
            if (screenSize.x != Screen.width || screenSize.y != Screen.height || safeArea != Screen.safeArea) Layout();
            ReadPointer();
            int previousGate = school.Gate;
            accumulator += Mathf.Min(.15f, Time.deltaTime);
            while (accumulator >= TideSchool.StepTime)
            {
                school.Step(dragging,lamp);
                accumulator -= TideSchool.StepTime;
            }
            if (school.Gate != previousGate)
            {
                lastGather = -1;
                moving.bellPosition = TideSchool.Gates[previousGate];
                moving.bellTime = school.Clock;
                audioSource.PlayOneShot(bells[previousGate],.32f);
                RefreshStage();
            }
            moving.lit = dragging; moving.lightPosition = lamp;
            moving.Refresh();
            RefreshCounts();
        }
        void ReadPointer()
        {
            if (Keyboard.current != null && Keyboard.current.rKey.wasPressedThisFrame) { Replay(); return; }
            var pointer = Pointer.current;
            if (pointer == null) { dragging = false; return; }
            var point = pointer.position.ReadValue();
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(board,point,pondCamera,out Vector2 local)) return;
            lamp = new Vector2(Mathf.Clamp(local.x,0,Width),Mathf.Clamp(local.y-WaterY,0,TideSchool.Height));
            if (pointer.press.wasPressedThisFrame)
            {
                if (new Rect(936,600,142,71).Contains(local)) { Replay(); return; }
                dragging = new Rect(0,WaterY,Width,TideSchool.Height).Contains(local);
                if (dragging && !hasUsedLamp)
                {
                    hasUsedLamp = true;
                    RefreshStage();
                }
            }
            if (dragging && pointer.press.wasReleasedThisFrame && school.Ring(lamp))
                audioSource.PlayOneShot(bells[Mathf.Min(school.Gate, bells.Length-1)], .12f);
            if (!pointer.press.isPressed) dragging = false;
        }
        void OnApplicationFocus(bool focused) { if (!focused) dragging = false; }
        void Replay()
        {
            school.Reset();
            accumulator = 0; dragging = hasUsedLamp = false;
            moving.bellTime = -10;
            audioSource.Stop();
            lastSecond = lastGather = -1;
            RefreshStage();
        }
        void RefreshStage()
        {
            for (int i = 0; i < stationNames.Length; i++)
                stationNames[i].color = i < school.Gate ? TideArtwork.Rgb(0x75c6ac) : i == school.Gate ? Gold : Muted;
            status.text = school.Complete ? "三汀已亮，鱼群归汐" : $"引鱼入汀   /   {Names[school.Gate]}";
            instruction.text = school.Complete ? "仍可执灯游赏，或点「重新放流」再试一次。" :
                !hasUsedLamp ? "在金鱼旁按住水面，慢慢把灯拖向金环。" :
                "松手激起回潮，收拢鱼群；让足够多的鱼留在金环内直至蓄满。";
            lastGather = -1;
        }
        void RefreshCounts()
        {
            int seconds = Mathf.FloorToInt(school.Elapsed);
            if (seconds != lastSecond)
            {
                clockText.text = $"{seconds/60:00}′ {seconds%60:00}″";
                lastSecond = seconds;
            }
            if (lastGather == school.Gathering) return;
            lastGather = school.Gathering;
            float fraction = school.Complete ? 1 : Mathf.Clamp01((float)school.Gathering/TideSchool.Quotas[school.Gate]);
            progress.localScale = new Vector3(fraction,1,1);
            count.text = school.Complete ? "潮门   3 / 3" : $"环内   {school.Gathering:00} / {TideSchool.Quotas[school.Gate]} 尾";
        }
        static AudioClip MakeBell(int index)
        {
            const int rate = 22050;
            var samples = new float[rate*2];
            float frequency = index == 0 ? 293.66f : index == 1 ? 369.99f : 440f;
            for (int i = 0; i < samples.Length; i++)
            {
                float t = (float)i/rate, phase = 2*Mathf.PI*frequency*t;
                float envelope = Mathf.Min(1,t*70)*Mathf.Exp(-2.8f*t)*Mathf.Min(1,(2-t)*8);
                samples[i] = envelope*(.58f*Mathf.Sin(phase)+.22f*Mathf.Sin(phase*1.5f)+.12f*Mathf.Sin(phase*3.01f));
            }
            var clip = AudioClip.Create("Tide bell "+index,samples.Length,1,rate,false);
            clip.SetData(samples,0);
            return clip;
        }
        public void Dispose()
        {
            Application.focusChanged -= OnApplicationFocus;
            foreach (var clip in bells) if (clip) Object.Destroy(clip);
            if (displayFont) Object.Destroy(displayFont);
            if (textFont) Object.Destroy(textFont);
        }
    }
}
