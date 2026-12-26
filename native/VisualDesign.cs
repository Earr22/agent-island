using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace AgentIsland;

// A damped spring. It keeps its velocity when the target moves, so a morph that is
// interrupted turns around smoothly instead of starting over.
sealed class Spring
{
    public double Value, Velocity, Target, Stiffness = 340, Damping = 31;
    public Spring(double value = 0) => Value = Target = value;
    public void Snap(double value) { Value = Target = value; Velocity = 0; }
    public void Snap() { Value = Target; Velocity = 0; }
    // Returns whether it still moves; "still" is less than a tenth of the unit in use.
    public bool Step(double seconds, double unit = 1)
    {
        for (var left = seconds; left > 0; left -= .004)
        {
            var dt = Math.Min(left, .004);
            Velocity += ((Target - Value) * Stiffness - Velocity * Damping) * dt; Value += Velocity * dt;
        }
        if (Math.Abs(Target - Value) >= unit * .1 || Math.Abs(Velocity) >= unit * 3) return true;
        Snap(); return false;
    }
}

static class Paint
{
    public static readonly FontFamily Font = new("Segoe UI, Microsoft YaHei UI");
    public static SolidColorBrush Brush(string color) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)); b.Freeze(); return b; }
    public static LinearGradientBrush Gradient(string start, string end, double angle = 90) { var b = new LinearGradientBrush((Color)ColorConverter.ConvertFromString(start), (Color)ColorConverter.ConvertFromString(end), angle); b.Freeze(); return b; }
    public static TextBlock Text(string text, double size, string color, bool bold = false) => new() { Text = text, FontSize = size, Foreground = Brush(color), FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    // Plenty, running low, nearly gone.
    public static string Level(double remaining) => remaining <= 10 ? "#FF7B72" : remaining <= 25 ? "#FFC46B" : "#8BE3C6";
}

// One limit: its name, what is left, and a bar. Drawn directly, so it costs one element.
sealed class Meter : FrameworkElement
{
    static readonly Typeface Regular = new(Paint.Font, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), Bold = new(Paint.Font, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    static readonly Brush Label = Paint.Brush("#8E99AD"), Note = Paint.Brush("#75809A"), Value = Paint.Brush("#F2F5FB"), Track = Paint.Brush("#1CFFFFFF");
    readonly string name;
    QuotaWindow? window;
    readonly bool detailed;
    double shown = 1;
    string reset = "";
    // Detailed adds when the limit starts over.
    public Meter(string name, bool detailed = false, double width = 66) { this.name = name; this.detailed = detailed; Width = width; Height = detailed ? 41 : 26; }
    public string ResetText => reset;
    public string Reading => window == null ? "—" : window.Reset ? "已重置" : $"{window.RemainingPercent:0.#}%";
    public void Show(QuotaWindow? next)
    {
        var text = detailed && next is { ResetsAt: { } at, Reset: false } ? "↻ " + When(at) : "";
        if (window == next && reset == text) return; window = next; reset = text; InvalidateVisual();
    }
    static readonly string[] Days = { "周日", "周一", "周二", "周三", "周四", "周五", "周六" };
    public static string When(double unix)
    {
        var at = DateTimeOffset.FromUnixTimeSeconds((long)unix).ToLocalTime(); var days = (at.Date - DateTime.Now.Date).Days;
        return (days == 0 ? "" : days == 1 ? "明天 " : days < 7 ? Days[(int)at.DayOfWeek] + " " : at.ToString("M-d ", CultureInfo.InvariantCulture)) + at.ToString("HH:mm", CultureInfo.InvariantCulture);
    }
    // The bar grows with the card it is on.
    public double Shown { set { if (Math.Abs(shown - value) < .004) return; shown = value; InvalidateVisual(); } }
    protected override void OnRender(DrawingContext context)
    {
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        FormattedText Line(string text, Typeface face, double size, Brush brush) => new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size, brush, null, TextFormattingMode.Display, dpi);
        var label = Line(name, Regular, 10.5, Label); var value = Line(Reading, Bold, window?.Reset == true ? 11 : Width < 60 ? 12 : 13, Value);
        context.DrawText(value, new(Math.Round(ActualWidth - value.Width), window?.Reset == true ? 2 : Width < 60 ? 1 : 0));
        context.DrawText(label, new(0, 3));
        context.DrawRoundedRectangle(Track, null, new Rect(0, 21, ActualWidth, 3), 1.5, 1.5);
        if (reset.Length > 0) context.DrawText(Line(reset, Regular, 10, Note), new(0, 28));
        if (window == null) return;
        var part = window.Reset ? 1 : window.RemainingPercent / 100;
        var width = Math.Max(0, ActualWidth * part * shown);
        if (width > 0) context.DrawRoundedRectangle(Paint.Brush(Paint.Level(window.Reset ? 100 : window.RemainingPercent)), null, new Rect(0, 21, Math.Max(3, width), 3), 1.5, 1.5);
    }
}

