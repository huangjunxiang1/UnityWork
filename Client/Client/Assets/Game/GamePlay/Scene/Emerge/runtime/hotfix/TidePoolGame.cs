using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Emerge.Tide
{
    internal sealed class TidePoolGame
    {
        internal const int Height = 674;
        const int Width = TideSchool.Width, WaterY = 78;
        static readonly Color Ink = TideArtwork.Rgb(0x102b32);
        readonly TideSchool school = new TideSchool();
        TUITideHud hud;
        readonly AudioClip[] bells = new AudioClip[3];
        RectTransform board;
        Rect safeArea;
        Vector2 screenSize, lamp;
        TideArtwork moving;
        AudioSource audioSource;
        Camera pondCamera;
        float accumulator;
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
            AddArtwork("Woodcut", true);
            moving = AddArtwork("School and tide gates", false);

            hud = Game.UI.Open<TUITideHud>(this);
            Layout();
            UpdateHud();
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
            hud.Layout(area, scale);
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

                moving.bellPosition = TideSchool.Gates[previousGate];
                moving.bellTime = school.Clock;
                audioSource.PlayOneShot(bells[previousGate],.32f);

            }
            moving.lit = dragging; moving.lightPosition = lamp;
            moving.Refresh();
            UpdateHud();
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
                dragging = new Rect(0, WaterY, Width, TideSchool.Height).Contains(local);
                if (dragging) hasUsedLamp = true;
            }
            if (dragging && pointer.press.wasReleasedThisFrame && school.Ring(lamp))
                audioSource.PlayOneShot(bells[Mathf.Min(school.Gate, bells.Length-1)], .12f);
            if (!pointer.press.isPressed) dragging = false;
        }
        void OnApplicationFocus(bool focused) { if (!focused) dragging = false; }
        internal void Replay()
        {
            school.Reset();
            accumulator = 0; dragging = hasUsedLamp = false;
            moving.bellTime = -10;
            audioSource.Stop();
            UpdateHud();
        }
        internal void ClearLanterns()
        {
            school.ClearLanterns();
            UpdateHud();
        }
        void UpdateHud() => hud?.Refresh(school, hasUsedLamp);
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
            hud?.Dispose();
            hud = null;
        }
    }
}
