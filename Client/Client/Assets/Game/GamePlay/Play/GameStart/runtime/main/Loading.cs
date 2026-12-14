using FairyGUI;
using Newtonsoft.Json;
using System;
using UnityEngine;
using UnityEngine.Networking;
using YooAsset;

public class Loading
{
    UIPackage package;
    GComponent ui;
    public GProgressBar bar;
    public GTextField text;
    public async void Enter()
    {
        HotFixLauncher.PrepareMetadata();
        package = UIPackage.AddPackage("Loader/Loader");
        ui = package.CreateObject("Loading").asCom;
        GRoot.inst.AddChild(ui);
        ui.MakeFullScreen();
        ui.AddRelation(GRoot.inst, RelationType.Size);

        bar = ui.GetChild("_loadingBar").asProgress;
        bar.value = 0;
        text = ui.GetChild("_Text").asTextField;
        this.ui.GetChild("_yes").onClick.Add(Application.Quit);

        if (!Application.isEditor & (GameStart.Inst.playMode == EPlayMode.HostPlayMode || GameStart.Inst.playMode == EPlayMode.WebPlayMode))
        {
            using UnityWebRequest www = UnityWebRequest.Get($"{GameStart.Inst.resUrl.TrimEnd('/')}/main.json");
            await www.SendWebRequest().AsTask();
            if (!string.IsNullOrEmpty(www.error))
            {
                Debug.LogError(www.error);
                this.ShowError(www.error);
                return;
            }
            MainJson main = null;
            try { main = JsonConvert.DeserializeObject<MainJson>(www.downloadHandler.text); }
            catch (Exception) { }
            if (main == null)
            {
                this.ShowError($"download this [{www.downloadHandler.text}]");
                return;
            }
            if (!main.open)
            {
                this.ShowError(main.text);
                return;
            }
            if (new Version(Application.version) < new Version(main.app))
            {
                this.ShowError($"app {Application.version} < {main.app}");
                return;
            }
        }

        try
        {
            await AssetPackages.Initialize(GameStart.Inst.playMode, GameStart.Inst.resUrl, ReportProgress);
        }
        catch (Exception error)
        {
            ShowError(error.Message);
            return;
        }
        SLoader.DefaultPackage = AssetPackages.Res;
        text.text = "success";
        Dispose();
        HotFixLauncher.Start();
    }

    private void ReportProgress(string message, float? progress)
    {
        text.text = message;
        if (!progress.HasValue) return;
        bar.max = 10000;
        bar.value = progress.Value * bar.max;
    }
    public void Dispose()
    {
        ui.Dispose();
        UIPackage.RemovePackage(package.id);
    }
    public void ShowError(string error)
    {
        this.ui.GetController("c1").selectedIndex = 1;
        this.ui.GetChild("_error").text = error;
    }
    class MainJson
    {
        public bool open;
        public string text;
        public string app;
    }
}
