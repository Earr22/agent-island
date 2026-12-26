using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace AgentIsland;

// Marketing captures use the real WPF visual tree with synthetic fixtures only.
// No desktop capture, session scanning, clipboard access, notifications or HTTP listener.
sealed partial class IslandWindow
{
    readonly bool showcase;
    const int ShowcaseWidth=1200, ShowcaseHeight=720, ShowcaseFps=12;
    const double ShowcaseRoom=364, ShowcaseScale=380/ShowcaseRoom; // how much of the canvas is shown, and how large

    async Task RunShowcase()
    {
        try
        {
            if(!diagnostic || backend.Api.Port!=0 || backend.Settings.CaptureWindowsNotifications)
                throw new InvalidOperationException("Showcase must run with isolated, offline diagnostics.");
            var framesPath=Path.Combine(Diagnostics.OutputPath,"frames");
            Directory.CreateDirectory(framesPath);
            UpdateViews();ChangeMode("compact",false);
            int frame=0;
            async Task Scene(string titleZh,string titleEn,string subtitleZh,string subtitleEn,double duration,Action action,string? screenshot=null)
            {
                action();UpdateViews();
                var frameCount=(int)Math.Round(duration*ShowcaseFps);
                for(int index=0;index<frameCount;index++)
                {
                    await Task.Delay(1000/ShowcaseFps);
                    await Dispatcher.InvokeAsync(()=>{},DispatcherPriority.Render);
                    RenderShowcase(titleZh,titleEn,subtitleZh,subtitleEn,Path.Combine(framesPath,$"frame-{frame++:0000}.png"));
                    if(screenshot!=null && index==Math.Min(frameCount-1,ShowcaseFps))
                        RenderShowcase(titleZh,titleEn,subtitleZh,subtitleEn,Path.Combine(Diagnostics.OutputPath,screenshot+".png"));
                }
            }
            await Scene("让 AI 工作状态一直看得见", "Your AI work, always in sight.",
                "Windows 灵动岛，悬停即可展开。", "A compact Dynamic Island for Windows. Hover to see more.",2,()=>{},"compact");
            await Scene("只显示正在运行的 Agent", "Only the agents running right now.",
                "谁在工作、在做什么、还剩多少额度，一眼看完。", "Who is working, on what, and what is left of each limit.",3,()=>{backend.Pretend(new("one","网站改版","调整首页在窄屏上的排版","working",DateTime.UtcNow.AddMinutes(-12.2)),new("two","数据整理","合并三张表并核对重复项","working",DateTime.UtcNow.AddMinutes(-3.1)));ChangeMode("hover");},"quota");
            await Scene("任务完成，马上知道", "Know the moment a task is done.",
                "点一下提醒，直接回到对应的应用。", "Click a notice to jump straight to its app.",3,()=>
            {
                var e=backend.Publish(new JsonObject{["source"]="claude",["type"]="success",["title"]="任务完成",["message"]="演示提醒 · 更新说明已生成，返回应用查看结果",["silent"]=true,["context"]=new JsonObject{["seconds"]=760}});
                noticeEvent=e;FillNotice(e);ChangeMode("notice");
            },"notice");
            Decision? decision=null;bool decisionCardRendered=false;
            await Scene("在灵动岛上处理 Claude Code 授权", "Approve a Claude Code request from the island.",
                "需配置 Claude Code 权限 Hook；图中请求为模拟数据。", "Requires the Claude Code permission hook. This request is simulated.",3,()=>
            {
                backend.Pretend(); // the panel has to fit the picture
                decision=backend.Ask(new JsonObject{["source"]="claude",["title"]="运行组件测试需要授权",["message"]="演示请求 · npm test",["silent"]=true});
                ChangeMode("workspace");
            },"decision");
            await Scene("你的选择会返回 Agent", "Your choice goes back to the agent.",
                "演示通过界面的实际“允许”按钮回答模拟请求。", "The demo answers the simulated request through the real Allow button.",1,()=>
            {
                var buttons=Presses(workspaceCards).ToArray();
                var allow=buttons.SingleOrDefault(b=>b.Label=="允许");
                decisionCardRendered=allow!=null && buttons.Any(b=>b.Label=="拒绝");
                if(decision==null || !decisionCardRendered)throw new InvalidOperationException("Demo decision card was not rendered.");
                allow!.Invoke();
                if(decision.Status!="answered" || decision.Choice!="allow")throw new InvalidOperationException("Demo UI response did not reach the decision handler.");
            });
            await Scene("额度和重置时间都在这里", "Limits and reset times in one place.",
                "展开面板保留最近的提醒，随时回看。", "The panel keeps recent notices for later.",2,()=>ChangeMode("workspace"),"work");
            await Scene("不需要时收起，需要时展开", "Small when you do not need it.",
                "静止时只剩一条细线，不占用 CPU。", "At rest it is a thin line that uses no CPU.",1,()=>ChangeMode("hidden"));
            Json.AtomicWrite(Path.Combine(Diagnostics.OutputPath,"showcase-manifest.json"),new
            {
                syntheticData=true,desktopCaptured=false,sessionMonitoring=false,clipboardRead=false,
                windowsNotificationsRead=false,httpListenerStarted=backend.Api.Port!=0,
                decisionCardRendered,decisionAnswered=decision?.Status=="answered",frameCount=frame,fps=ShowcaseFps,
                width=ShowcaseWidth,height=ShowcaseHeight,durationSeconds=(double)frame/ShowcaseFps,
                bilingualCaptions=true,captionLanguages=new[]{"zh-CN","en"},uiLanguage="zh-CN"
            });
        }
        catch(Exception ex){Diagnostics.Log("showcase",ex.ToString());Environment.ExitCode=1;}
        finally{Close();}
    }

