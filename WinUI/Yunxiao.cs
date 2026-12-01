using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace Daybook;

sealed record TaskTarget(string Organization, string Project, string Product, string Type, string Owner,
    Dictionary<string,string> Fields, string Initial, string DefaultStatus, string Active, string Done);

sealed record CloudProject(string Organization,string Id,string Name) { public override string ToString()=>Name; }
sealed record CloudProduct(string Id,string Name) { public override string ToString()=>Name; }

sealed record YunxiaoSettings(TaskTarget Target, string Secret)
{
    internal static string Location => Path.Combine(Notes.Root, "yunxiao.json");
    internal static YunxiaoSettings Load() => File.Exists(Location)
        ? JsonSerializer.Deserialize<YunxiaoSettings>(File.ReadAllText(Location)) : null;
    internal static void Store(YunxiaoSettings settings)
    {
        if(settings==null)File.Delete(Location);
        else Notes.Write(Location,JsonSerializer.Serialize(settings));
    }
    internal string Token() => Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(Secret), null, DataProtectionScope.CurrentUser));
    internal static YunxiaoSettings Protect(TaskTarget target,string token) => new(target,
        Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(token), null, DataProtectionScope.CurrentUser)));
}

sealed class CloudTodo
{
    public TaskTarget Target { get; set; }
    public string Id { get; set; }
    public string Subject { get; set; }
    public string Description { get; set; }
    public string Key { get; set; } = Guid.NewGuid().ToString("N");
    public bool CreateAttempted { get; set; }
    public string Desired { get; set; }
    public bool Pending { get; set; } = true;
    public decimal Hours { get; set; }
    public string WorkDate { get; set; }
    public string EffortKey { get; set; }
    internal static string Location(string path) => Path.ChangeExtension(path,"yunxiao.json");
    internal static CloudTodo Read(string path) => File.Exists(Location(path))
        ? JsonSerializer.Deserialize<CloudTodo>(File.ReadAllText(Location(path))) : null;
    internal void Save(string path) => Notes.Write(Location(path),JsonSerializer.Serialize(this));
}

