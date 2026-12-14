using Event;
using FairyGUI;
using UnityEngine;

internal sealed class EC_ReturnToLogin { }

static class Handler
{
    [Event(-100, Queue = true)]
    static async STask Init(EC_GamePreview e)
    {
        await Resources.UnloadUnusedAssets().AsTask();

        DG.Tweening.DOTween.Init();
        Application.targetFrameRate = -1;
        SSetting.ViewSetting.LoadingUrl = G_Connecting.URL;
        GRoot.inst.SetContentScaleFactor(1334, 750);

        //FairyGUI.UIConfig.defaultFont = "UIFont";
        //TMPFont font = new() { };
        //font.name = "UIFont";
        //font.fontAsset = await Game.Loader.LoadAsync<TMPro.TMP_FontAsset>(AssetAddresses.Res.Module.FGUI_UIFont);
        //FontManager.RegisterFont(font);
    }

    [Event]
    static void EC_GamePreview(EC_GamePreview e)
    {
        {
            bool showExit = false;
            var input = new ESCInput();
            input.esconEsc.started += e =>
            {
                if (showExit)
                    return;
                if (e.ReadValueAsButton())
                {
                    showExit = true;
                    Box.Op_YesOrNo("退出游戏".ToLanx(), "是否退出游戏?".ToLanx(), "确定".ToLanx(), "取消".ToLanx(), () =>
                    {
                        UnityEngine.Application.Quit();
                        showExit = false;
                    },
                    () => showExit = false);
                }
            };
        }
    }
   
    [Event]
    static void EC_QuitGame(EC_QuitGame e)
    {
        try { Game.Close(); } catch (System.Exception ex) { throw ex; }
    }
    [Event]
    static void EC_AcceptedMessage(EC_AcceptedMessage e)
    {
        if (!string.IsNullOrEmpty(e.message.error))
            Box.Tips(e.message.error);
    }
}
