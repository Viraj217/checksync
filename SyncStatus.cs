using System.Net.Http;
using System.Text.Json;
using System.Xml.Linq;

static class SyncStatus
{
    static readonly HttpClient Http=new(new HttpClientHandler{AllowAutoRedirect=false,UseProxy=false})
        {Timeout=TimeSpan.FromSeconds(3)};

    public static async Task<List<string>> Confirm(string exchange,string[] names,CancellationToken stop){
        List<string> found=[];
        var path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Syncthing","config.xml");
        if(!File.Exists(path))return found;
        var config=XDocument.Load(path).Root!;
        var share=config.Elements("folder").Select(f=>(folder:f,relative:Path.GetRelativePath((string)f.Attribute("path")!,exchange)))
            .Where(x=>!Path.IsPathRooted(x.relative)&&x.relative!=".."&&!x.relative.StartsWith(".."+Path.DirectorySeparatorChar))
            .OrderBy(x=>x.relative.Length).FirstOrDefault();
        if(share.folder==null)return found;
        var gui=config.Element("gui")!;
        if(!Uri.TryCreate(((string?)gui.Attribute("tls")=="true"?"https://":"http://")+(string?)gui.Element("address"),UriKind.Absolute,out var server)||!server.IsLoopback)return found;
        async Task<JsonDocument?> Get(string route){
            using var request=new HttpRequestMessage(HttpMethod.Get,new Uri(server,route));
            request.Headers.Add("X-API-Key",(string?)gui.Element("apikey"));
            using var response=await Http.SendAsync(request,stop);
            if(!response.IsSuccessStatusCode)return null;
            return JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(stop));
        }
        using var status=await Get("/rest/system/status");
        if(status==null)return found;
        var self=status.RootElement.GetProperty("myID").GetString();
        foreach(var name in names){
            var rel=Path.Combine(share.relative=="."?"":share.relative,name).Replace('\\','/');
            var route="/rest/db/file?folder="+Uri.EscapeDataString((string)share.folder.Attribute("id")!)+"&file="+Uri.EscapeDataString(rel);
            using var file=await Get(route);
            if(file!=null&&OnPeer(file.RootElement,self!))found.Add(name);
        }
        return found;
    }
    internal static bool OnPeer(JsonElement record,string self){
        if(!record.TryGetProperty("local",out var local)||local.ValueKind!=JsonValueKind.Object||
           !record.TryGetProperty("global",out var global)||global.ValueKind!=JsonValueKind.Object||
           local.GetProperty("deleted").GetBoolean()||local.GetProperty("invalid").GetBoolean()||
           global.GetProperty("deleted").GetBoolean()||global.GetProperty("invalid").GetBoolean()||
           local.GetProperty("version").GetRawText()!=global.GetProperty("version").GetRawText())return false;
        return record.TryGetProperty("availability",out var peers)&&peers.ValueKind==JsonValueKind.Array&&peers.EnumerateArray().Any(p=>
            p.TryGetProperty("id",out var id)&&id.GetString() is {Length:>0} remote&&remote!=self&&!p.GetProperty("fromTemporary").GetBoolean());
    }
}
