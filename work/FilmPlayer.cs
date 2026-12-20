using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

static class EmbeddedWebView {
 public static void Register(){
  AppDomain.CurrentDomain.AssemblyResolve+=(sender,args)=>{
   var name=new System.Reflection.AssemblyName(args.Name).Name;
   if(name!="Microsoft.Web.WebView2.Core"&&name!="Microsoft.Web.WebView2.WinForms")return null;
   var loaded=AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(assembly=>assembly.GetName().Name==name);
   if(loaded!=null)return loaded;
   using(var source=typeof(EmbeddedWebView).Assembly.GetManifestResourceStream(name+".dll"))
   using(var buffer=new MemoryStream()){
    source.CopyTo(buffer);
    return System.Reflection.Assembly.Load(buffer.ToArray());
   }
  };
 }
 static System.Threading.Tasks.Task<CoreWebView2Environment> environmentTask;
 static bool loaderConfigured;
 public static void ResetEnvironment(){environmentTask=null;}
 public static async System.Threading.Tasks.Task<CoreWebView2Environment> GetEnvironment(string dataFolder){
  if(environmentTask==null){
   if(!loaderConfigured){
    CoreWebView2Environment.SetLoaderDllFolderPath(ExtractLoader(dataFolder));
    loaderConfigured=true;
   }
   environmentTask=CoreWebView2Environment.CreateAsync(null,Path.Combine(dataFolder,"PlayerProfile"));
  }
  try {return await environmentTask;}
  catch {environmentTask=null;throw;}
 }
 static string ExtractLoader(string dataFolder){
  var directory=Path.Combine(dataFolder,"WebView2Loader-1.0.3800.47");
  Directory.CreateDirectory(directory);
  var destination=Path.Combine(directory,"WebView2Loader.dll");
  if(!File.Exists(destination)){
   using(var source=typeof(EmbeddedWebView).Assembly.GetManifestResourceStream("WebView2Loader.dll"))
   using(var output=File.Create(destination))source.CopyTo(output);
  }
  return directory;
 }
}

