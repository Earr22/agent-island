using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace AgentIsland;

static class SelfTest
{
    public static async Task Run()
    {
        var folder=Path.Combine(Diagnostics.OutputPath,"self-test-data");Directory.CreateDirectory(folder);
        int checks=0;
        void Check(bool condition,string name) { if(!condition)throw new Exception("Self-test failed: "+name);checks++; }
        var defaults=new Settings();Check(!defaults.CaptureWindowsNotifications&&!defaults.DismissCapturedNotifications,"notification privacy defaults");
        using(var fixture=new Backend(Path.Combine(folder,"diagnostic"),new(){Port=0}))
        {
            fixture.Start(true,startApi:false);
            Check(fixture.Agents.Length==2&&fixture.Agents[0].Id=="codex"&&fixture.UsageOf("codex")!.Windows[0].RemainingPercent==77,"isolated diagnostic fixtures");
            Check(fixture.Api.Port==0,"showcase fixture does not open HTTP listener");
            fixture.Scan(new(){["claude"]=Array.Empty<int>()});Check(fixture.Agents.Length==1&&fixture.Agents[0].Id=="claude","a closed agent leaves the island");
            fixture.Publish(new JsonObject{["source"]="opencode",["type"]="working",["title"]="演示"});Check(fixture.Agents.Length==2&&fixture.Agents[0].Id=="opencode","an agent reporting work through a hook is shown first");
            fixture.Publish(new JsonObject{["source"]="opencode",["type"]="success",["title"]="演示"});Check(fixture.Agents.Length==1,"and leaves when it is done");
            var now=DateTime.UtcNow;Machine plenty=new(8,16,12,null,true),tight=new(.3,16,5,null,true);
            int Told()=>fixture.History.Count(e=>e.TaskId=="memory");
            fixture.WatchMemory(tight,now);fixture.WatchMemory(plenty,now.AddSeconds(10));fixture.WatchMemory(tight,now.AddSeconds(25));Check(Told()==0,"a short dip in memory is not reported");
            fixture.WatchMemory(tight,now.AddSeconds(50));fixture.WatchMemory(tight,now.AddSeconds(90));Check(Told()==1,"a lasting shortage is reported once");
            fixture.WatchMemory(plenty,now.AddSeconds(100));fixture.WatchMemory(tight,now.AddSeconds(110));fixture.WatchMemory(tight,now.AddSeconds(140));Check(Told()==1,"but not again right away");
            fixture.WatchMemory(plenty,now.AddMinutes(20));fixture.WatchMemory(tight,now.AddMinutes(21));fixture.WatchMemory(tight,now.AddMinutes(22));Check(Told()==2,"and again after memory came back");
            fixture.WatchLimits(now);fixture.Limit("codex",95,now.AddHours(1));fixture.WatchLimits(now);fixture.WatchLimits(now);
            Check(fixture.History[0].Title=="5 小时额度只剩 5%"&&fixture.History.Count(e=>e.TaskId.StartsWith("limit:"))==1,"a low limit is reported once");
            Check(fixture.Agents.All(a=>a.Id!="codex"||a.TaskState.Status!="waiting"),"and does not look like a waiting agent");
            fixture.WatchLimits(now.AddHours(1.1));fixture.WatchLimits(now.AddHours(1.2));Check(fixture.History[0].Title=="5 小时额度已恢复"&&fixture.History.Count(e=>e.TaskId.StartsWith("limit:"))==2,"and its return once");
        }
        Check(ProcessTable.Script(@"""C:\nodejs\node.exe"" C:\npm\node_modules\@google\gemini-cli\dist\index.js")=="gemini"&&ProcessTable.Script(@"node C:\npm\node_modules\@anthropic-ai\claude-code\cli.js")=="claude"&&ProcessTable.Script(@"node D:\work\gemini-notes\server.js")==null,"agents inside node are told apart");
        var machine=Computer.Read();Check(machine.Total>1&&machine.Free>0&&machine.Free<machine.Total&&machine.Commit>0,"memory reads");
        var heaviest=Computer.Heaviest(3);Check(heaviest.Length==3&&heaviest[0].Size>=heaviest[1].Size&&heaviest[0].Size>.02&&heaviest[0].Size<machine.Total,"heaviest programs read");
        Check(Computer.Label("Memory Compression")==null&&Computer.Label("msedge.exe")=="Edge"&&Computer.Label("vmmemWSL")=="虚拟机"&&Computer.Label("Zotero.exe")=="Zotero","program names");
        var table=ProcessTable.Agents();Check(table.Values.All(ids=>ids.Length>0),"process table reads");
        var saved=Json.Read<Settings>("""{"clipboardHistory":true,"port":17321,"placement":{"mode":"top","ratio":0.6}}""")!;Check(saved.Placement.Ratio==.6&&Json.Write(saved).Contains("clipboardHistory"),"settings from an older version are kept");
        var sessionRoot=Path.Combine(folder,"sessions");Directory.CreateDirectory(sessionRoot);
        var sessionFile=Path.Combine(sessionRoot,"rollout-test-00000000-0000-0000-0000-000000000001.jsonl");
        File.WriteAllText(sessionFile,"");
        TaskState? current=null;Usage? quota=null;
        using var monitor=new SessionMonitor(sessionRoot);
        monitor.Changed+=(s,u)=>{current=s;quota=u;};monitor.Start();
        async Task Await(Func<bool> predicate,string label) { for(int i=0;i<50&&!predicate();i++)await Task.Delay(100);Check(predicate(),label); }
        await Await(()=>current?.Status=="idle","session starts idle");
        File.AppendAllText(sessionFile,new JsonObject{["type"]="event_msg",["timestamp"]=Json.Now,["payload"]=new JsonObject{["type"]="task_started",["turn_id"]="one"}}.ToJsonString()+"\n");
        await Await(()=>current?.Status=="working","real session start");
        File.AppendAllText(sessionFile,new JsonObject{["type"]="event_msg",["timestamp"]=Json.Now,["payload"]=new JsonObject{["type"]="token_count",["rate_limits"]=new JsonObject{["primary"]=new JsonObject{["used_percent"]=23,["window_minutes"]=300},["secondary"]=new JsonObject{["used_percent"]=40,["window_minutes"]=10080}}}}.ToJsonString()+"\n");
        await Await(()=>quota?.Windows.Length==2&&quota.Windows[0].RemainingPercent==77&&quota.Windows[1].RemainingPercent==60,"quota remaining mapping");
        File.AppendAllText(sessionFile,new JsonObject{["type"]="event_msg",["timestamp"]=Json.Now,["payload"]=new JsonObject{["type"]="task_complete",["turn_id"]="one"}}.ToJsonString()+"\n");
        await Await(()=>current?.Status=="idle","real session completed");
        var shared=Path.Combine(folder,"bridge");if(Directory.Exists(shared))Directory.Delete(shared,true);Directory.CreateDirectory(shared);
        void Share(string status,string? turn,string reason="answer")=>File.WriteAllText(Path.Combine(shared,"session-s1.json"),new JsonObject{["project"]="演示",["prompt"]="整理测试",["status"]=status,["waitingFor"]=status=="waiting"?"permission prompt":null,["completed"]=turn==null?null:new JsonObject{["turnId"]=turn,["reason"]=reason,["answer"]="已整理",["durationMs"]=90000}}.ToJsonString());
        Share("idle","old");
        TaskState? remote=null;Usage? limits=null;var raised=new System.Collections.Generic.List<JsonObject>();
        using(var bridge=new ClaudeBridge(shared))
        {
            bridge.Changed+=(s,u,_)=>{remote=s;limits=u;};bridge.Notified+=raised.Add;
            void Poll(double ahead=0){System.Threading.Thread.Sleep(20);bridge.Poll(DateTime.UtcNow.AddSeconds(ahead));}
            Poll();Check(remote?.Status=="idle"&&raised.Count==0,"bridge ignores results from before start");
            Share("busy","one");Poll();Check(remote?.Status=="working"&&remote.ActiveCount==1&&raised.Count==0,"bridge waits for background agents");
            Check(remote!.Tasks.Length==1&&remote.Tasks[0].Project=="演示"&&remote.Tasks[0].Since!=null,"bridge names the task and when it began");
            Share("idle","one");Poll();Poll();Check(remote?.Status=="idle"&&raised.Count==1&&raised[0].Text("type")=="success"&&raised[0].Text("message")=="演示 · 已整理","bridge reports a finished task once");Check(raised[0]["context"].Number("seconds")==90,"bridge passes on how long it took");
            Share("idle","two","aborted");Poll();Check(raised.Count==1,"bridge stays quiet after the person's own stop");
            Share("waiting","two");Poll();Check(remote?.Status=="waiting"&&raised.Count==1,"bridge waits before asking for attention");
            Poll(7);Poll(8);Check(raised.Count==2&&raised[1].Text("title")=="等待授权","bridge asks for attention once");
            Share("busy","two");Poll(200);Check(remote?.Status=="idle","bridge drops a session whose machine stopped");
            File.WriteAllText(Path.Combine(shared,"usage.json"),"{\"windows\":[");Poll();Check(limits==null,"bridge skips a half-written file");
            File.WriteAllText(Path.Combine(shared,"usage.json"),new JsonObject{["updatedAt"]=Json.Now,["windows"]=new JsonArray(new JsonObject{["id"]="five_hour",["usedPercent"]=67,["resetsAt"]=DateTimeOffset.UtcNow.AddMinutes(5).ToString("o")},new JsonObject{["id"]="seven_day",["usedPercent"]=9.5,["resetsAt"]=null})}.ToJsonString());
            Poll();Check(limits?.Windows.Length==2&&limits.Windows[0].RemainingPercent==33&&!limits.Windows[0].Reset&&limits.Windows[1].RemainingPercent==90.5,"bridge limits mapping");
            Poll(600);Check(limits!.Windows[0].Reset&&!limits.Windows[1].Reset,"bridge marks a passed reset");
        }
        using var backend=new Backend(folder,new(){Port=0});
        backend.Api.Start(0);
        using var http=new HttpClient{BaseAddress=new Uri($"http://127.0.0.1:{backend.Api.Port}"),Timeout=TimeSpan.FromSeconds(5)};
        async Task<JsonNode> Post(string route,JsonNode p) { using var response=await http.PostAsync(route,new StringContent(p.ToJsonString(),Encoding.UTF8,"application/json"));return JsonNode.Parse(await response.Content.ReadAsStringAsync())!; }
        var health=JsonNode.Parse(await http.GetStringAsync("/health"))!;Check(health.Text("version")=="0.13.0-native","api state");
        using(var crossOrigin=new HttpRequestMessage(HttpMethod.Post,"/v1/events"))
        {
            crossOrigin.Headers.Add("Origin","https://example.com");crossOrigin.Content=new StringContent("{}",Encoding.UTF8,"application/json");
            using var response=await http.SendAsync(crossOrigin);Check(response.StatusCode==System.Net.HttpStatusCode.Forbidden&&backend.History.Length==0,"cross-origin event blocked");
        }
        using(var invalidBody=await http.PostAsync("/v1/events",new StringContent("null",Encoding.UTF8,"application/json")))Check(invalidBody.StatusCode==System.Net.HttpStatusCode.BadRequest,"non-object JSON rejected");
        var ev=await Post("/v1/events",new JsonObject{["source"]="claude",["type"]="working",["title"]="真实任务",["message"]="处理中"});Check(ev.Bool("ok")&&backend.History[0].Type=="working","event ingestion");
        var pending=await Post("/v1/decisions",new JsonObject{["source"]="claude",["title"]="测试批准",["wait"]=false});var id=pending.Text("decisionId");Check(id.Length>0&&backend.Pending.Length==1,"nonblocking decision");
        var answered=await Post($"/v1/decisions/{id}/respond",new JsonObject{["choice"]="allow"});Check(answered.Bool("ok")&&backend.Pending.Length==0,"decision resolution");
        var invalid=await Post($"/v1/decisions/{id}/respond",new JsonObject{["choice"]="allow"});Check(!invalid.Bool("ok"),"decision cannot be answered twice");
        var permissionTask=Post("/hooks/claude",new JsonObject{["hook_event_name"]="PermissionRequest",["tool_name"]="Bash",["tool_input"]=new JsonObject{["command"]="npm test"}});
        for(int i=0;i<20&&backend.Pending.Length==0;i++)await Task.Delay(10);
        backend.Respond(backend.Pending[0].Id,"deny");var permission=await permissionTask;Check(permission?["hookSpecificOutput"]?["decision"].Text("behavior")=="deny","claude blocking hook");
        await Post("/hooks/codex",new JsonObject{["type"]="agent-turn-complete",["thread-id"]="test-thread",["last-assistant-message"]="完成"});Check(backend.History[0].Type=="success"&&backend.History[0].TaskId=="test-thread","codex completion hook");
        var removed=backend.History[0].Id;backend.DeleteEvent(removed);Check(Array.Find(backend.History,e=>e.Id==removed)==null,"notification deletion");
        Json.AtomicWrite(Path.Combine(Diagnostics.OutputPath,"native-self-test.json"),new{ok=true,checks});
    }
}
