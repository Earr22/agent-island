using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;

namespace AgentIsland;

static class Diagnostics
{
    public static bool ManualUi;
    public static string OutputPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"AgentIslandNative","diagnostics");
    static readonly object gate=new();
    public static void Log(string area,string message) { try { lock(gate){Directory.CreateDirectory(OutputPath);File.AppendAllText(Path.Combine(OutputPath,"native.log"),$"{Json.Now} [{area}] {message}\n");} } catch { } }
}
static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        bool showcase=args.Contains("--render-showcase");
        bool diagnostic=args.Contains("--diagnose") || showcase;
        Diagnostics.ManualUi=diagnostic&&args.Contains("--manual-ui");
        var output=args.FirstOrDefault(a=>a.StartsWith("--output="));if(output!=null)Diagnostics.OutputPath=Path.GetFullPath(output[9..]);
        if(args.Contains("--self-test")) { try{SelfTest.Run().GetAwaiter().GetResult();return 0;}catch(Exception e){Diagnostics.Log("self-test",e.ToString());return 1;} }
        using var mutex=new Mutex(true,diagnostic?"AgentIsland.Native.Diagnostics":"AgentIsland.Native",out var owns);
        if(!owns)return 0;
        var data=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"agent-island");
        Settings settings;
        if(diagnostic){data=Path.Combine(Diagnostics.OutputPath,showcase?"showcase-data-"+Guid.NewGuid().ToString("N"):"test-data");settings=new(){Port=0,AutoHide=false,CaptureWindowsNotifications=false,Placement=Diagnostics.ManualUi?new(){Mode="free",X=500,Y=200}:new()};}
        else {try{settings=Json.Read<Settings>(File.ReadAllText(Path.Combine(data,"settings.json")))??new();}catch{settings=new();}}
        try
        {
            var app=new Application{ShutdownMode=ShutdownMode.OnMainWindowClose};
            // Drawn by the CPU: a layered window is copied through memory anyway, and this keeps
            // the graphics driver, several times the size of the island, out of the process.
            if(!args.Contains("--hardware"))System.Windows.Media.RenderOptions.ProcessRenderMode=System.Windows.Interop.RenderMode.SoftwareOnly;
            app.DispatcherUnhandledException+=(_,e)=>{Diagnostics.Log("ui",e.Exception.ToString());};
            var backend=new Backend(data,settings);backend.Start(diagnostic, startApi:!showcase);
            var window=new IslandWindow(backend,diagnostic,showcase);app.Run(window);return showcase?Environment.ExitCode:0;
        }
        catch(Exception ex){Diagnostics.Log("startup",ex.ToString());if(!diagnostic)MessageBox.Show("原生版未能启动，旧版和数据未修改。\n"+ex.Message,"Agent Island");return 1;}
    }
}
