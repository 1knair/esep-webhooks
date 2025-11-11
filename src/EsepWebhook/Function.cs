using System;
using System.Text;
using System.Net.Http;
using Amazon.Lambda.APIGatewayEvents;
using System.Threading.Tasks;
using System.Collections.Generic;
using Newtonsoft.Json;

using Newtonsoft.Json.Linq;
using Amazon.Lambda.Core;

[assembly: LambdaSerializer(typeof(Amazon.Lambda.Serialization.SystemTextJson.DefaultLambdaJsonSerializer))]

namespace EsepWebhook
{
    public class Function {
        static readonly HttpClient http = new HttpClient();

        public async Task<APIGatewayProxyResponse> FunctionHandler(APIGatewayProxyRequest req, ILambdaContext ctx){
            var cid = Guid.NewGuid().ToString("N")[..8]; Log(ctx,cid,"start");
            try{
                var slack = Environment.GetEnvironmentVariable("SLACK_URL");
                if(string.IsNullOrWhiteSpace(slack)) return Resp(500,"missing slack url");

                if(IsPing(req)){
                    var ping = await PostWithInfo(slack,$"GitHub ping (cid:{cid})");
                    return ping.ok ? Resp(200,"ping ok") : Resp(502,$"slack fail {ping.code}: {ping.body}");
                }

                var body = Normalize(req);
                if(string.IsNullOrWhiteSpace(body)) return Resp(400,"empty body");

                JObject jo; try{ jo = JObject.Parse(body); } catch{ return Resp(400,"bad json"); }

                var action = jo.SelectToken("action")?.ToString();
                var url    = jo.SelectToken("issue.html_url")?.ToString();
                var num    = jo.SelectToken("issue.number")?.ToString();
                var title  = jo.SelectToken("issue.title")?.ToString();
                var actor  = jo.SelectToken("sender.login")?.ToString();
                var repo   = jo.SelectToken("repository.full_name")?.ToString();

                var text = BuildMsg(action,url,num,title,actor,repo,cid);
                var info = await PostWithInfo(slack,text);
                return info.ok ? Resp(200,"posted") : Resp(502,$"slack fail {info.code}: {info.body}");
            }catch(Exception ex){
                Log(ctx,cid,ex.Message); return Resp(500,"error");
            }
        }

        static bool IsPing(APIGatewayProxyRequest r){
            if(r?.Headers==null) return false;
            foreach(var h in r.Headers)
                if(h.Key.Equals("X-GitHub-Event",StringComparison.OrdinalIgnoreCase))
                    return h.Value.Equals("ping",StringComparison.OrdinalIgnoreCase);
            return false;
        }

        static string Normalize(APIGatewayProxyRequest r){
            var b = r?.Body ?? "";
            if(r?.IsBase64Encoded==true){ try{ b=Encoding.UTF8.GetString(Convert.FromBase64String(b)); }catch{} }
            b = b.Trim();
            if(b.StartsWith("\"")&&b.EndsWith("\"")){ try{ b=JsonConvert.DeserializeObject<string>(b)??b; }catch{} }
            return b;
        }

        static string BuildMsg(string? action,string? url,string? num,string? title,string? actor,string? repo,string cid){
            if(!string.IsNullOrWhiteSpace(url) && !string.IsNullOrWhiteSpace(num)){
                var t = string.IsNullOrWhiteSpace(title) ? "" : $" - {title}";
                var r = string.IsNullOrWhiteSpace(repo)  ? "" : $" [{repo}]";
                var a = string.IsNullOrWhiteSpace(actor) ? "" : $" by @{actor}";
                return $"issue #{num}{t}{r} {action}{a}: {url} (cid:{cid})";
            }
            return $"webhook {action ?? "?"} no issue url (cid:{cid})";
        }

        // DEBUG slack response 
        static async Task<(bool ok,int code,string body)> PostWithInfo(string url,string text){
            var payload = new{ text };
            var content = new StringContent(JsonConvert.SerializeObject(payload),Encoding.UTF8,"application/json");
            using var res = await http.PostAsync(url,content);
            var body = await res.Content.ReadAsStringAsync();
            return (res.IsSuccessStatusCode,(int)res.StatusCode,body);
        }

        static APIGatewayProxyResponse Resp(int s,string b)=> new APIGatewayProxyResponse{ StatusCode=s, Body=b };
        static void Log(ILambdaContext c,string id,string msg)=> c?.Logger?.LogLine($"[{id}] {msg}");
    }
}
