using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.System;
using Forms=System.Windows.Forms;

namespace Daybook;
public sealed partial class MainWindow : Window {
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(nint handle);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(nint handle);
    readonly nint hwnd;
    readonly Shortcuts keys;
    readonly System.Drawing.Icon trayIcon;
    [DllImport("user32.dll",EntryPoint="GetWindowLongW")] static extern int GetWindowStyle(nint window,int index);
    [DllImport("user32.dll",EntryPoint="SetWindowLongW")] static extern int SetWindowStyle(nint window,int index,int value);
    [DllImport("user32.dll")] static extern bool SetWindowPos(nint window,nint after,int x,int y,int w,int h,uint flags);
    readonly Forms.NotifyIcon tray;
    static readonly CultureInfo Chinese=CultureInfo.GetCultureInfo("zh-CN");
    static readonly string Folder=Path.Combine(Notes.Root,"便签");
    Config config;
    static readonly string McpPreference = Path.Combine(Notes.Root, "mcp.enabled");
    McpService mcp;

    void StartMcp() => mcp ??= new McpService(Folder, ex =>
        DispatcherQueue.TryEnqueue(() => Notify("MCP 服务异常。"+ex.Message)));

    void StopMcp(){
        mcp?.Dispose();
        mcp=null;
    }
    bool reading, dialogOpen, exiting, quitRequested;
    int pending;
    DateTime page=DateTime.Today;
    readonly Forms.ToolStripMenuItem captureMenu,journalMenu;
    PointInt32? journalPosition;
    readonly TextBlock measure = new() { FontSize=14, TextWrapping=TextWrapping.Wrap };
    // Windows 11 composes the antialiased silhouette and its shadow at monitor DPI.
    const uint DwmWindowCornerPreference=33, DwmBorderColor=34;
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(nint window,uint attribute,ref int value,int size);
    void Notify(string message) => tray.ShowBalloonTip(3000,"拾记",message,Forms.ToolTipIcon.Info);

