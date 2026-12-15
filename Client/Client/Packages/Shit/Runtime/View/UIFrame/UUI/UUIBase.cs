using System;
using UnityEngine;

#if UGUI
public abstract class UUIBase : UIBase
{
    public abstract Canvas Canvas { get; }
    public abstract RectTransform ui { get; }
    public sealed override int sortOrder
    {
        get { return this.Canvas.sortingOrder; }
        set { this.Canvas.sortingOrder = value; }
    }
    public sealed override bool isShow
    {
        get { return base.isShow; }
        set
        {
            base.isShow = value;
            if (this.ui)
                this.ui.gameObject.SetActive(value);
        }
    }

    protected sealed override Action StartAnimation(bool showing, Action done)
    {
        var animation = ui.GetComponent<Animation>();
        if (!animation) return null;
        animation.Stop();
        string clip = showing ? "open" : "close";
        if (!animation.GetClip(clip) || !animation.Play(clip))
        {
            if (showing || !animation.GetClip("open")) return null;
            clip = "open";
            animation.Rewind(clip);
        }
        var timer = Game.Timer;
        float duration = animation[clip].length + 0.1f;
        SetAnimationDuration(duration);
        timer.Add(duration, 1, done);
        return () =>
        {
            timer.Remove(done);
            if (animation) animation.Stop();
        };
    }


    public override void Dispose()
    {
        //ui不做池管理
        if (this.ui)
        {
            if (this.uiStates == UIStatus.Success)
                HideForDispose(() => { if (this.ui) SLoader.ReleaseOrDestroy(this.ui.gameObject); });
            else
                SLoader.ReleaseOrDestroy(this.ui.gameObject);
        }
        base.Dispose();
    }
}
#endif
