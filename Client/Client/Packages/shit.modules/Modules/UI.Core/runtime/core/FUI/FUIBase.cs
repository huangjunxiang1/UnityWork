using System;

#if FairyGUI
using FairyGUI;

public abstract class FUIBase : UIBase
{
    public abstract GComponent ui { get; }

    public sealed override STask ShowAsync(bool playAnimation = true)
    {
        if (!Disposed && ui?.parent != null) ui.parent.SetChildIndex(ui, ui.parent.numChildren);
        return base.ShowAsync(playAnimation);
    }

    protected sealed override Action StartAnimation(bool showing, Action done)
    {
        var transition = ui.GetTransition(showing ? "open" : "close");
        bool reverse = !showing && transition == null;
        if (reverse) transition = ui.GetTransition("open");
        if (transition == null) return null;
        transition.Stop(false, false);
        SetAnimationDuration(transition.timeScale > 0
            ? transition.totalDuration / transition.timeScale
            : transition.totalDuration);
        if (reverse) transition.PlayReverse(done.Invoke);
        else transition.Play(done.Invoke);
        return () => transition.Stop(false, false);
    }
}
#endif
