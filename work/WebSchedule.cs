using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

sealed class WebFilm {
 public string Name;
 public string Url;
 public string Poster;
 public int Episode;
 public int Day;
}
static class WebSchedule {
 public static readonly string[] DayIds={"thu-2","thu-3","thu-4","thu-5","thu-6","thu-7","chu-nhat"};
 public static List<WebFilm> Parse(string html,int day){
  var results=new List<WebFilm>();
  foreach(var card in Regex.Split(html,@"<div\b[^>]*class=""flw-item\b",RegexOptions.IgnoreCase).Skip(1)){
   var heading=Regex.Match(card,@"<h3\b[^>]*>\s*<a\b([^>]*)>([\s\S]*?)</a>",RegexOptions.IgnoreCase);
   if(!heading.Success)continue;
   var name=WebUtility.HtmlDecode(Regex.Replace(heading.Groups[2].Value,@"<[^>]+>","")).Trim();
   var image=Regex.Match(card,@"<img\b[^>]*>",RegexOptions.IgnoreCase);
   var episode=Regex.Match(card,@"Tập\s+(\d{1,6})",RegexOptions.IgnoreCase);
   if(name.Length==0)continue;
   results.Add(new WebFilm{Name=name,Url=Attribute(heading.Groups[1].Value,"href"),
    Poster=Attribute(image.Value,"data-src")??Attribute(image.Value,"src"),
    Episode=episode.Success?int.Parse(episode.Groups[1].Value):0,Day=day});
  }
  return results;
 }
 static string Attribute(string tag,string name){
  var value=Regex.Match(tag,@"\s"+name+@"\s*=\s*[""']([^""']+)[""']",RegexOptions.IgnoreCase);
  return value.Success?WebUtility.HtmlDecode(value.Groups[1].Value):null;
 }
 public static async Task<List<WebFilm>> Fetch(HttpClient client,int day){
  using(var payload=new FormUrlEncodedContent(new Dictionary<string,string>{{"action","yan_ajax_schedule"},{"day",DayIds[day-1]}}))
  using(var response=await client.PostAsync("https://yanhh3d.ee/wp-admin/admin-ajax.php",payload)){
   response.EnsureSuccessStatusCode();
   var raw=await response.Content.ReadAsStringAsync();
   var json=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(raw);
   object html;
   if(json==null||!json.TryGetValue("html",out html)||!(html is string))throw new FormatException("Phản hồi lịch chiếu không hợp lệ.");
   return Parse((string)html,day);
  }
 }
}
