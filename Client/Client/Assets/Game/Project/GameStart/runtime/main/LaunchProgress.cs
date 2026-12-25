using UnityEngine;
using UnityEngine.UIElements;

public sealed class LaunchProgress : VisualElement
{
    readonly VisualElement fill = new VisualElement();
    readonly IVisualElementScheduledItem motion;

    public LaunchProgress(bool light = false)
    {
        style.height = 5;
        style.backgroundColor = (Color)new Color32(222, 235, 255, 56);
        style.overflow = Overflow.Hidden;
        style.borderTopLeftRadius = style.borderTopRightRadius =
            style.borderBottomLeftRadius = style.borderBottomRightRadius = 3;
        fill.style.height = Length.Percent(100);
        fill.style.backgroundColor = (Color)new Color32(133, 237, 255, 255);
        if (light)
        {
            style.backgroundColor = (Color)new Color32(130, 163, 201, 85);
            fill.style.backgroundColor = (Color)new Color32(255, 207, 128, 255);
            style.height = 4;
        }
        Add(fill);
        motion = schedule.Execute(() =>
            fill.style.left = Length.Percent(35 + 35*Mathf.Sin(Time.unscaledTime*2.6f))).Every(16);
        Show(null);
    }

    public void Show(float? fraction)
    {
        if (fraction.HasValue)
        {
            motion.Pause();
            fill.style.left = 0;
            fill.style.width = Length.Percent(100*Mathf.Clamp01(fraction.Value));
        }
        else
        {
            fill.style.width = Length.Percent(30);
            motion.Resume();
        }
    }
}
