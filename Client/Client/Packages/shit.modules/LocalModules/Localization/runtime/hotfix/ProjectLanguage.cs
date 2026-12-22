using Event;

internal static class ProjectLanguage
{
    [Event(-100)]
    static void InitLanguage(EC_GamePrepare e) =>
        Localization.Initialize(language => Game.Loader.LoadRaw($"Module_Localization_{language}"));
}
