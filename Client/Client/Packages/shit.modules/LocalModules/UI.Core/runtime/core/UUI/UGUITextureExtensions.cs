#if UGUI
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.UI;

public static class UGUITextureExtensions
{
    sealed class Request
    {
        public int version;
        SLoader owner;
        Texture current;

        public Request(RawImage image)
        {
#if UNITY_2022_2_OR_NEWER
            image.destroyCancellationToken.Register(Clear);
#endif
        }

#if !UNITY_2022_2_OR_NEWER
        RawImage target;
        void CheckTarget()
        {
            if (!target) Clear();
        }
#endif

        public void Clear()
        {
#if !UNITY_2022_2_OR_NEWER
            Canvas.willRenderCanvases -= CheckTarget;
            target = null;
#endif
            version++;
            if (current) owner.Release(current);
            current = null;
            owner = null;
        }

        public void Bind(RawImage image, SLoader loader, Texture texture)
        {
            image.texture = texture;
            Clear();
            owner = loader;
            current = texture;
#if !UNITY_2022_2_OR_NEWER
            target = image;
            Canvas.willRenderCanvases += CheckTarget;
#endif
        }
    }

    static readonly ConditionalWeakTable<RawImage, Request> requests = new();

    public static async STask SetTextureAsync(this RawImage target, string address)
    {
        if (!target) return;
        var request = requests.GetValue(target, static image => new Request(image));
        int version = ++request.version;
        if (string.IsNullOrEmpty(address))
        {
            target.texture = null;
            request.Clear();
            return;
        }

        var owner = Game.Loader;
        var texture = await owner.LoadAsync<Texture>(address);
        if (!texture) return;
        if (!target || version != request.version || owner.isDisposed)
        {
            owner.Release(texture);
            return;
        }
        request.Bind(target, owner, texture);
    }
}
#endif