    void RenderShowcase(string titleZh,string titleEn,string subtitleZh,string subtitleEn,string output)
    {
        UpdateLayout();
        var drawing=new DrawingVisual();
        using(var context=drawing.RenderOpen())
        {
            context.DrawRectangle(Paint.Gradient("#172338","#070B12",115),null,new Rect(0,0,ShowcaseWidth,ShowcaseHeight));
            context.DrawRoundedRectangle(Paint.Brush("#203147"),null,new Rect(52,36,5,23),2,2);
            Label("Agent Island · 灵动岛",24,"#F3F6FC",new(71,30),true);
            Label("WINDOWS · 本地优先 / LOCAL-FIRST",12,"#95A6BF",new(891,38));
            Label(titleZh,29,"#F3F6FC",new(52,86),true);
            Label(titleEn,24,"#CCD8ED",new(52,131),true);
            Label(subtitleZh,16,"#A6B6CE",new(52,176));
            Label(subtitleEn,15,"#A6B6CE",new(52,205));
            context.PushTransform(new TranslateTransform((ShowcaseWidth-CanvasWidth*ShowcaseScale)/2,238));
            context.PushTransform(new ScaleTransform(ShowcaseScale,ShowcaseScale));
            if(targetRect.Bottom>ShowcaseRoom)throw new InvalidOperationException("Showcase card is cut off.");
            var visual=new VisualBrush(canvas){ViewboxUnits=BrushMappingMode.Absolute,Viewbox=new Rect(0,0,CanvasWidth,ShowcaseRoom),Stretch=Stretch.Fill};
            context.DrawRectangle(visual,null,new Rect(0,0,CanvasWidth,ShowcaseRoom));
            context.Pop();context.Pop();
            Label("真实中文界面 · 模拟任务与额度 / Actual Chinese UI · Simulated tasks & quotas",12,"#95A6BF",new(52,624));
            context.DrawLine(new Pen(Paint.Brush("#24344A"),1),new(52,651),new(1148,651));
            Label("工作中 Working · 空闲 Idle · 任务完成 Done · 允许 Allow · 拒绝 Deny",12,"#95A6BF",new(52,676));
            Label("github.com/Earr22/agent-island",12,"#95A6BF",new(919,676));
            void Label(string text,double size,string color,Point point,bool bold=false)
            {
                var font=new Typeface(new FontFamily("Segoe UI, Microsoft YaHei UI"),FontStyles.Normal,bold?FontWeights.SemiBold:FontWeights.Normal,FontStretches.Normal);
                var formatted=new FormattedText(text,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,font,size,Paint.Brush(color),1);
                if(formatted.WidthIncludingTrailingWhitespace>ShowcaseWidth-52-point.X)
                    throw new InvalidOperationException("Showcase caption exceeds its layout bounds.");
                context.DrawText(formatted,point);
            }
        }
        var bitmap=new RenderTargetBitmap(ShowcaseWidth,ShowcaseHeight,96,96,PixelFormats.Pbgra32);bitmap.Render(drawing);
        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream=File.Create(output);encoder.Save(stream);
    }
}