sealed class Yunxiao(string token, HttpClient client=null)
{
    static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect=false }) {
        BaseAddress=new Uri("https://openapi-rdc.aliyuncs.com/oapi/v1/"), Timeout=TimeSpan.FromSeconds(25)
    };
    static string Org(string id) => "projex/organizations/"+Uri.EscapeDataString(id);
    async Task<JsonNode> Send(HttpMethod method,string path,object body=null,CancellationToken cancellation=default)
    {
        using var request=new HttpRequestMessage(method,path);
        request.Headers.Add("x-yunxiao-token",token);
        if(body!=null) request.Content=JsonContent.Create(body);
        using var response=await (client ?? Http).SendAsync(request,cancellation);
        if(!response.IsSuccessStatusCode)
            throw new HttpRequestException($"云效返回 HTTP {(int)response.StatusCode}，请检查令牌和访问权限。",null,response.StatusCode);
        if(method==HttpMethod.Put)return null;
        return JsonNode.Parse(await response.Content.ReadAsStringAsync(cancellation));
    }
    static string Value(JsonNode node,string key) => (string)node?[key];
    static string Id(JsonNode node,string label) => Value(node,"id") ?? throw new IOException("找不到"+label+"。");
    public async Task<(List<CloudProject> Projects,string Warning)> Projects(CancellationToken cancellation)
    {
        const int size=100;
        var projects=new List<CloudProject>();
        var skipped=new List<string>();
        var seen=new HashSet<string>();
        for(int orgPage=1;;orgPage++){
            var orgs=(await Send(HttpMethod.Get,$"platform/organizations?page={orgPage}&perPage={size}",cancellation:cancellation)).AsArray();
            int before=seen.Count;
            foreach(var org in orgs){
                string id=Id(org,"组织"), orgName=Value(org,"name");
                if(!seen.Add(id))continue;
                var orgProjects=new HashSet<string>();
                try{
                    for(int page=1;;page++){
                        var rows=(await Send(HttpMethod.Post,Org(id)+"/projects:search",new {page,perPage=size},cancellation)).AsArray();
                        int previous=orgProjects.Count;
                        foreach(var row in rows){
                            string projectId=Id(row,"项目");
                            if(orgProjects.Add(projectId))
                                projects.Add(new(id,projectId,Value(row,"name")+" · "+orgName));
                        }
                        if(rows.Count<size || previous==orgProjects.Count)break;
                    }
                }catch(HttpRequestException ex) when(ex.StatusCode==System.Net.HttpStatusCode.Forbidden){
                    skipped.Add(orgName);
                }
            }
            if(orgs.Count<size || before==seen.Count)break;
        }
        projects.Sort((a,b)=>string.Compare(a.Name,b.Name,StringComparison.CurrentCulture));
        return (projects,skipped.Count==0?"":"缺少项目读取权限："+string.Join("、",skipped));
    }
    async Task<(string Type,string Prefix,JsonArray Fields)> TaskFields(string org,string project,CancellationToken cancellation)
    {
        var types=Org(org)+"/projects/"+Uri.EscapeDataString(project)+"/workitemTypes";
        var choices=(await Send(HttpMethod.Get,types+"?category=Task",cancellation:cancellation)).AsArray().Where(t=>(bool?)t["enable"]!=false).ToArray();
        var type=choices.FirstOrDefault(t=>Value(t,"name")=="任务") ?? choices.FirstOrDefault(t=>(bool?)t["defaultType"]==true)
            ?? (choices.Length==1?choices[0]:null);
        string typeId=Id(type,"项目任务类型"), prefix=types+"/"+Uri.EscapeDataString(typeId);
        var fields=(await Send(HttpMethod.Get,prefix+"/fields",cancellation:cancellation)).AsArray();
        return (typeId,prefix,fields);
    }
    static JsonNode ProductField(JsonArray fields)=>fields.FirstOrDefault(f=>Value(f,"name")=="所属产品")
        ?? throw new IOException("该项目的任务未配置所属产品字段。");
    public async Task<CloudProduct[]> Products(CloudProject project,CancellationToken cancellation)
    {
        var (_,_,fields)=await TaskFields(project.Organization,project.Id,cancellation);
        var options=ProductField(fields)["options"] as JsonArray;
        return options?.Select(o=>new CloudProduct(Id(o,"产品选项"),Value(o,"displayValue")??Value(o,"value"))).ToArray() ?? [];
    }
    public async Task<TaskTarget> Resolve(string org,string project,string product,CancellationToken cancellation=default)
    {
        var user=await Send(HttpMethod.Get,"platform/user",cancellation:cancellation);
        var (typeId,prefix,fields)=await TaskFields(org,project,cancellation);
        var productField=ProductField(fields);
        var option=(productField?["options"] as JsonArray)?.FirstOrDefault(o=>Value(o,"displayValue")==product || Value(o,"value")==product || Value(o,"id")==product);
        var values=new Dictionary<string,string>{[Id(productField,"所属产品字段")]=Id(option,"所属产品选项「"+product+"」")};
        var priority=fields.FirstOrDefault(f=>Value(f,"id")=="priority" || Value(f,"name")=="优先级");
        if(priority!=null){
            var medium=(priority["options"] as JsonArray)?.FirstOrDefault(o=>Value(o,"displayValue")=="中" || Value(o,"value")=="中");
            var selected=Value(priority,"defaultValue");
            if(string.IsNullOrWhiteSpace(selected))selected=Value(medium,"id");
            if(!string.IsNullOrWhiteSpace(selected))values[Id(priority,"优先级")]=selected;
        }
        var workflow=await Send(HttpMethod.Get,prefix+"/workflows",cancellation:cancellation);
        string Status(params string[] names) => Id(workflow["statuses"].AsArray().FirstOrDefault(s=>
            names.Contains(Value(s,"displayName")) || names.Contains(Value(s,"name"))),string.Join("/",names)+"状态");
        return new(org,project,Value(option,"displayValue")??Value(option,"value")??product,typeId,Id(user,"令牌用户"),values,Status("待处理","未处理","未处理中"),
            Value(workflow,"defaultStatusId"),Status("处理中","进行中"),Status("已完成","完成"));
    }
    async Task<string> FindCreated(CloudTodo task,string items,string marker)
    {
        var filter=new {fieldIdentifier="subject", @operator="CONTAINS", value=new[]{task.Subject},className="string",format="input"};
        var conditions=JsonSerializer.Serialize(new {conditionGroups=new[]{new[]{filter}}});
        for(int page=1;;page++){
            var rows=(await Send(HttpMethod.Post,items+":search",new {spaceId=task.Target.Project,category="Task",conditions,page,perPage=100})).AsArray();
            var match=rows.FirstOrDefault(r=>Value(r,"description")?.Contains(marker,StringComparison.Ordinal)==true);
            if(match!=null)return Id(match,"任务");
            if(rows.Count<100)return null;
        }
    }
    public async Task Sync(string path,CloudTodo task)
    {
        var target=task.Target;
        string items=Org(target.Organization)+"/workitems";
        if(task.Id==null){
            string marker="拾记-"+task.Key;
            if(task.CreateAttempted)task.Id=await FindCreated(task,items,marker);
            if(task.Id==null){
                task.CreateAttempted=true;
                task.Save(path);
                var created=await Send(HttpMethod.Post,items,new {spaceId=target.Project,workitemTypeId=target.Type,
                    assignedTo=target.Owner,customFieldValues=target.Fields,subject=task.Subject,
                    description=task.Description+"\n\n<!-- "+marker+" -->",formatType="MARKDOWN"});
                task.Id=Id(created,"新建任务");
            }
            task.Description=null;
            task.Save(path);
        }
        string item=items+"/"+Uri.EscapeDataString(task.Id);
        if(task.Hours>0){
            string records=item+"/effortRecords", description="拾记工时 "+task.EffortKey;
            var existing=(await Send(HttpMethod.Get,records)).AsArray();
            if(!existing.Any(r=>Value(r,"description")==description))
                await Send(HttpMethod.Post,records,new {actualTime=task.Hours,description,gmtStart=task.WorkDate,gmtEnd=task.WorkDate});
            task.Hours=0;
            task.Save(path);
        }
        if(task.Desired!=target.Initial || target.Initial!=target.DefaultStatus)
            await Send(HttpMethod.Put,item,new {status=task.Desired});
        string markerPath=Path.ChangeExtension(path,"done");
        if(task.Desired==target.Done)Notes.Write(markerPath,""); else File.Delete(markerPath);
        task.Pending=false;
        task.Save(path);
    }
}
