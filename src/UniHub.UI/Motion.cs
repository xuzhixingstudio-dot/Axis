using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media.Animation;

namespace UniHub.UI;

/// <summary>
/// Compositor springs. They run off the UI thread and never trigger layout. In competitive mode, or when Windows has animations
/// switched off, every call lands on its final value at once and no animation object is created.
/// </summary>
internal static class Motion
{
    static readonly Windows.UI.ViewManagement.UISettings Preferences = new();
    public static bool Competitive { get; set; }
    public static bool Quiet => Competitive || !Preferences.AnimationsEnabled;

    // One route to a visual for every element. Mixing it with the UIElement.Translation family would throw.
    static Visual Of(UIElement e) => ElementCompositionPreview.GetElementVisual(e);

    static SpringVector3NaturalMotionAnimation To(Visual v, Vector3 value, Spring spring)
    {
        var a = v.Compositor.CreateSpringVector3Animation();
        a.DampingRatio = (float)spring.Damping;
        a.Period = TimeSpan.FromMilliseconds(spring.PeriodMs);
        a.FinalValue = value;
        return a;
    }
    static SpringScalarNaturalMotionAnimation To(Visual v, float value, Spring spring)
    {
        var a = v.Compositor.CreateSpringScalarAnimation();
        a.DampingRatio = (float)spring.Damping;
        a.Period = TimeSpan.FromMilliseconds(spring.PeriodMs);
        a.FinalValue = value;
        return a;
    }

    /// <summary>Call once before the element is moved.</summary>
    public static void Movable(UIElement e)
    {
        ElementCompositionPreview.SetIsTranslationEnabled(e, true);
        Of(e).Properties.InsertVector3("Translation", Vector3.Zero);
    }

    /// <summary>Offset from the layout position. The caller marks the element <see cref="Movable"/> first.</summary>
    public static void Move(UIElement e, double x, double y, Spring? spring = null)
    {
        var v = Of(e);
        var target = new Vector3((float)x, (float)y, 0);
        if (spring is { } s && !Quiet) { v.StartAnimation("Translation", To(v, target, s)); return; }
        v.StopAnimation("Translation");
        v.Properties.InsertVector3("Translation", target);
    }

    public static void Scale(Element e, double scale, Spring spring)
    {
        var v = Of(e);
        v.CenterPoint = new((float)(e.ActualWidth / 2), (float)(e.ActualHeight / 2), 0);
        var target = new Vector3((float)scale, (float)scale, 1);
        if (Quiet) { v.StopAnimation("Scale"); v.Scale = target; }
        else v.StartAnimation("Scale", To(v, target, spring));
    }

    public static void Press(Element e, bool down)
    {
        // Without motion the fill change alone carries the feedback.
        if (Quiet && down) return;
        Scale(e, down ? MotionSpec.ScaleWhenPressed(e.ActualWidth) : 1, MotionSpec.Press);
    }

    /// <summary>Shows only the part of a bar between two insets. A slider fill grows this way without a layout pass.</summary>
    public static void Clip(UIElement e, double left, double top, double right, double bottom, Spring? spring = null)
    {
        var v = Of(e);
        if (v.Clip is not InsetClip clip) v.Clip = clip = v.Compositor.CreateInsetClip();
        void Set(string side, double value, Action<float> assign)
        {
            float target = (float)Math.Max(0, value);
            if (spring is { } s && !Quiet) { clip.StartAnimation(side, To(v, target, s)); return; }
            clip.StopAnimation(side);
            assign(target);
        }
        Set("LeftInset", left, x => clip.LeftInset = x);
        Set("TopInset", top, x => clip.TopInset = x);
        Set("RightInset", right, x => clip.RightInset = x);
        Set("BottomInset", bottom, x => clip.BottomInset = x);
    }

    /// <summary>Element opacity through the compositor. Do not use on an element whose XAML Opacity changes.</summary>
    public static void Fade(UIElement e, double to, double ms = MotionSpec.FadeMs)
    {
        var v = Of(e);
        if (Quiet) { v.StopAnimation("Opacity"); v.Opacity = (float)to; return; }
        var a = v.Compositor.CreateScalarKeyFrameAnimation();
        a.Duration = TimeSpan.FromMilliseconds(ms);
        a.InsertKeyFrame(1, (float)to);
        v.StartAnimation("Opacity", a);
    }

    /// <summary>New content settles into place: a short rise and a fade.</summary>
    public static void Enter(UIElement e, double rise = 10, Spring? spring = null)
    {
        if (Quiet) return;
        Movable(e);
        var v = Of(e);
        v.Opacity = 0;
        Move(e, 0, rise);
        Move(e, 0, 0, spring ?? MotionSpec.Chassis);
        Fade(e, 1);
    }

    // ---- Product photograph, from the workbench to the focus page ----

    const string Flight = "product";
    /// <summary>Remembers where the photograph is now. The page that holds it can be taken down right afterwards.</summary>
    public static bool TakeOff(UIElement from)
    {
        if (Quiet) return false;
        var service = ConnectedAnimationService.GetForCurrentView();
        service.PrepareToAnimate(Flight, from).Configuration = new GravityConnectedAnimationConfiguration { IsShadowEnabled = false };
        return true;
    }
    /// <summary>Flies it to its new place as soon as that has been laid out.</summary>
    public static void Land(Element to)
    {
        void Start(object sender, RoutedEventArgs e)
        {
            to.Loaded -= Start;
            ConnectedAnimationService.GetForCurrentView().GetAnimation(Flight)?.TryStart(to);
        }
        if (to.IsLoaded) Start(to, new()); else to.Loaded += Start;
    }
    public static void Abort() => ConnectedAnimationService.GetForCurrentView().GetAnimation(Flight)?.Cancel();

    public static void Tint(SolidColorBrush brush, string color, double ms = MotionSpec.FadeMs)
    {
        var to = ColorOf(color);
        if (Quiet || brush.Color == to) { brush.Color = to; return; }
        var a = new ColorAnimation { To = to, Duration = new(TimeSpan.FromMilliseconds(ms)) };
        Storyboard.SetTarget(a, brush);
        Storyboard.SetTargetProperty(a, "Color");
        var board = new Storyboard { Children = { a } };
        // Hand the final value back to the brush, so a later direct assignment is not hidden by a finished animation.
        board.Completed += (_, _) => { brush.Color = to; board.Stop(); };
        board.Begin();
    }
}
