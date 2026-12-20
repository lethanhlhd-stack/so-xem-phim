using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Drawing;
using System.Windows.Forms;
using System.Collections.Generic;
using System.Xml.Serialization;

public enum FilmCategory {Automatic,Airing,Finished,Paused,Custom}
public class Film {
 public string Name {get;set;}
 public int Episode {get;set;}
 public int Day {get;set;}
 public string Url {get;set;}
 public string PosterUrl {get;set;}
 public int LatestEpisode {get;set;}
 public FilmCategory Category {get;set;}
}
public class FilmWindow : Form {
 static readonly string[] Days = {"Chưa xếp lịch","Thứ 2","Thứ 3","Thứ 4","Thứ 5","Thứ 6","Thứ 7","Chủ nhật","Đã chiếu hết"};
 readonly string file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"SoXemPhim","films.xml");
 readonly XmlSerializer serializer = new XmlSerializer(typeof(List<Film>));
 readonly DataGridView grid = new DataGridView();
 readonly Font movieTitleFont = new Font("Segoe UI",14,FontStyle.Bold);
 readonly TextBox search = new TextBox();
 readonly TabControl dayTabs = new TabControl();
 readonly ComboBox otherDays = new ComboBox();
 string[] filterLabels={"Đang chiếu","Đã chiếu hết","Tất cả","Tạm dừng chiếu","Phim tự chọn"};
 string FilterLabelFile {get {return Path.Combine(Path.GetDirectoryName(file),"filter-labels.json");}}
 readonly Dictionary<string,Image> covers = new Dictionary<string,Image>();
 int SelectedDay {get {
  if(otherDays.SelectedIndex>0)return new[]{0,8,-1,ExceptionsDay,CustomFilter}[otherDays.SelectedIndex];
  return dayTabs.SelectedIndex<0?0:(int)dayTabs.SelectedTab.Tag;
 }}
 readonly Label status = new Label();
 PlaybackBridge playback;
 FilmPlayer activePlayer;
 readonly Panel modesHost=new Panel {Dock=DockStyle.Fill};
 readonly FlowLayoutPanel modeBar=new FlowLayoutPanel {Dock=DockStyle.Top,Height=43,Padding=new Padding(12,3,0,0),BackColor=Color.FromArgb(236,242,238)};
 Control trackingView;
 Button trackingMode;
 Button watchingMode;
 bool watching;
 Film activeFilm;
 readonly Timer refreshTimer = new Timer {Interval=15*60*1000};
 const int ExceptionsDay=9;
 const int CustomFilter=10;
 readonly HashSet<string> importedFilmNames=new HashSet<string>();
 readonly List<WebFilm> onlineWeek = new List<WebFilm>();
 readonly Dictionary<string,string> coverSources=new Dictionary<string,string>();
 readonly object decoderLock=new object();
 readonly HashSet<int> refreshingDays = new HashSet<int>();
 bool loadingCovers;
 List<Film> films;
 [STAThread] public static void Main(string[] args) {
  EmbeddedWebView.Register();
  if(args.Length==1&&args[0]=="--player-test"){Environment.Exit(TestPlayer());return;}
  if(args.Length==1 && args[0]=="--test") {
   using(var window=new FilmWindow()) {
    if(window.films.Count<0 || window.grid.Columns.Count!=5 || window.importedFilmNames.Count!=31 || window.onlineWeek.GroupBy(item=>item.Day).Count()!=7 || window.onlineWeek.Any(item=>string.IsNullOrWhiteSpace(item.Poster)) || window.covers.Count!=window.onlineWeek.Select(item=>MatchName(item.Name)).Distinct().Count()) Environment.Exit(1);
   }
   return;
  }
  Application.EnableVisualStyles();
  Application.SetCompatibleTextRenderingDefault(false);
  Application.Run(new FilmWindow());
 }
 static int TestPlayer(){
  using(var player=new FilmPlayer(new Film {Name="Kiểm tra",Episode=0},new Uri("https://yanhh3d.ee/"),Path.GetTempPath(),(film,episode)=>{},fullscreen=>{}))
   return player.Controls.Count==1?0:1;
 }
 public FilmWindow() {
  Text="Sổ xem phim"; Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath); Size=new Size(880,610); MinimumSize=new Size(770,440);
  StartPosition=FormStartPosition.CenterScreen;
  Font=new Font("Segoe UI",11); BackColor=Color.FromArgb(236,242,238);
  var layout=new TableLayoutPanel {Dock=DockStyle.Fill,Padding=new Padding(20),RowCount=5,ColumnCount=1};
  layout.RowStyles.Add(new RowStyle(SizeType.Absolute,68));
  layout.RowStyles.Add(new RowStyle(SizeType.Absolute,52));
  layout.RowStyles.Add(new RowStyle(SizeType.Absolute,33));
  layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
  layout.RowStyles.Add(new RowStyle(SizeType.Absolute,34));
  trackingView=layout;
  Controls.Add(modesHost);
  Controls.Add(modeBar);
  modesHost.Controls.Add(trackingView);
  trackingMode=MakeButton("Theo dõi",()=>SetMode(false));
  watchingMode=MakeButton("Xem phim",()=>{if(activePlayer!=null&&!activePlayer.IsDisposed)SetMode(true);});
  modeBar.Controls.Add(trackingMode);
  modeBar.Controls.Add(watchingMode);
  SetMode(false);
  KeyPreview=true;
  KeyDown+=(sender,args)=>{if(watching&&activePlayer!=null)activePlayer.HandlePlaybackKey(args);};
  layout.Controls.Add(new Label {Text="Sổ xem phim",Dock=DockStyle.Fill,Padding=new Padding(16,0,0,0),TextAlign=ContentAlignment.MiddleLeft,Font=new Font("Segoe UI",26,FontStyle.Bold),BackColor=Color.FromArgb(23,61,51),ForeColor=Color.White},0,0);
  var toolbar=new FlowLayoutPanel {Dock=DockStyle.Fill,WrapContents=false};
  toolbar.Controls.Add(new Label {Text="Tìm phim",AutoSize=true,Margin=new Padding(0,8,8,0)});
  search.Width=128; toolbar.Controls.Add(search);

  toolbar.Controls.Add(MakeButton("＋ Thêm phim",()=>Edit(null)));
    var linkButton=MakeButton("Dán link",()=>{});
  linkButton.Click+=async (sender,args)=> {
   using(var prompt=new Form {Text="Dán link phim",ClientSize=new Size(510,110),StartPosition=FormStartPosition.CenterParent,Font=Font,MinimizeBox=false,MaximizeBox=false}) {
    var selected=Selected();
    var address=new TextBox {Left=12,Top=12,Width=480,Text=selected==null?"":selected.Url??""};
    address.SelectAll();
    var read=new Button {Text="Đọc link",Left=370,Top=52,Width=122,DialogResult=DialogResult.OK};
    prompt.Controls.AddRange(new Control[]{address,read}); prompt.AcceptButton=read;
    if(prompt.ShowDialog(this)!=DialogResult.OK) return;
    Uri uri;
    if(!Uri.TryCreate(address.Text.Trim(),UriKind.Absolute,out uri) || (uri.Scheme!="http" && uri.Scheme!="https")){
     MessageBox.Show(this,"Hãy dán link bắt đầu bằng http:// hoặc https://.");return;
    }
    linkButton.Enabled=false;
    status.Text="Đang đọc link…";
    string title="";
    try {
     using(var client=new HttpClient {Timeout=TimeSpan.FromSeconds(8)}) {
      client.MaxResponseContentBufferSize=3000000;
      var markup=await client.GetStringAsync(uri);
      title=WebUtility.HtmlDecode(Regex.Match(markup,@"<title\b[^>]*>(.*?)</title>",RegexOptions.IgnoreCase|RegexOptions.Singleline).Groups[1].Value).Trim();
     }
    } catch(HttpRequestException) {} catch(System.Threading.Tasks.TaskCanceledException) {}
    if(IsDisposed) return;
    linkButton.Enabled=true;
    var path=Uri.UnescapeDataString(uri.AbsolutePath);
    var segments=path.Split(new[]{'/'},StringSplitOptions.RemoveEmptyEntries);
    var episode=Regex.Match(title+ " " + path + uri.Query,@"(?:\btập\b|\btap\b|\bepisode\b|\bep\b)[\s=_/.-]*(\d{1,6})(?!\d)",RegexOptions.IgnoreCase);
    if(title.Length==0 && segments.Length>0){
     title=segments[segments.Length-1];
     var fileEpisode=Regex.Match(title,@"^(?:tap|episode|ep)[-_]?\d+(?:\.html?)?$",RegexOptions.IgnoreCase);
     if(fileEpisode.Success && segments.Length>1) title=segments[segments.Length-2];
     title=Regex.Replace(title,@"\.html?$","",RegexOptions.IgnoreCase).Replace('-',' ').Replace('_',' ');
    }
    title=Regex.Split(title,@"\s+(?:[|–—]|-\s)|\b(?:tập|tap|episode|ep)\b[\s=_/.-]*\d",RegexOptions.IgnoreCase)[0].Trim();
    int number=episode.Success?int.Parse(episode.Groups[1].Value):0;
    var existing=films.FirstOrDefault(item=>string.Equals(item.Name,title,StringComparison.CurrentCultureIgnoreCase));
    RefreshRows();
    Edit(existing,title,episode.Success?(int?)number:null,uri.AbsoluteUri);
   }
  };
  toolbar.Controls.Add(linkButton);
  var scheduleButton=MakeButton("Làm mới lịch",()=>RefreshWeek());
  refreshTimer.Tick+=(sender,args)=>RefreshWeek();
  Shown+=(sender,args)=>{
   RefreshWeek();
   refreshTimer.Start();
   try {playback=new PlaybackBridge(
    (url,title)=>{if(!IsDisposed) Invoke(new Action(()=>SavePlayback(url,title)));},
    day=>{if(!IsDisposed) Invoke(new Action(()=>SelectWebDay(day)));});}
   catch(System.Net.Sockets.SocketException){status.Text="Không mở được kết nối trình duyệt.";}
  };
  FormClosed+=(sender,args)=>{if(activePlayer!=null&&!activePlayer.IsDisposed)activePlayer.Dispose();refreshTimer.Dispose();if(playback!=null)playback.Dispose();foreach(var cover in covers.Values)cover.Dispose();movieTitleFont.Dispose();};
  toolbar.Controls.Add(scheduleButton);
  var browseButton=MakeButton("Mở trang web",()=>OpenPlayer(null,new Uri("https://yanhh3d.ee/")));
  browseButton.Visible=false;
  toolbar.Controls.Add(browseButton);
  layout.Controls.Add(toolbar,0,1);

  dayTabs.Dock=DockStyle.Fill;
  dayTabs.Margin=Padding.Empty;
  dayTabs.SizeMode=TabSizeMode.Fixed;
  dayTabs.ItemSize=new Size(90,27);
  dayTabs.AccessibleName="Lịch xem theo ngày";
  foreach(int day in new[]{1,2,3,4,5,6,7}){
   dayTabs.TabPages.Add(new TabPage(day<0?"Tất cả":Days[day]) {Tag=day});
  }
  int today=(int)DateTime.Now.DayOfWeek;
  dayTabs.SelectedIndex=today==0?6:today-1;
  var daysRow=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=3,RowCount=1,Margin=Padding.Empty};
  daysRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
  daysRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,154));
  daysRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,35));
  otherDays.Dock=DockStyle.Fill;otherDays.DropDownStyle=ComboBoxStyle.DropDownList;
  otherDays.AccessibleName="Các mục lịch khác";
  LoadFilterLabels();
  otherDays.Items.AddRange(filterLabels);
  otherDays.SelectedIndex=0;
  var renameFilter=MakeButton("✎",RenameFilter);
  renameFilter.AccessibleName="Đổi tên mục đang chọn";
  renameFilter.AutoSize=false;renameFilter.Dock=DockStyle.Fill;renameFilter.Margin=new Padding(1,1,1,4);
  daysRow.Controls.Add(dayTabs,0,0);daysRow.Controls.Add(otherDays,1,0);
  daysRow.Controls.Add(renameFilter,2,0);
  int tabWidth=90;
  bool resizingTabs=false;
  Action sizeTabs=()=>{
   int width=Math.Max(1,(daysRow.ClientSize.Width-197)/7);
   if(resizingTabs||width==tabWidth)return;
   resizingTabs=true;
   tabWidth=width;
   try {dayTabs.ItemSize=new Size(width,27);} finally {resizingTabs=false;}
  };
  daysRow.SizeChanged+=(sender,args)=>sizeTabs();
  layout.Controls.Add(daysRow,0,2);
  Shown+=(sender,args)=>sizeTabs();
  grid.Dock=DockStyle.Fill; grid.BackgroundColor=Color.White; grid.BorderStyle=BorderStyle.None;
  grid.AllowUserToAddRows=false; grid.AllowUserToDeleteRows=false; grid.AllowUserToResizeRows=false;
  grid.RowHeadersVisible=false; grid.RowTemplate.Height=104; grid.DefaultCellStyle.Font=new Font("Segoe UI",12); grid.ReadOnly=true;
  grid.EnableHeadersVisualStyles=false;
  grid.ColumnHeadersHeight=36;
  grid.ColumnHeadersDefaultCellStyle.BackColor=Color.FromArgb(37,79,66);
  grid.ColumnHeadersDefaultCellStyle.ForeColor=Color.White;
  grid.DefaultCellStyle.SelectionBackColor=Color.FromArgb(206,232,216);
  grid.DefaultCellStyle.SelectionForeColor=Color.FromArgb(20,49,39);
  grid.AlternatingRowsDefaultCellStyle.BackColor=Color.FromArgb(245,249,246);
  grid.CellBorderStyle=DataGridViewCellBorderStyle.SingleHorizontal;
  grid.GridColor=Color.FromArgb(223,233,227);
  grid.CellPainting+=PaintTitle;
  grid.SelectionMode=DataGridViewSelectionMode.FullRowSelect; grid.MultiSelect=false;
  grid.Columns.Add(new DataGridViewTextBoxColumn {HeaderText="Lịch xem",Width=125});
  grid.Columns.Add(new DataGridViewTextBoxColumn {HeaderText="Tên phim",AutoSizeMode=DataGridViewAutoSizeColumnMode.Fill,MinimumWidth=150,FillWeight=70});
  grid.Columns.Add(new DataGridViewTextBoxColumn {HeaderText="Tập đã xem",Width=110});
  grid.Columns.Add(new DataGridViewTextBoxColumn {HeaderText="Tập mới nhất",Width=110});
  grid.Columns.Add(new DataGridViewButtonColumn {HeaderText="",Text="+1 tập",UseColumnTextForButtonValue=true,Width=86});
  grid.CellContentClick+=(s,e)=> {
   if(e.RowIndex<0)return;
   var film=(Film)grid.Rows[e.RowIndex].Tag;
   if(e.ColumnIndex!=4)return;
   if(film.Episode<999999) Change(()=>film.Episode++,()=>film.Episode--);
  };
  grid.CellMouseClick+=(sender,args)=>{
   if(args.Button==MouseButtons.Left&&OverPlayIcon(args))PlayFilm((Film)grid.Rows[args.RowIndex].Tag);
  };
  grid.CellMouseMove+=(sender,args)=>grid.Cursor=OverPlayIcon(args)?Cursors.Hand:Cursors.Default;
  grid.MouseLeave+=(sender,args)=>grid.Cursor=Cursors.Default;
  grid.CellDoubleClick+=(s,e)=> { if(e.RowIndex>=0 && e.ColumnIndex>=0 && e.ColumnIndex<4 && e.ColumnIndex!=1) EditSelected((Film)grid.Rows[e.RowIndex].Tag); };
  layout.Controls.Add(grid,0,3);
  var footer=new FlowLayoutPanel {Dock=DockStyle.Fill,WrapContents=false};
  footer.Controls.Add(MakeButton("Chuyển mục",()=>{var film=Selected();if(film!=null)MoveFilm(film);}));
  footer.Controls.Add(MakeButton("Sửa phim",()=>{var film=Selected();if(film!=null)EditSelected(film);}));
  footer.Controls.Add(MakeButton("Xóa phim",()=>{var film=Selected();if(film!=null && films.Contains(film))Delete(film);}));
  status.AutoSize=true; status.Margin=new Padding(10,8,0,0); footer.Controls.Add(status);
  layout.Controls.Add(footer,0,4);

  films=Seed();
  try {if(File.Exists(file)) using(var stream=File.OpenRead(file)) films=(List<Film>)serializer.Deserialize(stream);}
  catch(Exception ex) {MessageBox.Show(this,ex.Message,"Không đọc được dữ liệu đã lưu"); Close(); throw;}
  using(var stream=typeof(FilmWindow).Assembly.GetManifestResourceStream("week-snapshot.json"))
  using(var reader=new StreamReader(stream)){
   var days=new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<string[]>(reader.ReadToEnd());
   for(int i=0;i<days.Length;i++)onlineWeek.AddRange(WebSchedule.Parse(days[i],i+1));
  }
  using(var stream=typeof(FilmWindow).Assembly.GetManifestResourceStream("imported-film-names.txt"))
  using(var reader=new StreamReader(stream)){
   string name;
   while((name=reader.ReadLine())!=null)importedFilmNames.Add(MatchName(name));
  }
  LoadBundledCovers();
  search.TextChanged+=(s,e)=>RefreshRows();
  dayTabs.SelectedIndexChanged+=(s,e)=>{otherDays.SelectedIndex=0;RefreshRows();};
  dayTabs.MouseDown+=(s,e)=>{for(int index=0;index<dayTabs.TabCount;index++)if(dayTabs.GetTabRect(index).Contains(e.Location)){otherDays.SelectedIndex=0;break;}};
  otherDays.SelectedIndexChanged+=(s,e)=>{browseButton.Visible=SelectedDay==CustomFilter;RefreshRows();};
  RefreshRows();
 }
 static Rectangle PlayIconBounds(int rowHeight){
  return new Rectangle(9,(rowHeight-32)/2,32,32);
 }
 bool OverPlayIcon(DataGridViewCellMouseEventArgs args){
  return args.ColumnIndex==1&&args.RowIndex>=0&&
   PlayIconBounds(grid.Rows[args.RowIndex].Height).Contains(args.Location);
 }
 void PaintTitle(object sender,DataGridViewCellPaintingEventArgs e){
  if(e.ColumnIndex!=1||e.RowIndex<0)return;
  var film=grid.Rows[e.RowIndex].Tag as Film;
  if(film==null)return;
  e.Paint(e.ClipBounds,DataGridViewPaintParts.Background|DataGridViewPaintParts.SelectionBackground|DataGridViewPaintParts.Border);
  var play=PlayIconBounds(e.CellBounds.Height);
  play.Offset(e.CellBounds.Location);
  var smoothing=e.Graphics.SmoothingMode;
  try{
   e.Graphics.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
   using(var brush=new SolidBrush(Color.FromArgb(28,95,72)))e.Graphics.FillEllipse(brush,play);
   e.Graphics.FillPolygon(Brushes.White,new[]{new Point(play.Left+12,play.Top+9),new Point(play.Left+12,play.Top+23),new Point(play.Left+23,play.Top+16)});
  }finally{e.Graphics.SmoothingMode=smoothing;}
  var box=new Rectangle(play.Right+10,e.CellBounds.Top+10,56,84);
  Image poster;
  if(covers.TryGetValue(MatchName(film.Name),out poster))e.Graphics.DrawImage(poster,box);
  else {
   Color[] colors={Color.FromArgb(44,96,80),Color.FromArgb(72,70,102),Color.FromArgb(110,74,53),Color.FromArgb(47,80,106)};
   var initials=string.Concat(film.Name.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries).Take(2).Select(word=>char.ToUpper(word[0])));
   using(var brush=new SolidBrush(colors[film.Name.Length%colors.Length]))e.Graphics.FillRectangle(brush,box);
   TextRenderer.DrawText(e.Graphics,initials,Font,box,Color.White,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
  }
  var text=new Rectangle(box.Right+12,e.CellBounds.Top,e.CellBounds.Right-box.Right-19,e.CellBounds.Height);
  TextRenderer.DrawText(e.Graphics,film.Name,movieTitleFont,text,Color.FromArgb(17,91,66),
   TextFormatFlags.VerticalCenter|TextFormatFlags.WordBreak|TextFormatFlags.EndEllipsis);
  e.Handled=true;
 }
 void PlayFilm(Film film){
  var webFilm=onlineWeek.FirstOrDefault(item=>MatchName(item.Name)==MatchName(film.Name));
  Uri address;
  if(!Uri.TryCreate(string.IsNullOrWhiteSpace(film.Url)?(webFilm==null?null:webFilm.Url):film.Url,UriKind.Absolute,out address)
    ||(address.Scheme!="https"&&address.Scheme!="http")){
   MessageBox.Show(this,"Thêm đường dẫn trang phim để xem ngay trong app.","Thêm link phim");
   Edit(film);
   return;
  }
  OpenPlayer(film,address);
 }
 void OpenPlayer(Film film,Uri address){
  if(activePlayer!=null&&!activePlayer.IsDisposed){
   if(activeFilm==film){SetMode(true);return;}
   modesHost.Controls.Remove(activePlayer);
   activePlayer.Dispose();
  }
  activeFilm=film;
  var player=new FilmPlayer(film,address,Path.GetDirectoryName(file),(viewed,episode)=>{
   if(viewed==null)return;
   var saved=films.FirstOrDefault(item=>item==viewed||MatchName(item.Name)==MatchName(viewed.Name));
   if(saved==null||episode<=saved.Episode)return;
   int previous=saved.Episode;
   if(Change(()=>saved.Episode=episode,()=>saved.Episode=previous))viewed.Episode=episode;
  },fullscreen=>modeBar.Visible=!fullscreen,film==null?(Func<WebFilmSelection,Film>)AddFilmFromWeb:null);
  activePlayer=player;
  modesHost.Controls.Add(player);
  SetMode(true);
  player.Start();
 }
 Film AddFilmFromWeb(WebFilmSelection page){
  Uri address;
  if(string.IsNullOrWhiteSpace(page.name)||!Uri.TryCreate(page.url,UriKind.Absolute,out address)
     ||address.Scheme!="https"||address.Host!="yanhh3d.ee")return null;
  var saved=films.FirstOrDefault(item=>MatchName(item.Name)==MatchName(page.name)||item.Url==address.AbsoluteUri);
  if(saved!=null){
   var oldUrl=saved.Url;
   var oldPoster=saved.PosterUrl;
   int oldLatest=saved.LatestEpisode;
   var newUrl=string.IsNullOrWhiteSpace(oldUrl)?address.AbsoluteUri:oldUrl;
   var newPoster=string.IsNullOrWhiteSpace(oldPoster)?page.poster:oldPoster;
   int newLatest=Math.Max(oldLatest,page.latest);
   if(newUrl==oldUrl&&newPoster==oldPoster&&newLatest==oldLatest)return saved;
   if(!Change(()=>{
      saved.Url=newUrl;saved.PosterUrl=newPoster;saved.LatestEpisode=newLatest;
     },()=>{
      saved.Url=oldUrl;saved.PosterUrl=oldPoster;saved.LatestEpisode=oldLatest;
     }))return null;
   LoadCovers();
   return saved;
  }
  var film=new Film {Name=page.name,Url=address.AbsoluteUri,PosterUrl=page.poster,LatestEpisode=page.latest};
  if(!Change(()=>films.Add(film),()=>films.Remove(film)))return null;
  LoadCovers();
  return film;
 }
 void LoadFilterLabels(){
  try {
   if(!File.Exists(FilterLabelFile))return;
   var labels=new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<string[]>(File.ReadAllText(FilterLabelFile));
   if(labels!=null&&labels.Length==filterLabels.Length&&labels.All(label=>!string.IsNullOrWhiteSpace(label)&&label.Length<=32))
    filterLabels=labels;
  }catch(IOException){}catch(UnauthorizedAccessException){}catch(ArgumentException){}catch(InvalidOperationException){}
 }
 void RenameFilter(){
  int selected=otherDays.SelectedIndex;
  if(selected<0)return;
  using(var dialog=new Form {Text="Đổi tên mục",Font=Font,ClientSize=new Size(405,108),StartPosition=FormStartPosition.CenterParent,
     FormBorderStyle=FormBorderStyle.FixedDialog,MinimizeBox=false,MaximizeBox=false,ShowInTaskbar=false}){
   var label=new TextBox {Left=12,Top=12,Width=380,MaxLength=32,Text=filterLabels[selected],AccessibleName="Tên mục"};
   label.SelectAll();
   var cancel=new Button {Text="Hủy",Bounds=new Rectangle(209,57,88,34),DialogResult=DialogResult.Cancel};
   var save=MakeButton("Lưu",()=>{
    var name=label.Text.Trim();
    if(name.Length==0||filterLabels.Where((value,index)=>index!=selected).Any(value=>string.Equals(value,name,StringComparison.CurrentCultureIgnoreCase))){
     MessageBox.Show(dialog,"Nhập tên riêng cho mục này.","Đổi tên mục");label.Focus();return;
    }
    var labels=(string[])filterLabels.Clone();
    labels[selected]=name;
    var path=FilterLabelFile;
    var temporary=path+"."+Guid.NewGuid().ToString("N")+".tmp";
    try{
     Directory.CreateDirectory(Path.GetDirectoryName(path));
     var json=new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(labels);
     File.WriteAllText(temporary,json);
     if(File.Exists(path))File.Replace(temporary,path,null);else File.Move(temporary,path);
    }catch(IOException ex){MessageBox.Show(dialog,ex.Message,"Không lưu được tên mục");return;}
     catch(UnauthorizedAccessException ex){MessageBox.Show(dialog,ex.Message,"Không lưu được tên mục");return;}
    filterLabels=labels;
    otherDays.Items[selected]=name;
    otherDays.SelectedIndex=selected;
    dialog.DialogResult=DialogResult.OK;
   });
   save.AutoSize=false;save.Bounds=new Rectangle(305,57,88,34);
   dialog.Controls.AddRange(new Control[]{label,cancel,save});
   dialog.AcceptButton=save;dialog.CancelButton=cancel;
   dialog.ShowDialog(this);
  }
 }
 void MoveFilm(Film film){
  using(var dialog=new Form {Text="Chuyển mục · "+film.Name,Font=Font,ClientSize=new Size(420,174),
     StartPosition=FormStartPosition.CenterParent,FormBorderStyle=FormBorderStyle.FixedDialog,
     MinimizeBox=false,MaximizeBox=false,ShowInTaskbar=false}){
   var destination=new ComboBox {Left=14,Top=33,Width=390,DropDownStyle=ComboBoxStyle.DropDownList,AccessibleName="Mục đích"};
   destination.Items.AddRange(new[]{filterLabels[0],filterLabels[1],filterLabels[3],filterLabels[4]});
   destination.SelectedIndex=film.Category!=FilmCategory.Automatic?(int)film.Category-1:
    SelectedDay==8?1:SelectedDay==ExceptionsDay?2:SelectedDay==CustomFilter?3:0;
   var dayLabel=new Label {Left=14,Top=68,AutoSize=true,Text="Ngày chiếu"};
   var day=new ComboBox {Left=14,Top=88,Width=185,DropDownStyle=ComboBoxStyle.DropDownList,AccessibleName="Ngày chiếu"};
   day.Items.AddRange(Days.Skip(1).Take(7).ToArray());
   var webDay=onlineWeek.FirstOrDefault(item=>MatchName(item.Name)==MatchName(film.Name));
   int today=((int)DateTime.Now.DayOfWeek+6)%7+1;
   day.SelectedIndex=(film.Day>=1&&film.Day<=7?film.Day:webDay!=null?webDay.Day:today)-1;
   Action selectDay=()=>day.Visible=dayLabel.Visible=destination.SelectedIndex==0;
   destination.SelectedIndexChanged+=(sender,args)=>selectDay();
   selectDay();
   var save=MakeButton("Chuyển",()=>{
    var previous=film.Category;
    int previousDay=film.Day;
    var category=(FilmCategory)(destination.SelectedIndex+1);
    int movedDay=category==FilmCategory.Airing?day.SelectedIndex+1:film.Day;
    if(!Change(()=>{film.Category=category;film.Day=movedDay;},()=>{film.Category=previous;film.Day=previousDay;}))return;
    if(category==FilmCategory.Airing){dayTabs.SelectedIndex=movedDay-1;otherDays.SelectedIndex=0;}
    else otherDays.SelectedIndex=category==FilmCategory.Finished?1:category==FilmCategory.Paused?3:4;
    RefreshRows();
    dialog.DialogResult=DialogResult.OK;
   });
   save.AutoSize=false;save.Bounds=new Rectangle(316,125,88,34);
   var cancel=new Button {Text="Hủy",Bounds=new Rectangle(220,125,88,34),DialogResult=DialogResult.Cancel};
   dialog.Controls.AddRange(new Control[]{new Label {Text="Chuyển phim sang",Left=14,Top=10,AutoSize=true},destination,dayLabel,day,save,cancel});
   dialog.AcceptButton=save;dialog.CancelButton=cancel;
   dialog.ShowDialog(this);
  }
 }
 void SetMode(bool showPlayer){
  watching=showPlayer;
  trackingView.Visible=!watching;
  if(activePlayer!=null){
   activePlayer.Visible=watching;
   if(watching)activePlayer.BringToFront();
   else activePlayer.Pause();
  }
  watchingMode.Enabled=activePlayer!=null&&!activePlayer.IsDisposed;
  trackingMode.BackColor=watching?SystemColors.Control:Color.FromArgb(206,232,216);
  watchingMode.BackColor=watching?Color.FromArgb(206,232,216):SystemColors.Control;
  Text=watching?(activeFilm==null?"YanHH3D":activeFilm.Name)+" · Sổ xem phim":"Sổ xem phim";
 }
 void EditSelected(Film film){
  if(films.Contains(film)){Edit(film);return;}
  Edit(null,film.Name,null,film.Url);
 }
 void SelectWebDay(int day){
  if(day<1||day>7)return;
  otherDays.SelectedIndex=0;
  dayTabs.SelectedIndex=day-1;
  if(WindowState==FormWindowState.Minimized)WindowState=FormWindowState.Normal;
  RefreshDay(day);
 }
 async void RefreshWeek(){
  var tasks=Enumerable.Range(1,7).Select(UpdateDay).ToArray();
  LoadCovers();
  await System.Threading.Tasks.Task.WhenAll(tasks);
  if(IsDisposed)return;
  RefreshRows();
  LoadCovers();
 }
 async void RefreshDay(int day){
  await UpdateDay(day);
  if(IsDisposed)return;
  RefreshRows();
  LoadCovers();
 }
 async System.Threading.Tasks.Task UpdateDay(int day){
  if(!refreshingDays.Add(day))return;
  try {
   using(var client=new HttpClient {Timeout=TimeSpan.FromSeconds(12),MaxResponseContentBufferSize=1000000}){
    client.DefaultRequestHeaders.Add("X-Requested-With","XMLHttpRequest");
    client.DefaultRequestHeaders.Add("Origin","https://yanhh3d.ee");
    client.DefaultRequestHeaders.Referrer=new Uri("https://yanhh3d.ee/");
    var items=await WebSchedule.Fetch(client,day);
    if(IsDisposed)return;
    onlineWeek.RemoveAll(item=>item.Day==day);
    onlineWeek.AddRange(items);
   }
  } catch(HttpRequestException) {} catch(System.Threading.Tasks.TaskCanceledException) {}
    catch(FormatException) {} catch(ArgumentException) {} catch(InvalidOperationException) {}
  finally {refreshingDays.Remove(day);}
 }
 static string Hash(string value){
  using(var sha=System.Security.Cryptography.SHA256.Create())
   return BitConverter.ToString(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(value))).Replace("-","").ToLowerInvariant();
 }
 void LoadBundledCovers(){
  using(var bytes=typeof(FilmWindow).Assembly.GetManifestResourceStream("posters.zip"))
  using(var archive=new System.IO.Compression.ZipArchive(bytes)){
   foreach(var item in onlineWeek){
    string name=MatchName(item.Name);
    if(covers.ContainsKey(name)||string.IsNullOrEmpty(item.Poster))continue;
    var entry=archive.GetEntry(Hash(item.Poster)+".png");
    if(entry==null)continue;
    using(var entryStream=entry.Open())
    using(var image=new MemoryStream()){
     entryStream.CopyTo(image);image.Position=0;
     using(var source=Image.FromStream(image)){covers[name]=new Bitmap(source);coverSources[name]=item.Poster;}
    }
   }
  }
 }
 Bitmap DecodeCover(byte[] bytes){
  if(bytes.Length<12||System.Text.Encoding.ASCII.GetString(bytes,8,4)!="WEBP"){
   using(var stream=new MemoryStream(bytes))
   using(var source=Image.FromStream(stream))return new Bitmap(source,80,120);
  }
  var folder=Path.Combine(Path.GetDirectoryName(file),"WebP-1.6.0");
  Directory.CreateDirectory(folder);
  var decoder=Path.Combine(folder,"dwebp.exe");
  lock(decoderLock) if(!File.Exists(decoder)){
   foreach(var name in new[]{"dwebp.exe","webp-COPYING","webp-PATENTS"}){
    using(var resource=typeof(FilmWindow).Assembly.GetManifestResourceStream(name))
    using(var output=File.Create(Path.Combine(folder,name)))resource.CopyTo(output);
   }
  }
  var path=Path.Combine(folder,Guid.NewGuid().ToString("N"));
  try {
   File.WriteAllBytes(path+".webp",bytes);
   var info=new System.Diagnostics.ProcessStartInfo(decoder,
     "\""+path+".webp\" -resize 96 144 -quiet -o \""+path+".png\"")
     {UseShellExecute=false,CreateNoWindow=true};
   using(var process=System.Diagnostics.Process.Start(info)){
    if(!process.WaitForExit(5000)){process.Kill();throw new IOException("Hết thời gian đọc ảnh.");}
    if(process.ExitCode!=0)throw new IOException("Không đọc được ảnh WebP.");
   }
   using(var source=Image.FromFile(path+".png"))return new Bitmap(source);
  } finally {
   File.Delete(path+".webp");
   File.Delete(path+".png");
  }
 }
 async void LoadCovers(){
  if(loadingCovers)return;
  loadingCovers=true;
  var trackedNames=new HashSet<string>(films.Select(item=>MatchName(item.Name)));
  var candidates=onlineWeek.Where(item=>!string.IsNullOrEmpty(item.Poster)&&trackedNames.Contains(MatchName(item.Name)))
   .GroupBy(item=>MatchName(item.Name)).ToDictionary(group=>group.Key,group=>group.First().Poster);
  try {
  foreach(var film in films.Where(item=>!string.IsNullOrWhiteSpace(item.PosterUrl))){
   var name=MatchName(film.Name);
   if(!candidates.ContainsKey(name))candidates[name]=film.PosterUrl;
  }
  using(var limit=new System.Threading.SemaphoreSlim(4))
  using(var http=new HttpClient {Timeout=TimeSpan.FromSeconds(6),MaxResponseContentBufferSize=1500000}){
   var jobs=candidates.Keys.Where(name=>!coverSources.ContainsKey(name)||coverSources[name]!=candidates[name]).Select(async name=>{
    Uri address;
    if(!Uri.TryCreate(new Uri("https://yanhh3d.ee/"),candidates[name],out address)||
       address.Scheme!="https"||address.Host!="yanhh3d.ee"||!address.AbsolutePath.StartsWith("/wp-content/uploads/"))return;
    await limit.WaitAsync();
    try {
     if(IsDisposed)return;
     var bytes=await http.GetByteArrayAsync(address);
     var image=await System.Threading.Tasks.Task.Run(()=>DecodeCover(bytes));
     if(IsDisposed){image.Dispose();return;}
     Image previous;
     if(covers.TryGetValue(name,out previous))previous.Dispose();
     covers[name]=image;
     coverSources[name]=candidates[name];
     grid.Invalidate();
    } catch(HttpRequestException) {} catch(System.Threading.Tasks.TaskCanceledException) {}
      catch(NotSupportedException) {} catch(IOException) {} catch(System.ComponentModel.Win32Exception) {} catch(ArgumentException) {} catch(System.Runtime.InteropServices.COMException) {}
    finally {limit.Release();}
   });
   await System.Threading.Tasks.Task.WhenAll(jobs);
  }
  } finally {loadingCovers=false;}
 }
 static string MatchName(string name){
  var text=name.ToLowerInvariant().Normalize(System.Text.NormalizationForm.FormD).Replace('đ','d');
  text=Regex.Replace(text,@"\p{M}","");
  return Regex.Replace(text,@"[^a-z0-9]+"," ").Trim();
 }
 void SavePlayback(string url,string title){
  var page=new Uri(url);
  var path=Uri.UnescapeDataString(page.AbsolutePath);
  var number=Regex.Match(path+" "+page.Query+" "+title,@"(?:\btập\b|\btap\b|\bepisode\b|\bep\b)[\s=_/.-]*(\d{1,6})(?!\d)",RegexOptions.IgnoreCase);
  if(!number.Success)return;
  int episode=int.Parse(number.Groups[1].Value);
  var pathName=" "+MatchName(path)+" ";
  var titleName=" "+MatchName(title)+" ";
  var film=films.Where(item=>{
   var name=" "+MatchName(item.Name)+" ";
   return pathName.Contains(name)||titleName.Contains(name);
  }).OrderByDescending(item=>item.Name.Length).FirstOrDefault();
  if(film==null||episode<=film.Episode)return;
  int previous=film.Episode;
  if(Change(()=>film.Episode=episode,()=>film.Episode=previous))
   status.Text="Đã lưu tự động tập "+episode+" · "+film.Name;
 }
 Film Selected(){return grid.CurrentRow==null?null:grid.CurrentRow.Tag as Film;}
 static Button MakeButton(string text,Action action){
  var button=new Button {Text=text,AutoSize=true,Height=32};
  button.Click+=(s,e)=>action();
  return button;
 }
 static string AvailableEpisode(Film film,Dictionary<string,int> online){
  int listed;
  online.TryGetValue(MatchName(film.Name),out listed);
  int number=Math.Max(film.LatestEpisode,listed);
  return number>0?number.ToString():"—";
 }
 void RefreshRows(){
  var selected=Selected();
  grid.Rows.Clear();
  int day=SelectedDay;
  var compare=System.Globalization.CultureInfo.GetCultureInfo("vi-VN").CompareInfo;
  var scheduled=onlineWeek.Where(item=>item.Day==day).GroupBy(item=>MatchName(item.Name))
   .ToDictionary(group=>group.Key,group=>group.First());
  var available=onlineWeek.GroupBy(item=>MatchName(item.Name)).ToDictionary(group=>group.Key,group=>group.Max(item=>item.Episode));
  foreach(var film in films.OrderBy(item=>item.Day)){
   string filmName=MatchName(film.Name);
   bool exception=importedFilmNames.Contains(filmName)&&!available.ContainsKey(filmName);
   if(day>=0&&film.Category!=FilmCategory.Automatic){
    if(film.Category==FilmCategory.Airing&&(day<1||day>7||film.Day!=day))continue;
    if(film.Category==FilmCategory.Finished&&day!=8)continue;
    if(film.Category==FilmCategory.Paused&&day!=ExceptionsDay)continue;
    if(film.Category==FilmCategory.Custom&&day!=CustomFilter)continue;
   }else if(day==CustomFilter){if(importedFilmNames.Contains(filmName))continue;}
   else if(day==ExceptionsDay){if(!exception)continue;}
   else if(day>=0 && (film.Day!=day && !scheduled.ContainsKey(filmName) || day>=1 && day<=7 && exception))continue;
   if(compare.IndexOf(film.Name.Replace('đ','d').Replace('Đ','D'),search.Text.Trim().Replace('đ','d').Replace('Đ','D'),
      System.Globalization.CompareOptions.IgnoreCase|System.Globalization.CompareOptions.IgnoreNonSpace)<0) continue;
   string schedule=film.Category==FilmCategory.Finished?filterLabels[1]:
    film.Category==FilmCategory.Paused?filterLabels[3]:film.Category==FilmCategory.Custom?filterLabels[4]:
    Days[day>=1&&day<=7?day:film.Day];
   var row=grid.Rows[grid.Rows.Add(schedule,film.Name,film.Episode.ToString(),AvailableEpisode(film,available))];
   row.Tag=film;
   if(film==selected) grid.CurrentCell=row.Cells[0];
  }
  status.Text=grid.Rows.Count+" / "+films.Count+" phim";
 }
 bool Change(Action change,Action undo){
  change();
  try {
   Directory.CreateDirectory(Path.GetDirectoryName(file));
   var temporary=file+".tmp";
   using(var stream=File.Create(temporary)) serializer.Serialize(stream,films);
   if(File.Exists(file)) File.Replace(temporary,file,null); else File.Move(temporary,file);
  } catch(Exception ex) {
   undo();
   MessageBox.Show(this,ex.Message,"Không lưu được");
   return false;
  }
  RefreshRows();
  return true;
 }
 void Delete(Film film){
  if(MessageBox.Show(this,"Xóa “"+film.Name+"” khỏi danh sách?","Xóa phim",
   MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes) return;
  int index=films.IndexOf(film);
  Change(()=>films.RemoveAt(index),()=>films.Insert(index,film));
 }
 void Edit(Film film,string importedName=null,int? importedEpisode=null,string importedUrl=null){
  using(var dialog=new Form {Text=film==null?"Thêm phim":"Sửa phim",ClientSize=new Size(420,304),
      StartPosition=FormStartPosition.CenterParent,FormBorderStyle=FormBorderStyle.FixedDialog,
      MinimizeBox=false,MaximizeBox=false,Font=Font}){
   var name=new TextBox {Left=18,Top=38,Width=384,Text=film==null?(importedName??""):film.Name,MaxLength=160};
   var episode=new NumericUpDown {Left=18,Top=108,Width=145,Maximum=999999,Value=importedEpisode??(film==null?0:film.Episode)};
   var day=new ComboBox {Left=185,Top=108,Width=217,DropDownStyle=ComboBoxStyle.DropDownList};
   day.Items.AddRange(Days); day.SelectedIndex=film==null?(SelectedDay>=0 && SelectedDay<Days.Length?SelectedDay:0):film.Day;
   var link=new TextBox {Left=18,Top=183,Width=384,Text=importedUrl??(film==null?"":film.Url??"")};
   var save=MakeButton("Lưu",()=>{
    if(string.IsNullOrWhiteSpace(name.Text)){MessageBox.Show(dialog,"Nhập tên phim.");name.Focus();return;}
    string address=link.Text.Trim();
    Uri uri;
    if(address.Length>0 && (!Uri.TryCreate(address,UriKind.Absolute,out uri) || (uri.Scheme!="http" && uri.Scheme!="https"))){
     MessageBox.Show(dialog,"Link phim cần bắt đầu bằng http:// hoặc https://.");link.Focus();return;
    }
    var updated=new Film {Name=name.Text.Trim(),Episode=(int)episode.Value,Day=day.SelectedIndex,Url=address,PosterUrl=film==null?null:film.PosterUrl,LatestEpisode=film==null?0:film.LatestEpisode,Category=film==null?FilmCategory.Automatic:film.Category};
    int index=film==null?films.Count:films.IndexOf(film);
    bool saved=film==null
     ? Change(()=>films.Add(updated),()=>films.RemoveAt(index))
     : Change(()=>films[index]=updated,()=>films[index]=film);
    if(saved){dialog.DialogResult=DialogResult.OK;dialog.Close();}
   });
   save.AutoSize=false;save.Bounds=new Rectangle(314,245,88,34);
   var cancel=new Button {Text="Hủy",Bounds=new Rectangle(218,245,88,34),DialogResult=DialogResult.Cancel};
   dialog.Controls.AddRange(new Control[] {
    new Label {Text="Tên phim",Left=18,Top=10,AutoSize=true},name,
    new Label {Text="Tập đã xem",Left=18,Top=80,AutoSize=true},episode,
    new Label {Text="Lịch xem",Left=185,Top=80,AutoSize=true},day,
    new Label {Text="Link phim",Left=18,Top=155,AutoSize=true},link,save,cancel
   });
   dialog.AcceptButton=save; dialog.CancelButton=cancel;
   dialog.ShowDialog(this);
  }
 }
 static List<Film> Seed(){
  string[] rows={
   "1|253|Thôn Phệ Tinh Không","1|21|Nhất Trảm Thương Khung",
   "2|188|Nhất Niệm Vĩnh Hằng","2|32|Cửu Dương Võ Thần","2|3|Hoàng Thành Lục",
   "4|8|Học Viện Cao Võ","5|107|Thương Nguyên Đồ","5|103|Đại Chúa Tể","5|11|Thâm Không Bỉ Ngạn",
   "6|52|Quang Âm Chi Ngoại","6|24|Trạch Nhật Phi Thăng","6|45|Phàm Nhân Tu Tiên",
   "7|186|Thần Y Cổ Đại Ở Đô Thị","7|109|Mục Thần Ký","7|14|Thần Tài Đậu Chiêm Long","8|36|Tôi Nộp Tận Thế"
  };
  return rows.Select(row=>row.Split('|')).Select(parts=>new Film{Day=int.Parse(parts[0]),Episode=int.Parse(parts[1]),Name=parts[2]}).ToList();
 }
}








