    public MainWindow(){
        InitializeComponent();
        hwnd=WinRT.Interop.WindowNative.GetWindowHandle(this);
        var frame=(OverlappedPresenter)AppWindow.Presenter;
        frame.IsMaximizable=false;frame.IsResizable=false;
        frame.SetBorderAndTitleBar(false,false);
        // The fixed-size presenter can leave WS_DLGFRAME around its client area.
        SetWindowStyle(hwnd,-16,GetWindowStyle(hwnd,-16) & ~0x00400000);
        SetWindowPos(hwnd,0,0,0,0,0,0x37);
        SystemBackdrop=new DesktopAcrylicBackdrop();
        int rounded=2, noBorder=unchecked((int)0xFFFFFFFE);
        DwmSetWindowAttribute(hwnd,DwmWindowCornerPreference,ref rounded,sizeof(int));
        DwmSetWindowAttribute(hwnd,DwmBorderColor,ref noBorder,sizeof(int));
        string warning="";
        try{config=Notes.Load()??new Config();}catch{config=new Config();warning="模型配置读取失败，便签将保存在本机。";}
        try{cloud=YunxiaoSettings.Load();}catch{warning+="云效配置读取失败。";}
        keys=new Shortcuts(mode=>DispatcherQueue.TryEnqueue(()=>Open(mode)));
        string iconPath=Path.Combine(AppContext.BaseDirectory,"Assets","DayNote.ico");
        AppWindow.SetIcon(iconPath);
        int iconSize=(int)Math.Round(16*GetDpiForWindow(hwnd)/96.0);
        trayIcon=new System.Drawing.Icon(iconPath,iconSize,iconSize);
        tray=new Forms.NotifyIcon{Icon=trayIcon,Text="拾记",Visible=true};
        var menu=new Forms.ContextMenuStrip();
        captureMenu=(Forms.ToolStripMenuItem)menu.Items.Add("快速录入",null,(_,_)=>Open(false));
        journalMenu=(Forms.ToolStripMenuItem)menu.Items.Add("按日回看",null,(_,_)=>Open(true));
        UpdateMenuKeys();
        menu.Items.Add("设置",null,(_,_)=>DispatcherQueue.TryEnqueue(Settings));
        menu.Items.Add("退出",null,(_,_)=>DispatcherQueue.TryEnqueue(Quit));
        tray.ContextMenuStrip=menu;tray.DoubleClick+=(_,_)=>Open(false);
        AppWindow.Closing+=(_,e)=>{if(!exiting){e.Cancel=true;FinishAndHide();}};
        Closed+=(_,_)=>{StopMcp();keys.Dispose();tray.Dispose();trayIcon.Dispose();};
        Accelerator(VirtualKey.Escape,VirtualKeyModifiers.None,FinishAndHide);
        Root.PreviewKeyDown+=CaptureShortcut;
        Activated+=(_,e)=>{
            active=e.WindowActivationState!=WindowActivationState.Deactivated;
            if(active && !reading && !dialogOpen)QueueCaptureFocus();
        };
        Accelerator(VirtualKey.Left,VirtualKeyModifiers.Menu,()=>{if(reading)Navigate(-1);});
        Accelerator(VirtualKey.Right,VirtualKeyModifiers.Menu,()=>{if(reading)Navigate(1);});
        if(File.Exists(McpPreference)){
            try{StartMcp();}catch(Exception ex){warning+="MCP 服务启动失败。"+ex.Message;}
        }
        if((warning+keys.Warning).Length>0)Notify(warning+keys.Warning);
    }
    bool active;
    void QueueCaptureFocus() => DispatcherQueue.TryEnqueue(()=>{
        if(!quitRequested && active && !reading && !dialogOpen && AppWindow.IsVisible){
            Draft.Focus(FocusState.Keyboard);
        }
    });
    static bool Down(VirtualKey key)=>(Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(key)&Windows.UI.Core.CoreVirtualKeyStates.Down)!=0;
    void CaptureShortcut(object sender,KeyRoutedEventArgs e){
        if(!reading && !dialogOpen && e.Key==VirtualKey.Tab && !Down(VirtualKey.Control) && !Down(VirtualKey.Menu)){
            e.Handled=true;
            if(!e.KeyStatus.WasKeyDown)SetKind(Kind.IsChecked!=true);
            return;
        }
        if(!reading && !dialogOpen && e.Key==VirtualKey.Escape){e.Handled=true;FinishAndHide();return;}
        if(reading || dialogOpen || e.Key!=VirtualKey.Enter || !Down(VirtualKey.Control) || Down(VirtualKey.Menu) || Down(VirtualKey.Shift))return;
        e.Handled=true;
        if(!e.KeyStatus.WasKeyDown)CommitEntry();
    }
    void SetKind(bool todo){
        Kind.IsChecked=todo;
        KindText.Text=todo?"待办":"便签";
        KindIcon.Glyph=todo?"\uE739":"\uE70B";
    }
    void KindClicked(object sender,RoutedEventArgs e){
        SetKind(Kind.IsChecked==true);
        QueueCaptureFocus();
    }
    void FilterChanged(object sender,RoutedEventArgs e)=>ShowDay();
    static bool IsTodo(string path)=>path.EndsWith(".todo.md",StringComparison.OrdinalIgnoreCase);
    void FitSurface(){
        if(hwnd==0 || dialogOpen)return;
        double scale=GetDpiForWindow(hwnd)/96.0;
        var work=DisplayArea.GetFromWindowId(AppWindow.Id,DisplayAreaFallback.Primary).WorkArea;
        int width=Math.Min(work.Width,(int)Math.Round(640*scale));
        measure.FontFamily=Draft.FontFamily;
        measure.Text=Draft.Text+"\u200B";
        measure.Measure(new Windows.Foundation.Size(Math.Max(1,width/scale-Draft.Padding.Left-Draft.Padding.Right-4),double.PositiveInfinity));
        double logicalHeight=reading?480:Math.Clamp(measure.DesiredSize.Height+62,104,380);
        int height=Math.Min(work.Height,(int)Math.Round(logicalHeight*scale));
        var pos=AppWindow.Position;
        int x=work.X+(work.Width-width)/2, y=work.Y+(work.Height-height)/2;
        if(reading && journalPosition is PointInt32 saved){
            x=Math.Clamp(saved.X,work.X,work.X+work.Width-width);
            y=Math.Clamp(saved.Y,work.Y,work.Y+work.Height-height);
        }
        if(pos.X!=x || pos.Y!=y || AppWindow.Size.Width!=width || AppWindow.Size.Height!=height)
            AppWindow.MoveAndResize(new RectInt32(x,y,width,height));
    }
    void Accelerator(VirtualKey key, VirtualKeyModifiers modifiers,Action action){
        var shortcut=new KeyboardAccelerator{Key=key,Modifiers=modifiers};
        shortcut.Invoked+=(_,e)=>{if(!dialogOpen){action();e.Handled=true;}};
        Root.KeyboardAccelerators.Add(shortcut);
    }
    public void Open(bool archive){
        if(quitRequested)return;
        AppWindow.Show();Activate();SetForegroundWindow(hwnd);
        if(dialogOpen)return;
        if(archive)page=DateTime.Today;
        View(archive);
    }
    void View(bool archive){
        if(archive && !reading && !CommitEntry())return;
        if(reading)journalPosition=AppWindow.Position;
        reading=archive;
        ApplyJournalPin();
        Kind.Visibility=Draft.Visibility=archive?Visibility.Collapsed:Visibility.Visible;
        Journal.Visibility=archive?Visibility.Visible:Visibility.Collapsed;
        FitSurface();
        if(archive)ShowDay();else QueueCaptureFocus();
    }
    void ApplyJournalPin(){
        var presenter=(OverlappedPresenter)AppWindow.Presenter;
        bool pinned=reading && Pin.IsChecked==true;
        if(presenter.IsAlwaysOnTop!=pinned)presenter.IsAlwaysOnTop=pinned;
    }
    void TogglePin(object sender,RoutedEventArgs e){
        ApplyJournalPin();
        ToolTipService.SetToolTip(Pin,Pin.IsChecked==true?"取消置顶":"置顶");
    }
    void SwitchMode(object sender,RoutedEventArgs e){if(!reading)page=DateTime.Today;View(!reading);}
    [DllImport("user32.dll")] static extern bool GetCursorPos(out System.Drawing.Point point);
    uint? dragPointer;
    System.Drawing.Point dragStart;
    PointInt32 windowStart;
    void StartDrag(object sender,PointerRoutedEventArgs e){
        var header=(UIElement)sender;
        if(!e.GetCurrentPoint(header).Properties.IsLeftButtonPressed || !GetCursorPos(out dragStart) || !header.CapturePointer(e.Pointer))return;
        windowStart=AppWindow.Position;
        dragPointer=e.Pointer.PointerId;
        e.Handled=true;
    }
    void MoveDrag(object sender,PointerRoutedEventArgs e){
        if(dragPointer!=e.Pointer.PointerId || !GetCursorPos(out var point))return;
        AppWindow.Move(new PointInt32(windowStart.X+point.X-dragStart.X,windowStart.Y+point.Y-dragStart.Y));
        e.Handled=true;
    }
    void EndDrag(object sender,PointerRoutedEventArgs e){
        if(dragPointer!=e.Pointer.PointerId)return;
        dragPointer=null;
        ((UIElement)sender).ReleasePointerCapture(e.Pointer);
    }
    void DraftChanged(object sender,TextChangedEventArgs e){if(!reading)FitSurface();}
    void Navigate(int offset){page=page.AddDays(offset);ShowDay();}
    void PreviousDay(object sender,RoutedEventArgs e)=>Navigate(-1);
    void NextDay(object sender,RoutedEventArgs e)=>Navigate(1);
    void GoToday(object sender,RoutedEventArgs e){page=DateTime.Today;ShowDay();}
    static string DayFolder(DateTime date)=>Path.Combine(Folder,date.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture));
    void ShowDay(){
        Dateline.Text=page.ToString("yyyy 年   ·   dddd",Chinese);
        Heading.Text=page.ToString("M 月 d 日",Chinese);
        Entries.Children.Clear();Archive.ChangeView(null,0,null,true);
        try{
            string folder=DayFolder(page);
            bool onlyTodos=TodoFilter.IsChecked==true;
            var files=(Directory.Exists(folder)?Directory.GetFiles(folder,"*.md"):Array.Empty<string>())
                .Where(path=>!onlyTodos || IsTodo(path)).OrderByDescending(Path.GetFileName).ToArray();
            foreach(string path in files)AddEntry(path);
            if(files.Length==0){
                var empty=new StackPanel{Spacing=10,HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(0,50,0,12)};
                empty.Children.Add(new FontIcon{Glyph="\uE8FD",FontSize=30,Opacity=.55});
                empty.Children.Add(new TextBlock{Text=onlyTodos?"这一天没有待办":"这一天还没有便签",Opacity=.7});Entries.Children.Add(empty);
            }
            Status.Text=$"{files.Length} 条{(onlyTodos?"待办":"便签")}";
        }catch(Exception ex){Status.Text="读取便签失败。"+ex.Message;}
    }
    void AddEntry(string path){
        string name=Path.GetFileNameWithoutExtension(path);
        string time=name.Length>=5 && name[2]=='-'?name.Substring(0,5).Replace('-',':'):name;
        var line=new Grid{ColumnSpacing=16};
        line.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});line.ColumnDefinitions.Add(new ColumnDefinition());
        line.Children.Add(new TextBlock{Text=time,FontSize=13,FontWeight=Microsoft.UI.Text.FontWeights.SemiBold,Opacity=.68,Margin=new Thickness(0,4,0,0)});
        var stack=new StackPanel{Spacing=6};Grid.SetColumn(stack,1);line.Children.Add(stack);
        var body=new TextBlock{Text=File.ReadAllText(path),TextWrapping=TextWrapping.Wrap,IsTextSelectionEnabled=true,FontSize=14};
        if(IsTodo(path)){
            // Keep completion independent of the Markdown that the formatter can replace.
            string marker=Path.ChangeExtension(path,"done");
            var tick=new FontIcon{Glyph="\uE73E",FontSize=10,Foreground=new SolidColorBrush(Windows.UI.Color.FromArgb(255,64,105,91))};
            var ring=new Border{Width=16,Height=16,CornerRadius=new CornerRadius(8),BorderThickness=new Thickness(1),
                BorderBrush=new SolidColorBrush(Windows.UI.Color.FromArgb(170,104,135,124)),Child=tick};
            var check=new Microsoft.UI.Xaml.Controls.Primitives.ToggleButton{Width=28,Height=28,MinWidth=0,MinHeight=0,Padding=new Thickness(0),
                BorderThickness=new Thickness(0),Background=new SolidColorBrush(Microsoft.UI.Colors.Transparent),CornerRadius=new CornerRadius(14),
                Margin=new Thickness(0,-3,0,0),Content=ring,VerticalAlignment=VerticalAlignment.Top,IsChecked=File.Exists(marker)};
            check.Resources["ToggleButtonBackgroundChecked"]=new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            AutomationProperties.SetName(check,"标记待办完成");
            var taskLine=new Grid{ColumnSpacing=6};
            taskLine.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
            taskLine.ColumnDefinitions.Add(new ColumnDefinition());
            Grid.SetColumn(body,1);
            taskLine.Children.Add(check);taskLine.Children.Add(body);stack.Children.Add(taskLine);
            void Paint(){
                bool done=check.IsChecked==true;
                tick.Visibility=done?Visibility.Visible:Visibility.Collapsed;
                ring.Background=new SolidColorBrush(done?Windows.UI.Color.FromArgb(38,103,155,134):Microsoft.UI.Colors.Transparent);
                body.Opacity=done?.60:1;
                body.TextDecorations=done?Windows.UI.Text.TextDecorations.Strikethrough:Windows.UI.Text.TextDecorations.None;
            }
            Paint();
            var linked=CloudTodo.Read(path);
            check.IsEnabled=linked?.Pending!=true && !syncing.Contains(path);
            if(linked?.Pending==true){
                var retry=new Button{Content=syncing.Contains(path)?"正在同步…":"重试云效同步",
                    IsEnabled=!syncing.Contains(path),Style=(Style)Application.Current.Resources["SubtleButtonStyle"]};
                retry.Click+=async (_,_)=>{retry.IsEnabled=false;await SyncTodo(path,linked);};
                stack.Children.Add(retry);
            }
            check.Click+=async (_,_)=>{
                try{
                    if(linked!=null){
                        bool done=check.IsChecked==true;
                        check.IsChecked=File.Exists(marker);
                        await ChangeCompletion(path,done,linked);
                        check.IsChecked=File.Exists(marker);
                    }else if(check.IsChecked==true)Notes.Write(marker,"");else File.Delete(marker);
                }catch(Exception ex){check.IsChecked=File.Exists(marker);Notify("待办状态未保存。"+ex.Message);}
                Paint();
            };
        }else stack.Children.Add(body);
        string raw=Path.Combine(Path.GetDirectoryName(path),"原文",Path.GetFileName(path));
        if(File.Exists(raw)){
            var toggle=new Button{Content="查看原文",Style=(Style)Application.Current.Resources["SubtleButtonStyle"],FontSize=12};
            bool original=false;toggle.Click+=(_,_)=>{try{body.Text=File.ReadAllText(original?path:raw);original=!original;toggle.Content=original?"查看整理稿":"查看原文";}catch(IOException ex){Status.Text=ex.Message;}};
            stack.Children.Add(toggle);
        }
        Entries.Children.Add(new Border{Padding=new Thickness(0,15,0,15),BorderThickness=new Thickness(0,0,0,1),BorderBrush=new SolidColorBrush(Windows.UI.Color.FromArgb(32,55,76,85)),Child=line});
    }
    void FinishAndHide(){
        if(!dialogOpen && CommitEntry())AppWindow.Hide();
    }
    bool CommitEntry(){
        string raw=Draft.Text;
        if(string.IsNullOrWhiteSpace(raw)){
            if(raw.Length>0)Draft.Text="";
            SetKind(false);
            return true;
        }
        DateTime now=DateTime.Now,date=now.Date;
        string path=Path.Combine(DayFolder(date),now.ToString("HH-mm-ss-fff")+"-"+Guid.NewGuid().ToString("N")+(Kind.IsChecked==true?".todo.md":".md"));
        CloudTodo linked=null;
        try{
            if(IsTodo(path) && cloud!=null){
                string title=raw.Trim().Split(new[]{'\r','\n'},2)[0];
                linked=new CloudTodo{Target=cloud.Target,Description=raw,Subject=title[..Math.Min(120,title.Length)],Desired=cloud.Target.Initial};
                linked.Save(path);
            }
            Notes.Write(path,raw);
        }
        catch(Exception ex){
            Open(false);
            Notify("便签未写入，文字仍在录入框中。"+ex.Message);
            return false;
        }
        Draft.Text="";
        SetKind(false);
        if(linked!=null)_=SyncTodo(path,linked);
        if(!string.IsNullOrWhiteSpace(config.Model) && !string.IsNullOrWhiteSpace(config.Endpoint))
            _=FormatEntry(config,path,raw,date);
        return true;
    }
    async Task FormatEntry(Config model,string path,string raw,DateTime date){
        pending++;
        try{
            string result=await Notes.Format(model,raw,date);
            Notes.Write(Path.Combine(DayFolder(date),"原文",Path.GetFileName(path)),raw);
            Notes.Write(path,result);
        }catch(Exception ex){Notify("原文已存，整理失败。"+ex.Message);}
        finally{
            pending--;
            if(quitRequested && pending==0)ExitNow();
            else if(reading && page==date && AppWindow.IsVisible)ShowDay();
        }
    }
    void UpdateMenuKeys(){
        captureMenu.ShortcutKeyDisplayString=keys.Current.Capture.ToString();
        journalMenu.ShortcutKeyDisplayString=keys.Current.Journal.ToString();
    }
    static Func<Hotkey> ShortcutRow(StackPanel fields,string label,Hotkey current){
        var row=new Grid{ColumnSpacing=8};
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        row.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        row.Children.Add(new TextBlock{Text=label,VerticalAlignment=VerticalAlignment.Center});
        var mods=new ComboBox{Width=148,CornerRadius=new CornerRadius(7),ItemsSource=Hotkey.ModifiersList.Select(m=>m.Text).ToArray(),
            SelectedIndex=Array.FindIndex(Hotkey.ModifiersList,m=>m.Value==current.Modifiers)};
        var key=new ComboBox{Width=72,CornerRadius=new CornerRadius(7),ItemsSource=Hotkey.Keys.Select(Hotkey.KeyName).ToArray(),
            SelectedIndex=Array.IndexOf(Hotkey.Keys,current.Key)};
        AutomationProperties.SetName(mods,label+"组合键");AutomationProperties.SetName(key,label+"按键");
        Grid.SetColumn(mods,1);Grid.SetColumn(key,2);row.Children.Add(mods);row.Children.Add(key);fields.Children.Add(row);
        return ()=>new Hotkey(Hotkey.ModifiersList[mods.SelectedIndex].Value,Hotkey.Keys[key.SelectedIndex]);
    }
    Window settingsWindow;
    void Settings(){
        if(quitRequested)return;
        if(settingsWindow!=null){settingsWindow.Activate();return;}
        try{
            var window=new SettingsWindow();
            var lifetime=new System.Threading.CancellationTokenSource();
            var capture=ShortcutRow(window.ShortcutFields,"快速录入",keys.Current.Capture);
            var journal=ShortcutRow(window.ShortcutFields,"按日回看",keys.Current.Journal);
            var startup=window.Startup;
            startup.IsOn=LoginStartup.Read()!=null;
            var enableMcp=window.EnableMcp;
            enableMcp.IsOn=File.Exists(McpPreference);
            var cloudPanel=new CloudSettingsPanel(cloud,window.SyncSwitch);
            window.CloudHost.Content=cloudPanel;
            var cancel=window.Cancel;
            var save=window.Save;
            var feedback=window.Feedback;
            cancel.Click+=(_,_)=>window.Close();
            window.Closed+=(_,_)=>{settingsWindow=null;lifetime.Cancel();cloudPanel.Dispose();lifetime.Dispose();};
            save.Click+=async (_,_)=>{
                var ct=lifetime.Token;
                window.Form.IsEnabled=save.IsEnabled=false;
                feedback.Text="";
                try{
                    var updatedCloud=await cloudPanel.Read(ct);
                    ct.ThrowIfCancellationRequested();
                    var previous=LoginStartup.Read();
                    var desired=startup.IsOn?LoginStartup.Command:null;
                    bool changed=!string.Equals(previous,desired,StringComparison.OrdinalIgnoreCase);
                    bool wasEnabled=File.Exists(McpPreference);
                    bool wasRunning=mcp!=null;
                    bool cloudChanged=!ReferenceEquals(cloud,updatedCloud);
                    if(cloudChanged)YunxiaoSettings.Store(updatedCloud);
                    try{
                        if(enableMcp.IsOn){
                            StartMcp();
                            if(!wasEnabled)Notes.Write(McpPreference,"");
                        }else if(wasEnabled)File.Delete(McpPreference);
                        if(changed)LoginStartup.Write(desired);
                        try{keys.Apply(new ShortcutPair(capture(),journal()));}
                        catch{if(changed)LoginStartup.Write(previous);throw;}
                    }catch{
                        if(cloudChanged)YunxiaoSettings.Store(cloud);
                        if(!wasRunning)StopMcp();
                        if(wasEnabled && !File.Exists(McpPreference))Notes.Write(McpPreference,"");
                        if(!wasEnabled && File.Exists(McpPreference))File.Delete(McpPreference);
                        throw;
                    }
                    cloud=updatedCloud;
                    if(!enableMcp.IsOn)StopMcp();
                    UpdateMenuKeys();
                    window.Close();
                }catch(Exception ex){if(!ct.IsCancellationRequested)feedback.Text=ex.Message;}
                finally{if(!ct.IsCancellationRequested)window.Form.IsEnabled=save.IsEnabled=true;}
            };
            var area=DisplayArea.GetFromWindowId(window.AppWindow.Id,DisplayAreaFallback.Primary).WorkArea;
            double scale=GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(window))/96.0;
            int w=Math.Min(area.Width,(int)(640*scale)),h=Math.Min(area.Height,(int)(710*scale));
            window.AppWindow.MoveAndResize(new RectInt32(area.X+(area.Width-w)/2,area.Y+(area.Height-h)/2,w,h));
            window.AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory,"Assets","DayNote.ico"));
            settingsWindow=window;
            window.Activate();
        }catch(Exception ex){Notify("无法打开设置。"+ex.Message);}
    }
    void Quit(){
        if(dialogOpen || quitRequested || !CommitEntry())return;
        quitRequested=true;
        if(pending==0)ExitNow();
        else AppWindow.Hide();
    }
    void ExitNow(){
        exiting=true;
        StopMcp();
        tray.Visible=false;
        keys.Dispose();
        tray.Dispose();
        trayIcon.Dispose();
        Environment.Exit(0);
    }
}