sealed class PixelCompanion : Grid
{
    readonly DrawingGroup body=new();
    readonly DrawingGroup openEyes=new(),closedEyes=new(),leftPaw=new(),rightPaw=new(),tail=new();
    readonly ScaleTransform blink=new(1,1,8,8);
    readonly TranslateTransform glance=new(),leftStep=new(),rightStep=new();
    readonly RotateTransform tailWag=new(0,14,8),rightSlap=new(0,14,12);
    readonly ScaleTransform squash=new();
    readonly RotateTransform lean=new();
    readonly TranslateTransform bounce=new();
    readonly Image creature;
    readonly TextBlock sleep;
    readonly Rectangle impact;
    string state="";
    public bool IsAnimating {get;private set;}
    public bool HasActiveClocks=>bounce.HasAnimatedProperties||squash.HasAnimatedProperties||lean.HasAnimatedProperties||blink.HasAnimatedProperties||glance.HasAnimatedProperties||leftStep.HasAnimatedProperties||rightStep.HasAnimatedProperties||tailWag.HasAnimatedProperties||rightSlap.HasAnimatedProperties||impact.HasAnimatedProperties||sleep.HasAnimatedProperties||openEyes.HasAnimatedProperties||closedEyes.HasAnimatedProperties;
    public PixelCompanion(double size=1)
    {
        Width=28;Height=26;IsHitTestVisible=false;if(size!=1)LayoutTransform=new ScaleTransform(size,size);
        var ground=new Ellipse{Width=19,Height=2.6,Fill=Paint.Brush("#3B4560"),Opacity=.6,VerticalAlignment=VerticalAlignment.Bottom,Margin=new(0,0,0,.6)};Children.Add(ground);
        void Rect(DrawingGroup g,double x,double y,double w,double h,string color,double radius=0)=>g.Children.Add(new GeometryDrawing(Paint.Brush(color),null,new RectangleGeometry(new Rect(x,y,w,h),radius,radius)));
        Rect(body,4,4,12,11,"#79DCC7",5);Rect(body,1,5,12,10,"#A18FFF",5);Rect(body,2,2,12,12,"#91AAFF",5);
        Rect(leftPaw,0,12,4,3,"#879FF2",1.5);Rect(rightPaw,12,12,4,3,"#75D2BD",1.5);Rect(tail,14,6,3,3,"#7ADBC3",1.5);
        leftPaw.Transform=leftStep;var pawTransforms=new TransformGroup();pawTransforms.Children.Add(rightStep);pawTransforms.Children.Add(rightSlap);rightPaw.Transform=pawTransforms;tail.Transform=tailWag;body.Children.Add(leftPaw);body.Children.Add(rightPaw);body.Children.Add(tail);
        Rect(openEyes,5,7,2,2,"#0A1220",.8);Rect(openEyes,10,7,2,2,"#0A1220",.8);Rect(openEyes,8,10,2,1,"#A6091018",.5);
        Rect(closedEyes,4.5,8,3,1,"#111A2C",.5);Rect(closedEyes,10,8,3,1,"#111A2C",.5);
        var eyeTransforms=new TransformGroup();eyeTransforms.Children.Add(blink);eyeTransforms.Children.Add(glance);openEyes.Transform=eyeTransforms;body.Children.Add(openEyes);body.Children.Add(closedEyes);
        var transforms=new TransformGroup();transforms.Children.Add(squash);transforms.Children.Add(lean);transforms.Children.Add(bounce);
        creature=new Image{Source=new DrawingImage(body),Width=21,Height=16.5,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Bottom,Margin=new(0,0,0,2),RenderTransform=transforms,RenderTransformOrigin=new(.5,1)};
        RenderOptions.SetBitmapScalingMode(creature,BitmapScalingMode.NearestNeighbor);Children.Add(creature);
        sleep=new TextBlock{Text="z",FontFamily=Paint.Font,FontWeight=FontWeights.SemiBold,FontSize=7,Foreground=Paint.Brush("#8691AB"),HorizontalAlignment=HorizontalAlignment.Right,Margin=new(0,3,1,0),Opacity=0};TextOptions.SetTextFormattingMode(sleep,TextFormattingMode.Ideal);Children.Add(sleep);
        impact=new Rectangle{Width=2,Height=2,Fill=Paint.Brush("#FFC76D"),HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Bottom,Margin=new(0,0,1,3),Opacity=0};Children.Add(impact);
        SetState("idle",false);
    }
    public void SetState(string next,bool moving)
    {
        var key=next+":"+moving;if(state==key)return;state=key;IsAnimating=moving;
        foreach(var property in new[]{TranslateTransform.YProperty,TranslateTransform.XProperty})bounce.BeginAnimation(property,null);
        lean.BeginAnimation(RotateTransform.AngleProperty,null);squash.BeginAnimation(ScaleTransform.ScaleYProperty,null);squash.BeginAnimation(ScaleTransform.ScaleXProperty,null);impact.BeginAnimation(OpacityProperty,null);
        blink.BeginAnimation(ScaleTransform.ScaleYProperty,null);glance.BeginAnimation(TranslateTransform.XProperty,null);leftStep.BeginAnimation(TranslateTransform.YProperty,null);rightStep.BeginAnimation(TranslateTransform.YProperty,null);tailWag.BeginAnimation(RotateTransform.AngleProperty,null);rightSlap.BeginAnimation(RotateTransform.AngleProperty,null);sleep.BeginAnimation(OpacityProperty,null);
        openEyes.BeginAnimation(DrawingGroup.OpacityProperty,null);closedEyes.BeginAnimation(DrawingGroup.OpacityProperty,null);
        blink.ScaleY=1;glance.X=0;leftStep.Y=rightStep.Y=0;tailWag.Angle=rightSlap.Angle=0;
        bounce.X=bounce.Y=0;lean.Angle=0;squash.ScaleX=next=="idle"?1.08:1;squash.ScaleY=next=="idle"?.58:1;
        openEyes.Opacity=next=="idle"?0:1;closedEyes.Opacity=next=="idle"?1:0;sleep.Opacity=next=="idle"?.65:0;impact.Opacity=next=="waiting"?.7:0;
        if(!moving)return;
        if(next=="idle")
        {
            squash.BeginAnimation(ScaleTransform.ScaleYProperty,Loop(.58,.64,2800));sleep.BeginAnimation(OpacityProperty,Loop(.25,.7,2400));return;
        }
        var cycle=next=="waiting"?1000:1600;
        bounce.BeginAnimation(TranslateTransform.YProperty,Sequence(cycle,(0,0),(.14,-4),(.27,0),(.43,-2),(.58,0),(.82,0),(1,0)));
        squash.BeginAnimation(ScaleTransform.ScaleYProperty,Sequence(cycle,(0,1),(.12,1.08),(.27,.87),(.42,1.04),(.58,.93),(1,1)));
        lean.BeginAnimation(RotateTransform.AngleProperty,Sequence(cycle,(0,0),(.18,-6),(.35,5),(.6,-3),(1,0)));
        tailWag.BeginAnimation(RotateTransform.AngleProperty,Loop(-8,22,600));
        blink.BeginAnimation(ScaleTransform.ScaleYProperty,Sequence(5200,(0,1),(.74,1),(.76,.05),(.79,1),(1,1)));
        glance.BeginAnimation(TranslateTransform.XProperty,Sequence(6400,(0,0),(.23,.6),(.48,-.6),(.7,0),(1,0)));
        if(next=="waiting")
        {
            rightSlap.BeginAnimation(RotateTransform.AngleProperty,Sequence(1000,(0,-10),(.12,-38),(.22,22),(.35,-30),(.45,15),(.6,0),(1,-10)));
            impact.BeginAnimation(OpacityProperty,Sequence(1000,(0,0),(.2,.1),(.23,.9),(.3,0),(.45,.8),(.55,0),(1,0)));
        }
        else {leftStep.BeginAnimation(TranslateTransform.YProperty,Loop(-1,1,260));rightStep.BeginAnimation(TranslateTransform.YProperty,Loop(1,-1,260));}
    }
    public void Peek()
    {
        if(state!="idle:True")return;
        DoubleAnimationUsingKeyFrames Once(params (double t,double value)[] frames){var a=Sequence(1400,frames);a.RepeatBehavior=new RepeatBehavior(1);a.FillBehavior=FillBehavior.Stop;return a;}
        var wake=Once((0,.58),(.2,1),(.72,1),(1,.58));wake.Completed+=(_,_)=>{if(state=="idle:True"){state="";SetState("idle",true);}};
        squash.BeginAnimation(ScaleTransform.ScaleYProperty,wake);
        openEyes.BeginAnimation(DrawingGroup.OpacityProperty,Once((0,0),(.2,1),(.72,1),(1,0)));closedEyes.BeginAnimation(DrawingGroup.OpacityProperty,Once((0,1),(.2,0),(.72,0),(1,1)));
    }
    static DoubleAnimation Loop(double from,double to,int milliseconds){var a=new DoubleAnimation(from,to,TimeSpan.FromMilliseconds(milliseconds)){AutoReverse=true,RepeatBehavior=RepeatBehavior.Forever,EasingFunction=new SineEase()};Timeline.SetDesiredFrameRate(a,30);return a;}
    static DoubleAnimationUsingKeyFrames Sequence(int milliseconds,params (double t,double value)[] frames)
    {
        var a=new DoubleAnimationUsingKeyFrames{Duration=TimeSpan.FromMilliseconds(milliseconds),RepeatBehavior=RepeatBehavior.Forever};
        foreach(var frame in frames)a.KeyFrames.Add(new SplineDoubleKeyFrame(frame.value,KeyTime.FromPercent(frame.t),new KeySpline(.4,0,.6,1)));Timeline.SetDesiredFrameRate(a,30);return a;
    }
}