sealed class WebFilmSelection {
 public string name {get;set;}
 public string url {get;set;}
 public string poster {get;set;}
 public int latest {get;set;}
}
sealed class FilmPlayer : UserControl {
 sealed class Choice {
  public string label {get;set;}
  public string value {get;set;}
  public int number {get;set;}
  public override string ToString(){return label;}
 }
 sealed class PlayerPage {
  public Choice[] episodes {get;set;}
  public Choice[] qualities {get;set;}
  public string selectedQuality {get;set;}
 }
 sealed class Notice {
  public string kind {get;set;}
  public string url {get;set;}
  public string title {get;set;}
 }
 const string InspectPage=@"(() => ({
  episodes: Array.from(document.querySelectorAll('a.ep-item[data-ep]')).map(a=>({
   label:a.textContent.trim(), value:a.href, number:Number((a.dataset.ep.match(/\d+/)||[])[0])
  })).filter(a=>a.number),
  qualities: Array.from(document.querySelectorAll('#list_sv .btn3dsv[data-type]')).map(a=>({
   label:a.textContent.trim(),value:a.dataset.type
  })),
  selectedQuality: (document.querySelector('#list_sv .btn3dsv.active')||{dataset:{}}).dataset.type
 }))()";
 static readonly Regex EpisodePattern=new Regex(@"(?:\btập\b|\btap\b|\bepisode\b|\bep\b)[\s=_/.-]*(\d{1,6})(?!\d)",RegexOptions.IgnoreCase);
 WebView2 web=new WebView2();
 Uri currentAddress;
 bool retriedCurrentAddress;
 bool recoveryQueued;
 bool recreateOnReload;
 readonly ComboBox episodes=new ComboBox();
 readonly Button previousEpisode=new Button {Text="◀ Tập trước",AutoSize=true,Enabled=false};
 readonly Button nextEpisode=new Button {Text="Tập sau ▶",AutoSize=true,Enabled=false};
 readonly ComboBox qualities=new ComboBox();
 readonly Label caption=new Label();
 readonly Button mark=new Button();
 readonly Label playerError=new Label();
 Control playerTop;
 Control playerBottom;
 readonly TableLayoutPanel layout=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=1,RowCount=3};
 bool customFullscreen, nativeFullscreen, windowFullscreen;
 FormWindowState previousWindowState;
 Rectangle previousBounds;
 readonly string dataFolder;
 readonly Action<bool> fullscreenChanged;
 bool started;
 bool initializing;
 readonly JavaScriptSerializer json=new JavaScriptSerializer();
 readonly Uri startUrl;
 Film film;
 readonly bool browsing;
 readonly Func<WebFilmSelection,Film> addFromPage;
 readonly Action<Film,int> saveWatched;
 bool filling;
 bool initialSelection=true;
 int currentEpisode;
 int pageRevision;
 string selectedQuality="vip4k_v2";

 public FilmPlayer(Film film,Uri url,string dataFolder,Action<Film,int> watched,Action<bool> fullscreenChanged,Func<WebFilmSelection,Film> addFromPage=null){
  this.film=film; startUrl=url; saveWatched=watched; this.dataFolder=dataFolder;
  this.fullscreenChanged=fullscreenChanged;
  this.addFromPage=addFromPage;
  browsing=film==null;
  Dock=DockStyle.Fill; Font=new Font("Segoe UI",10);

  layout.RowStyles.Add(new RowStyle(SizeType.Absolute,44));
  layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
  layout.RowStyles.Add(new RowStyle(SizeType.Absolute,44));
  Controls.Add(layout);
  caption.Text="Đang mở phim…";caption.Width=177;caption.Height=31;caption.TextAlign=ContentAlignment.MiddleLeft;
  episodes.Width=100; episodes.DropDownStyle=ComboBoxStyle.DropDownList; episodes.AccessibleName="Chọn tập";
  qualities.Width=148; qualities.DropDownStyle=ComboBoxStyle.DropDownList; qualities.AccessibleName="Độ phân giải";
  mark.Text="Đã xem tập này";mark.AutoSize=true;mark.Enabled=false;
  var back=new Button {Text="Trang trước",AutoSize=true};
  back.Click+=(sender,args)=>{if(web.CanGoBack)web.GoBack();};
  mark.Click+=(sender,args)=>RecordProgress();
  episodes.SelectionChangeCommitted+=(sender,args)=>NavigateToEpisode(episodes.SelectedItem as Choice);
  previousEpisode.Click+=(sender,args)=>NavigateToEpisode(AdjacentEpisode(-1));
  nextEpisode.Click+=(sender,args)=>NavigateToEpisode(AdjacentEpisode(1));
  qualities.SelectionChangeCommitted+=async (sender,args)=>{
   var item=qualities.SelectedItem as Choice;
   if(filling||item==null)return;
   selectedQuality=item.value;
   await ApplyQuality();
  };
  var reload=new Button {Text="Tải lại",AutoSize=true};
  reload.Click+=async (sender,args)=>{
   if(initializing||recoveryQueued)return;
   retriedCurrentAddress=false;
   await RecoverPlayer(recreateOnReload||web.CoreWebView2==null);
  };
  var full=new Button {Text="Toàn màn hình",AutoSize=true};
  full.Click+=async (sender,args)=>await ToggleFullscreen();

  playerTop=ControlsRow(caption,previousEpisode,episodes,nextEpisode,qualities);
  if(browsing){
   var add=new Button {Text="Thêm phim đang mở",AutoSize=true};
   add.Click+=async (sender,args)=>await AddCurrentFilm();
   playerBottom=ControlsRow(add,back,reload,full);
  }else playerBottom=ControlsRow(mark,back,reload,full);
  layout.Controls.Add(playerTop,0,0);
  layout.Controls.Add(playerBottom,0,2);
  web.Dock=DockStyle.Fill;
  layout.Controls.Add(web,0,1);
  playerError.Dock=DockStyle.Fill;playerError.Padding=new Padding(24);
  playerError.TextAlign=ContentAlignment.MiddleCenter;playerError.Visible=false;
  layout.Controls.Add(playerError,0,1);

 }
 Choice AdjacentEpisode(int offset){
  if(currentEpisode<=0)return null;
  return episodes.Items.Cast<Choice>().FirstOrDefault(item=>item.number==currentEpisode+offset&&EpisodeAddress(item)!=null);
 }
 Uri EpisodeAddress(Choice item){
  Uri target;
  return item!=null&&Uri.TryCreate(item.value,UriKind.Absolute,out target)&&Allowed(target)?target:null;
 }
 void NavigateToEpisode(Choice item){
  var target=EpisodeAddress(item);
  if(!filling&&target!=null&&web.CoreWebView2!=null)web.CoreWebView2.Navigate(target.AbsoluteUri);
 }
 static FlowLayoutPanel ControlsRow(params Control[] controls){
  var row=new FlowLayoutPanel {Dock=DockStyle.Fill,WrapContents=false,Margin=Padding.Empty,
   Padding=new Padding(9,4,9,4),BackColor=Color.FromArgb(236,242,238)};
  row.Controls.AddRange(controls);
  return row;
 }
 public async void Start(){
  if(started)return;
  started=true;
  await Initialize();
 }
 public async void HandlePlaybackKey(KeyEventArgs args){
  if(args.KeyCode==Keys.F11){
   args.Handled=true;args.SuppressKeyPress=true;await ToggleFullscreen();
  }else if(args.KeyCode==Keys.Escape&&customFullscreen){
   args.Handled=true;args.SuppressKeyPress=true;await ExitCustomFullscreen();
  }
 }
 public async void Pause(){
  if(customFullscreen)await ExitCustomFullscreen();
  if(web.CoreWebView2==null)return;
  try {
   await web.CoreWebView2.ExecuteScriptAsync(@"document.querySelectorAll('video').forEach(video=>video.pause()); document.querySelectorAll('iframe').forEach(frame=>frame.contentWindow?.postMessage('so-xem-phim:pause','*'));");
  }catch(InvalidOperationException){}
 }
 async System.Threading.Tasks.Task Initialize(){
  if(initializing)return;
  initializing=true;
  playerError.Visible=false;
  web.Visible=true;
  caption.Text="Đang mở phim…";
  try{
   var environment=await EmbeddedWebView.GetEnvironment(dataFolder);
   if(IsDisposed)return;
   await web.EnsureCoreWebView2Async(environment);
   if(IsDisposed)return;
   var core=web.CoreWebView2;
   core.Settings.AreDevToolsEnabled=false;
   core.Settings.IsStatusBarEnabled=false;
   core.NavigationStarting+=(sender,args)=>{
    Uri uri;
    if(!Uri.TryCreate(args.Uri,UriKind.Absolute,out uri)||!Allowed(uri)){args.Cancel=true;return;}
    if(customFullscreen){customFullscreen=false;ApplyWindowFullscreen();}
    if(currentAddress!=uri){currentAddress=uri;retriedCurrentAddress=false;}
    pageRevision++;
    previousEpisode.Enabled=nextEpisode.Enabled=false;
    episodes.Enabled=false;
    currentEpisode=ReadEpisode(uri.AbsolutePath);
    caption.Text=currentEpisode>0?"Đang mở tập "+currentEpisode:"Đang mở trang phim…";
    mark.Enabled=false;
   };
   core.NewWindowRequested+=(sender,args)=>{
    args.Handled=true;
    Uri uri;
    if(args.IsUserInitiated&&Uri.TryCreate(args.Uri,UriKind.Absolute,out uri)&&Allowed(uri))core.Navigate(uri.AbsoluteUri);
   };
   core.DownloadStarting+=(sender,args)=>args.Cancel=true;
   core.ContainsFullScreenElementChanged+=async (sender,args)=>{
    nativeFullscreen=core.ContainsFullScreenElement;
    if(nativeFullscreen&&customFullscreen)await ExitCustomFullscreen();
    else ApplyWindowFullscreen();
   };
   core.ProcessFailed+=(sender,args)=>OnProcessFailed(args.ProcessFailedKind);
   core.NavigationCompleted+=async (sender,args)=>{
    if(args.IsSuccess)await ReadPage();
    else if(args.WebErrorStatus!=CoreWebView2WebErrorStatus.OperationCanceled)ShowPlayerError("Không tải được trang phim. Bấm Tải lại để thử lại.");
   };
   core.WebMessageReceived+=async (sender,args)=>{
    try{
     Uri source;
     if(!Uri.TryCreate(args.Source,UriKind.Absolute,out source)||!Allowed(source))return;
     var message=json.Deserialize<Notice>(args.WebMessageAsJson);
     if(message==null)return;
     if(message.kind=="watched-threshold"&&ReadEpisode(source.AbsolutePath)==currentEpisode)RecordProgress();
     else if(message.kind=="fullscreen-toggle")await ToggleFullscreen();
     else if(message.kind=="fullscreen-exit"&&customFullscreen)await ExitCustomFullscreen();
    }catch(ArgumentException){}catch(InvalidOperationException){}
   };
   using(var script=typeof(FilmPlayer).Assembly.GetManifestResourceStream("player.js"))
   using(var reader=new StreamReader(script))
    await core.AddScriptToExecuteOnDocumentCreatedAsync(reader.ReadToEnd());
   core.Navigate((currentAddress??startUrl).AbsoluteUri);
  }catch(Exception ex){
   recreateOnReload=true;
   ShowPlayerError("Không mở được trình phát. Bấm Tải lại để thử lại.\n"+ex.Message);
  }finally{initializing=false;}
 }
 void OnProcessFailed(CoreWebView2ProcessFailedKind kind){
  bool browserExited=kind==CoreWebView2ProcessFailedKind.BrowserProcessExited;
  if(!browserExited&&kind!=CoreWebView2ProcessFailedKind.RenderProcessExited&&
     kind!=CoreWebView2ProcessFailedKind.RenderProcessUnresponsive&&
     kind!=CoreWebView2ProcessFailedKind.FrameRenderProcessExited)return;
  recreateOnReload|=browserExited||kind==CoreWebView2ProcessFailedKind.RenderProcessUnresponsive;
  if(recoveryQueued||IsDisposed)return;
  if(retriedCurrentAddress){
   if(kind!=CoreWebView2ProcessFailedKind.FrameRenderProcessExited)
    ShowPlayerError("Trình phát bị gián đoạn. Bấm Tải lại để mở lại tập này.");
   return;
  }
  retriedCurrentAddress=true;
  recoveryQueued=true;
  BeginInvoke(new Action(async ()=>{
   try {
    if(!IsDisposed)await RecoverPlayer(recreateOnReload);
   }finally{recoveryQueued=false;}
  }));
 }
 async System.Threading.Tasks.Task RecoverPlayer(bool recreate){
  if(IsDisposed||initializing)return;
  customFullscreen=false;nativeFullscreen=false;ApplyWindowFullscreen();
  playerError.Visible=false;web.Visible=true;
  caption.Text="Đang tải lại tập…";
  if(!recreate){
   try {web.Reload();return;}
   catch(InvalidOperationException){}
   catch(System.Runtime.InteropServices.COMException){}
  }
  recreateOnReload=false;
  pageRevision++;
  layout.Controls.Remove(web);
  web.Dispose();
  EmbeddedWebView.ResetEnvironment();
  web=new WebView2 {Dock=DockStyle.Fill};
  layout.Controls.Add(web,0,1);
  await Initialize();
 }
 async System.Threading.Tasks.Task ToggleFullscreen(){
  if(nativeFullscreen)return;
  if(customFullscreen){await ExitCustomFullscreen();return;}
  if(web.CoreWebView2==null||!web.Visible)return;
  try {
   var shown=await web.CoreWebView2.ExecuteScriptAsync(@"(() => {
    const target=document.querySelector('#video-player, .watch-player, video');
    if(!target)return false;
    target.setAttribute('data-so-fullscreen','');
    document.documentElement.classList.add('so-fullscreen-root');
    const style=document.createElement('style');
    style.id='so-fullscreen-style';
    style.textContent=
     'html.so-fullscreen-root,html.so-fullscreen-root body{overflow:hidden!important;background:#000!important;margin:0!important;padding:0!important}'+
     '[data-so-fullscreen]{position:fixed!important;inset:0!important;width:100vw!important;height:100vh!important;max-width:none!important;max-height:none!important;z-index:2147483647!important;background:#000!important;margin:0!important;padding:0!important;border:0!important;border-radius:0!important;outline:none!important;box-shadow:none!important}'+
     '[data-so-fullscreen] iframe,[data-so-fullscreen] video,[data-so-fullscreen] .player-container{width:100%!important;height:100%!important;max-height:none!important;object-fit:contain;margin:0!important;padding:0!important;border:0!important;border-radius:0!important;outline:none!important;box-shadow:none!important;display:block}';
    style.textContent += '#so-exit-fullscreen{position:fixed;top:12px;right:12px;z-index:2147483647;padding:7px 12px;color:#fff;background:#202020;border:1px solid #707070;border-radius:5px;font:14px sans-serif;cursor:pointer}';
    document.head.appendChild(style);
    const exitButton=document.createElement('button');
    exitButton.id='so-exit-fullscreen';
    exitButton.type='button';
    exitButton.textContent='Thoát toàn màn hình';
    exitButton.addEventListener('click',()=>chrome.webview.postMessage({kind:'fullscreen-exit'}));
    document.body.appendChild(exitButton);
    return true;
   })()");
   if(shown=="true"&&!IsDisposed){customFullscreen=true;ApplyWindowFullscreen();web.Focus();}
  }catch(InvalidOperationException){}
 }
 async System.Threading.Tasks.Task ExitCustomFullscreen(){
  customFullscreen=false;
  ApplyWindowFullscreen();
  if(web.CoreWebView2==null)return;
  try {
   await web.CoreWebView2.ExecuteScriptAsync("document.querySelector('[data-so-fullscreen]')?.removeAttribute('data-so-fullscreen'); document.documentElement.classList.remove('so-fullscreen-root'); document.getElementById('so-fullscreen-style')?.remove(); document.getElementById('so-exit-fullscreen')?.remove();");
  }catch(InvalidOperationException){}
 }
 void ApplyWindowFullscreen(){
  if(IsDisposed)return;
  var host=FindForm();
  if(host==null||host.IsDisposed)return;
  var requested=customFullscreen||nativeFullscreen;
  if(requested==windowFullscreen)return;
  windowFullscreen=requested;
  if(requested){
   previousWindowState=host.WindowState;
   previousBounds=host.WindowState==FormWindowState.Normal?host.Bounds:host.RestoreBounds;
   host.WindowState=FormWindowState.Normal;
   host.FormBorderStyle=FormBorderStyle.None;
   host.Bounds=Screen.FromControl(host).Bounds;
   layout.BackColor=Color.Black;
   playerTop.Visible=false;
   playerBottom.Visible=false;
   web.Margin=Padding.Empty;
   layout.RowStyles[0].Height=0;
   layout.RowStyles[2].Height=0;
  }else{
   host.FormBorderStyle=FormBorderStyle.Sizable;
   host.Bounds=previousBounds;
   host.WindowState=previousWindowState;
   layout.RowStyles[0].Height=44;
   layout.RowStyles[2].Height=44;
   web.Margin=new Padding(3);
   playerTop.Visible=true;
   playerBottom.Visible=true;
   layout.BackColor=SystemColors.Control;
  }
  fullscreenChanged(requested);
 }
 void ShowPlayerError(string message){
  if(IsDisposed)return;
  customFullscreen=false;nativeFullscreen=false;ApplyWindowFullscreen();
  caption.Text="Trình phát chưa sẵn sàng";
  mark.Enabled=false;episodes.Enabled=false;qualities.Enabled=false;
  previousEpisode.Enabled=nextEpisode.Enabled=false;
  web.Visible=false;
  playerError.Text=message;
  playerError.Visible=true;
  playerError.BringToFront();
 }
 bool Allowed(Uri uri){
  return (uri.Scheme=="https"||uri.Scheme=="http")&&
   (uri.Host==startUrl.Host||uri.Host=="yanhh3d.ee"||uri.Host=="www.yanhh3d.ee");
 }
 async System.Threading.Tasks.Task AddCurrentFilm(){
  if(web.CoreWebView2==null||addFromPage==null)return;
  try{
   int revision=pageRevision;
   var raw=await web.CoreWebView2.ExecuteScriptAsync(@"(() => {
    const episodes=Array.from(document.querySelectorAll('a.ep-item[data-ep]'));
    if(!episodes.length)return null;
    const filmTitle=document.querySelector('h1.film-name');
    const seriesPath=location.pathname.replace(/\/(?:tap|episode|ep)[-_/]?\d+(?:\.html?)?\/?$/i,'');
    const crumb=Array.from(document.querySelectorAll('.breadcrumb-item a')).find(a=>new URL(a.href).pathname.replace(/\/$/,'')===seriesPath.replace(/\/$/,''));
    const name=(filmTitle||crumb)?.textContent.trim();
    if(!name||!seriesPath||seriesPath==='/')return null;
    return {
     name,url:new URL(seriesPath,location.origin).href,
     poster:document.querySelector('meta[property=""og:image""]')?.content,
     latest:Math.max(0,...episodes.map(a=>Number((a.dataset.ep.match(/^tap-(\d+)/)||[])[1])||0))
    };
   })()");
   if(IsDisposed||revision!=pageRevision)return;
   var page=json.Deserialize<WebFilmSelection>(raw);
   if(page==null){caption.Text="Hãy mở trang một bộ phim";return;}
   var saved=addFromPage(page);
   if(saved!=null){film=saved;caption.Text="Đã có trong danh sách";}
  }catch(InvalidOperationException){}catch(ArgumentException){}
 }
 bool SameSeries(){
  Uri current;
  if(web.CoreWebView2==null||!Uri.TryCreate(web.CoreWebView2.Source,UriKind.Absolute,out current))return false;
  Uri series=startUrl;
  if(browsing&&(film==null||!Uri.TryCreate(film.Url,UriKind.Absolute,out series)))return false;
  if(!string.Equals(current.Host,series.Host,StringComparison.OrdinalIgnoreCase))return false;
  string pattern=@"/(?:tap|episode|ep)[-_/]?\d+(?:\.html?)?/?$";
  string expected=Regex.Replace(series.AbsolutePath,pattern,"",RegexOptions.IgnoreCase).TrimEnd('/');
  string actual=Regex.Replace(current.AbsolutePath,pattern,"",RegexOptions.IgnoreCase).TrimEnd('/');
  return expected.Length>0&&string.Equals(expected,actual,StringComparison.OrdinalIgnoreCase);
 }
 static int ReadEpisode(string value){
  var match=EpisodePattern.Match(Uri.UnescapeDataString(value??""));
  return match.Success?int.Parse(match.Groups[1].Value):0;
 }
 async System.Threading.Tasks.Task ReadPage(){
  int revision=pageRevision;
  try{
   var core=web.CoreWebView2;
   var result=await core.ExecuteScriptAsync(InspectPage);
   if(IsDisposed||revision!=pageRevision)return;
   var page=json.Deserialize<PlayerPage>(result);
   currentEpisode=ReadEpisode(new Uri(core.Source).AbsolutePath);
   if(currentEpisode==0)currentEpisode=ReadEpisode(core.DocumentTitle);
   var list=page==null||page.episodes==null?new Choice[0]:page.episodes;
   if(initialSelection&&film!=null&&currentEpisode==0&&list.Length>0){
    initialSelection=false;
    var next=list.Where(item=>item.number>film.Episode).OrderBy(item=>item.number).FirstOrDefault()
      ??list.OrderByDescending(item=>item.number).First();
    Uri uri;
    if(Uri.TryCreate(next.value,UriKind.Absolute,out uri)&&Allowed(uri)){core.Navigate(uri.AbsoluteUri);return;}
   }
   initialSelection=false;
   filling=true;
   try{
    episodes.Items.Clear();
    episodes.Items.AddRange(list.OrderBy(item=>item.number).Cast<object>().ToArray());
    episodes.SelectedItem=list.FirstOrDefault(item=>item.number==currentEpisode);
    episodes.Enabled=list.Length>0;
    var resolutions=page==null||page.qualities==null?new Choice[0]:page.qualities;
    qualities.Items.Clear();qualities.Items.AddRange(resolutions.Cast<object>().ToArray());
    var preferred=resolutions.FirstOrDefault(item=>item.value==selectedQuality);
    qualities.SelectedItem=preferred??resolutions.FirstOrDefault(item=>item.value==page.selectedQuality);
    qualities.Enabled=resolutions.Length>0;
    if(preferred!=null&&preferred.value!=page.selectedQuality)await ApplyQuality();
   }finally{filling=false;}
   if(IsDisposed||revision!=pageRevision)return;
   if(film==null||!SameSeries())caption.Text=currentEpisode>0?"Tập "+currentEpisode:"YanHH3D";
   else caption.Text=currentEpisode==0?"Chọn tập trên trang":"Tập "+currentEpisode+" · Đã xem "+film.Episode;
   mark.Enabled=film!=null&&currentEpisode>0&&SameSeries();
   previousEpisode.Enabled=AdjacentEpisode(-1)!=null;
   nextEpisode.Enabled=AdjacentEpisode(1)!=null;
  }catch(InvalidOperationException){}catch(ArgumentException){}catch(UriFormatException){}
 }
 async System.Threading.Tasks.Task ApplyQuality(){
  try{
   if(web.CoreWebView2==null||string.IsNullOrWhiteSpace(selectedQuality))return;
   await web.CoreWebView2.ExecuteScriptAsync("Array.from(document.querySelectorAll('#list_sv .btn3dsv[data-type]')).find(a=>a.dataset.type==="+json.Serialize(selectedQuality)+")?.click()");
  }catch(InvalidOperationException){}
 }
 void RecordProgress(){
  if(film==null||currentEpisode<=0||IsDisposed||!SameSeries())return;
  saveWatched(film,currentEpisode);
  caption.Text="Tập "+currentEpisode+" · Đã xem đến "+film.Episode;
 }
}
















