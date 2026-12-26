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
        }
        Check(ProcessTable.Script(@"""C:\nodejs\node.exe"" C:\npm\node_modules\@google\gemini-cli\dist\index.js")=="gemini"&&ProcessTable.Script(@"node C:\npm\node_modules\@anthropic-ai\claude-code\cli.js")=="claude"&&ProcessTable.Script(@"node D:\work\gemini-notes\server.js")==null,"agents inside node are told apart");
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
        void Share(string status,string? turn,string reason="answer")=>File.WriteAllText(Path.Combine(shared,"session-s1.json"),new JsonObject{["project"]="演示",["prompt"]="整理测试",["status"]=status,["waitingFor"]=status=="waiting"?"permission prompt":null,["completed"]=turn==null?null:new JsonObject{["turnId"]=turn,["reason"]=reason,["answer"]="已整理"}}.ToJsonString());
        Share("idle","old");
        TaskState? remote=null;Usage? limits=null;var raised=new System.Collections.Generic.List<JsonObject>();
        using(var bridge=new ClaudeBridge(shared))
        {
            bridge.Changed+=(s,u,_)=>{remote=s;limits=u;};bridge.Notified+=raised.Add;
            void Poll(double ahead=0){System.Threading.Thread.Sleep(20);bridge.Poll(DateTime.UtcNow.AddSeconds(ahead));}
            Poll();Check(remote?.Status=="idle"&&raised.Count==0,"bridge ignores results from before start");
            Share("busy","one");Poll();Check(remote?.Status=="working"&&remote.ActiveCount==1&&raised.Count==0,"bridge waits for background agents");
            Share("idle","one");Poll();Poll();Check(remote?.Status=="idle"&&raised.Count==1&&raised[0].Text("type")=="success"&&raised[0].Text("message")=="演示 · 已整理","bridge reports a finished task once");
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
