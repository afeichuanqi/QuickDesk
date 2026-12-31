using System.Windows.Media.Animation;

namespace QuickDesk;
partial class Shell
{
    DoubleAnimation? dockSlide;
    DockSide slideSide;
    bool hiding;
    bool IsShowing=>IsVisible&&!hiding;

    DockSide SlideSide(DockSide sides)
    {
        if(slideSide!=DockSide.None&&sides.HasFlag(slideSide))return slideSide;
        if(sides.HasFlag(DockSide.Left))return DockSide.Left;
        if(sides.HasFlag(DockSide.Right))return DockSide.Right;
        if(sides.HasFlag(DockSide.Top))return DockSide.Top;
        return sides&DockSide.Bottom;
    }

    void SlideDock(DockSide side,bool reveal)
    {
        if(side==DockSide.None)
        {
            StopDockSlide();
            if(!reveal)Hide();
            return;
        }

        // Reverse from the current position if the pointer comes back during a slide.
        if(dockSlide!=null)side=slideSide;
        bool horizontal=side is DockSide.Left or DockSide.Right;
        double size=horizontal?surface.ActualWidth:surface.ActualHeight;
        if(size<=0)size=horizontal?Width:Height;
        double offscreen=side is DockSide.Left or DockSide.Top?-size:size;
        var axis=horizontal?TranslateTransform.XProperty:TranslateTransform.YProperty;
        double from=IsVisible?(double)dockOffset.GetValue(axis):offscreen;
        double to=reveal?0:offscreen;

        StopDockSlide();
        slideSide=side;
        hiding=!reveal;
        dockOffset.SetValue(axis,from);
        double duration=Math.Max(45,(reveal?150:125)*Math.Abs(to-from)/size);
        var animation=new DoubleAnimation(from,to,TimeSpan.FromMilliseconds(duration))
        {
            EasingFunction=new CubicEase{EasingMode=reveal?EasingMode.EaseOut:EasingMode.EaseIn}
        };
        dockSlide=animation;
        animation.Completed+=(_,_)=>{
            if(dockSlide!=animation)return;
            if(!reveal)Hide();
            StopDockSlide();
        };
        dockOffset.BeginAnimation(axis,animation);
    }

    void StopDockSlide()
    {
        if(dockSlide==null)return;
        dockSlide=null;
        hiding=false;
        dockOffset.BeginAnimation(TranslateTransform.XProperty,null);
        dockOffset.BeginAnimation(TranslateTransform.YProperty,null);
        dockOffset.X=dockOffset.Y=0;
    }
}
