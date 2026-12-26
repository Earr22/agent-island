using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace AgentIsland;

sealed partial class IslandWindow
{
    bool dragging;
    Point? dragStart;
    Point dragWindowStart;
    UIElement? dragCapture;
    string? snapEdge;
    Border? snapPrompt;
    Popup? snapPopup;
    Rect snapPromptScreenRect;
    void BeginDrag(object sender,MouseButtonEventArgs e)
    {
        if(snapPrompt != null || dragStart!=null) return;
        var surface=(UIElement)sender;
        if(!surface.CaptureMouse())return;
        dragCapture=surface;
        ArmDrag(PointToScreen(e.GetPosition(this)));
        e.Handled=true;
    }
    void ArmDrag(Point screenPoint)
    {
        dragStart=screenPoint;dragWindowStart=new(Left,Top);dragging=false;
        leave.Stop();SnapMotion(); // Finish the morph first, so the island follows the pointer in one piece.
    }
    void ContinueDrag(object sender,System.Windows.Input.MouseEventArgs e)
    {
        if(dragStart==null)return;
        if(e.LeftButton!=MouseButtonState.Pressed){CancelDrag();return;}
        MoveDrag(PointToScreen(e.GetPosition(this)));
        e.Handled=true;
    }
    void MoveDrag(Point screenPoint)
    {
        if(dragStart==null)return;
        var dpi=VisualTreeHelper.GetDpi(this);var physical=screenPoint-dragStart.Value;
        var delta=new Vector(physical.X/dpi.DpiScaleX,physical.Y/dpi.DpiScaleY);
        if(!dragging && Math.Abs(delta.X)<SystemParameters.MinimumHorizontalDragDistance && Math.Abs(delta.Y)<SystemParameters.MinimumVerticalDragDistance)return;
        dragging=true;
        var s=ScreenRect(); Left=Math.Clamp(dragWindowStart.X+delta.X,s.Left-targetRect.Left,s.Right-targetRect.Right); Top=Math.Clamp(dragWindowStart.Y+delta.Y,s.Top-targetRect.Top,s.Bottom-targetRect.Bottom);
    }
    void EndDrag(object sender,MouseButtonEventArgs e)
    {
        if(dragStart==null)return;
        var moved=dragging;
        // Clear state before releasing capture: LostMouseCapture is synchronous.
        dragStart=null;dragging=false;dragCapture=null;
        ((UIElement)sender).ReleaseMouseCapture();e.Handled=true;
        if(moved)FinishDrag();
        else if(sender==notice.Root&&noticeEvent!=null)Jump(backend.TargetOf(noticeEvent));
        else if(sender!=dragGrip)ChangeMode("workspace");
    }
    void CancelDrag()
    {
        if(dragStart==null)return;
        var moved=dragging;var capture=dragCapture;
        dragStart=null;dragging=false;dragCapture=null;capture?.ReleaseMouseCapture();
        if(moved)FinishDrag();
    }
    void FinishDrag()
    {
        var s=ScreenRect(); var visible=new Rect(Left+targetRect.X,Top+targetRect.Y,targetRect.Width,targetRect.Height);
        var distances=new[]{("top",Math.Abs(visible.Top-s.Top)),("bottom",Math.Abs(s.Bottom-visible.Bottom)),("left",Math.Abs(visible.Left-s.Left)),("right",Math.Abs(s.Right-visible.Right))};
        snapEdge=distances.OrderBy(x=>x.Item2).First().Item2<=60?distances.OrderBy(x=>x.Item2).First().Item1:null;
        var p=backend.Settings.Placement;
        p.Mode="free"; p.X=Left; p.Y=Top;
        // Keep the current visual anchor stable before switching to a free placement.
        var center=visible.Left+visible.Width/2; Left=center-CanvasWidth/2; Top=visible.Top-EdgeGap; p.X=Left; p.Y=Top;
        var displayMode=mode;mode=""; ChangeMode(displayMode,false); backend.SaveSettings();
        if(snapEdge!=null) ShowSnapPrompt();
    }
    void ShowSnapPrompt()
    {
        var line=new StackPanel { Orientation=Orientation.Horizontal, Margin=new(16,0,16,0), HorizontalAlignment=HorizontalAlignment.Center, VerticalAlignment=VerticalAlignment.Center }; line.Children.Add(Paint.Text("吸附到边缘？",12,"#E9EDF6"));
        var yes=new Press("吸附",()=>ResolveSnap(true),true){Width=52,Height=28,Padding=new(0),Margin=new(12,0,0,0)}; line.Children.Add(yes); var no=new Press("自由",()=>ResolveSnap(false)){Width=52,Height=28,Padding=new(0),Margin=new(8,0,0,0)};foreach(var b in new[]{yes,no})((TextBlock)b.Child).HorizontalAlignment=HorizontalAlignment.Center; line.Children.Add(no);
        snapPrompt=new Border { Background=Paint.Brush("#14161B"), BorderBrush=Paint.Brush("#33FFFFFF"), BorderThickness=new(1), CornerRadius=new(14), Child=line, Width=260,Height=52 };
        var bounds=ScreenRect();
        var x=Math.Clamp(Left+targetRect.X+targetRect.Width/2-130,bounds.Left+8,bounds.Right-268);
        var y=Top+targetRect.Bottom+8;
        if(y+52>bounds.Bottom-8)y=Top+targetRect.Top-60;
        y=Math.Clamp(y,bounds.Top+8,bounds.Bottom-60);
        snapPromptScreenRect=new(x,y,260,52);
        snapPopup=new Popup{Child=snapPrompt,AllowsTransparency=true,Placement=PlacementMode.AbsolutePoint,HorizontalOffset=x,VerticalOffset=y,StaysOpen=true,IsOpen=true};
    }
    void ResolveSnap(bool accept)
    {
        if(snapPopup!=null){snapPopup.IsOpen=false;snapPopup.Child=null;}snapPopup=null;snapPrompt=null;
        if(accept && snapEdge!=null)
        {
            var s=ScreenRect(); var center=new Point(Left+targetRect.X+targetRect.Width/2,Top+targetRect.Y+targetRect.Height/2);
            var p=backend.Settings.Placement; p.Mode=snapEdge; p.Ratio=Math.Clamp(snapEdge is "left" or "right"?(center.Y-s.Top)/s.Height:(center.X-s.Left)/s.Width,.04,.96); p.X=p.Y=null;
            PositionWindow(); mode=""; ChangeMode("compact",false); backend.SaveSettings();
        }
        snapEdge=null; RestSoon(900);
    }
}
