using System.Numerics; using System.Runtime.InteropServices;
using Microsoft.UI; using Microsoft.UI.Composition; using Microsoft.UI.Windowing; using Microsoft.UI.Xaml; using Microsoft.UI.Xaml.Controls; using Microsoft.UI.Xaml.Hosting; using Microsoft.UI.Xaml.Markup; using Microsoft.UI.Xaml.Media; using Microsoft.UI.Xaml.XamlTypeInfo;
using WinRT.Interop;
public static class P {
  [STAThread] public static void Main(){ 
    AppDomain.CurrentDomain.UnhandledException += (_,e)=>File.AppendAllText("spike.log","UNHANDLED "+e.ExceptionObject+"\n");
    try { WinRT.ComWrappersSupport.InitializeComWrappers(); Application.Start(p => { SynchronizationContext.SetSynchronizationContext(new Microsoft.UI.Dispatching.DispatcherQueueSynchronizationContext(Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread())); new App(); }); } catch(Exception e){ File.AppendAllText("spike.log",e+"\n"); throw; } }
}
public partial class App : Application, IXamlMetadataProvider {
  readonly XamlControlsXamlMetaDataProvider _p = new();
  public IXamlType GetXamlType(Type t)=>_p.GetXamlType(t);
  public IXamlType GetXamlType(string n)=>_p.GetXamlType(n);
  public XmlnsDefinition[] GetXmlnsDefinitions()=>_p.GetXmlnsDefinitions();
  Window? w;
  protected override void OnLaunched(LaunchActivatedEventArgs a){
    Log("launched");
    Resources.MergedDictionaries.Add(new XamlControlsResources());
    w = new Window();
    var pres = OverlappedPresenter.Create(); pres.IsAlwaysOnTop = true; pres.IsResizable=false; pres.IsMaximizable=false; pres.IsMinimizable=false; pres.SetBorderAndTitleBar(false,false);
    w.AppWindow.SetPresenter(pres); w.AppWindow.IsShownInSwitchers=false;
    var root = new Grid(); var content = new Grid(); root.Children.Add(content);
    var tb = new TextBox{ Text="live textbox", Width=200, VerticalAlignment=VerticalAlignment.Center, HorizontalAlignment=HorizontalAlignment.Center, RequestedTheme=ElementTheme.Dark };
    content.Children.Add(tb);
    w.Content = root; w.SystemBackdrop = new Clear();
    var h = WindowNative.GetWindowHandle(w);
    long ex = N.GetWindowLongPtr(h,-20); N.SetWindowLongPtr(h,-20, (nint)(ex | 0x08000000 | 0x80));
    long st = N.GetWindowLongPtr(h,-16); N.SetWindowLongPtr(h,-16,(nint)((st & ~0x00CF0000L) | 0x80000000L));
    int none = unchecked((int)0xFFFFFFFE), sq=1; N.DwmSetWindowAttribute(h,34,ref none,4); N.DwmSetWindowAttribute(h,33,ref sq,4);
    N.SetWindowSubclass(h, _sub, 1, 0);
    var bb = new N.BB{flags=3,enable=1,rgn=N.CreateRectRgn(-2,-2,-1,-1)}; N.DwmEnableBlurBehindWindow(h, ref bb);
    var area = DisplayArea.Primary.WorkArea; w.AppWindow.MoveAndResize(new((area.Width-700)/2,0,700,400));
    var host = ElementCompositionPreview.GetElementVisual(content); var c = host.Compositor;
    var geo = c.CreateRoundedRectangleGeometry(); geo.Size=new(220,48); geo.CornerRadius=new(24,24); geo.Offset=new(240,8);
    var shape = c.CreateSpriteShape(geo); shape.FillBrush=c.CreateColorBrush(Colors.Black);
    var sv = c.CreateShapeVisual(); sv.Size=new(700,400); sv.Shapes.Add(shape);
    var bg = new Border(); root.Children.Insert(0,bg); ElementCompositionPreview.SetElementChildVisual(bg, sv);
    host.Clip = c.CreateGeometricClip(geo);
    N.ShowWindow(h, 4);
    N.SetWindowRgn(h, N.CreateRoundRectRgn(238,6,463,59,52,52), true);
    Log("shown");
    var t = w.DispatcherQueue.CreateTimer(); t.Interval=TimeSpan.FromSeconds(6); t.IsRepeating=false; t.Tick+=(_,_)=>{
      N.SetWindowRgn(h, N.CreateRoundRectRgn(100,0,600,300,80,80), true);
      var s = c.CreateSpringVector2Animation(); s.DampingRatio=.75f; s.Period=TimeSpan.FromMilliseconds(60); s.FinalValue=new(440,220); geo.StartAnimation("Size",s);
      var o = c.CreateSpringVector2Animation(); o.DampingRatio=.75f; o.Period=TimeSpan.FromMilliseconds(60); o.FinalValue=new(130,8); geo.StartAnimation("Offset",o);
      Log("expanded wfp-inside="+(N.Root(N.WindowFromPoint(new(){x=area.Width/2,y=100}))==h)+" outside="+(N.Root(N.WindowFromPoint(new(){x=area.Width/2-340,y=100}))==h)+" fg="+(N.GetForegroundWindow()==h));
    }; t.Start();
  }
  static readonly nint Clr = N.CreateSolidBrush(0);
  static readonly N.SUB _sub = (h,m,wp,lp,id,d) => { if (m==0x14) { N.GetClientRect(h, out var r); N.FillRect(wp, ref r, Clr); return 1; } return N.DefSubclassProc(h,m,wp,lp); };
  static void Log(string s)=>File.AppendAllText("spike.log",DateTime.Now.ToString("O")+" "+s+"\n");
}
class Clear : SystemBackdrop {
  static object? q; static Windows.UI.Composition.Compositor? c;
  protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop t, XamlRoot r){ base.OnTargetConnected(t,r);
    if (Windows.System.DispatcherQueue.GetForCurrentThread() is null) { N.CreateDispatcherQueueController(new N.DQO{size=12,threadType=2,apartment=2}, out var p); q=p; }
    c ??= new(); t.SystemBackdrop = c.CreateColorBrush(Windows.UI.Color.FromArgb(0,0,0,0)); }
}
static class N {
  public struct RC{public int l,t,r,b;} public delegate nint SUB(nint h,uint m,nint w,nint l,nint id,nint d);
  [DllImport("comctl32")] public static extern bool SetWindowSubclass(nint h,SUB s,nint id,nint d); [DllImport("comctl32")] public static extern nint DefSubclassProc(nint h,uint m,nint w,nint l);
  [DllImport("gdi32")] public static extern nint CreateSolidBrush(int c); [DllImport("user32")] public static extern bool GetClientRect(nint h,out RC r); [DllImport("user32")] public static extern int FillRect(nint dc,ref RC r,nint b);
  public struct BB{public int flags; public int enable; public nint rgn; public int tr;} public struct PT{public int x,y;} public struct DQO{public int size,threadType,apartment;}
  [DllImport("user32")] public static extern nint GetWindowLongPtr(nint h,int i); [DllImport("user32")] public static extern nint SetWindowLongPtr(nint h,int i,nint v);
  [DllImport("user32")] public static extern bool ShowWindow(nint h,int c); [DllImport("user32")] public static extern int SetWindowRgn(nint h,nint r,bool b);
  [DllImport("gdi32")] public static extern nint CreateRectRgn(int a,int b,int c,int d); [DllImport("gdi32")] public static extern nint CreateRoundRectRgn(int a,int b,int c,int d,int e,int f);
  [DllImport("dwmapi")] public static extern int DwmSetWindowAttribute(nint h,int a,ref int v,int s); [DllImport("dwmapi")] public static extern int DwmEnableBlurBehindWindow(nint h, ref BB b);
  [DllImport("user32")] public static extern nint WindowFromPoint(PT p); [DllImport("user32")] public static extern nint GetAncestor(nint h,int f); public static nint Root(nint h)=>GetAncestor(h,2); [DllImport("user32")] public static extern nint GetForegroundWindow();
  [DllImport("coremessaging")] public static extern int CreateDispatcherQueueController(DQO o, out nint p);
}
