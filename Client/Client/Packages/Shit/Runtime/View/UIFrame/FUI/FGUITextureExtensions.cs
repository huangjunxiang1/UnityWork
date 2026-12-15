#if FairyGUI
using System.Runtime.CompilerServices;
using FairyGUI;
using UnityEngine;

public static class FGUITextureExtensions
{
    sealed class Request { public int version; }
    static readonly ConditionalWeakTable<GLoader, Request> requests = new();

    public static async STask SetTextureAsync(this GLoader target, string address)
    {
        if (target == null || target.isDisposed) return;
        var request = requests.GetValue(target, static _ => new Request());
        int version = ++request.version;
        if (string.IsNullOrEmpty(address))
        {
            target.texture = NTexture.Empty;
            return;
        }

        var owner = Game.Loader;
        var texture = await owner.LoadAsync<Texture>(address);
        if (!texture) return;
        if (target.isDisposed || version != request.version || owner.isDisposed)
        {
            owner.Release(texture);
            return;
        }

        var wrapper = new NTexture(texture) { destroyMethod = DestroyMethod.None };
        wrapper.onRelease += value =>
        {
            value.Dispose();
            owner.Release(texture);
        };
        target.texture = wrapper;
    }
}
#endif
