using System;
using System.Collections.Generic;

public static partial class SSetting
{
    public static partial class ViewSetting
    {
        public static Func<bool> isTouchUI;
        public static Func<UnityEngine.Vector2, bool> isTouchUIAt;

        /// <summary>
        /// Loading...显示
        /// </summary>
        public static Action<bool> LoadingChanged;
        public static int LoadingViewDelayBeginTimeMs = 1000;
        public static int LoadingViewTimeOutTimeMs = 10000;
        static HashSet<object> loadingCaller = new();


        static UnityEngine.EventSystems.EventSystem eventSysCurrent;
        static int EnableCounter;
        public static void EnableUIInput(bool enable)
        {
            if (!enable) EnableCounter++;
            else EnableCounter--;
#if TGUI
            Game.UI?.SetTGUIInput(EnableCounter <= 0);
#endif

#if UGUI
            if (!eventSysCurrent)
                eventSysCurrent = UnityEngine.EventSystems.EventSystem.current;
            if (eventSysCurrent)
                eventSysCurrent.enabled = EnableCounter <= 0;
#endif
#if FairyGUI
            FairyGUI.GRoot.inst.touchable = EnableCounter <= 0;
#endif
        }

        internal static bool InputEnabled => EnableCounter <= 0;

        public static void LoadingView(object caller, bool view)
        {
            if (caller == null)
            {
                Loger.Error("key is null");
                return;
            }
            if (view)
            {
                if (loadingCaller.Add(caller) && loadingCaller.Count == 1) LoadingChanged?.Invoke(true);
            }
            else if (loadingCaller.Remove(caller) && loadingCaller.Count == 0)
                LoadingChanged?.Invoke(false);
        }
    }
}
