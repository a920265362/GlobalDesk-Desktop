using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Wpf;
using GlobalDesk;

public static class WorkspaceChecks {
    static void Check(bool condition,string msg){if(!condition)throw new Exception(msg);Console.WriteLine("PASS "+msg);}
    static async Task Until(Func<bool> done,string message,int seconds=30) {
        var timer=Stopwatch.StartNew();
        while(!done() && timer.Elapsed.TotalSeconds<seconds) await Task.Delay(40);
        Check(done(),message);
    }
    [System.Runtime.InteropServices.DllImport("advapi32.dll",EntryPoint="CredDeleteW",CharSet=System.Runtime.InteropServices.CharSet.Unicode,ExactSpelling=true)]
    static extern bool DeleteTestCredential(string target,uint type,uint flags);
    static void Click(Button b){b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}
    static T Find<T>(DependencyObject elm,string id) where T:FrameworkElement{return (T)LogicalTreeHelper.FindLogicalNode(elm,id);}
    static void Edit(Button opener,Action<Window> inspect){
        Exception problem=null;
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>{
            var dialog=Application.Current.Windows.OfType<Window>().Single(w=>w.Owner!=null);
            try{inspect(dialog);}catch(Exception ex){problem=ex;}finally{if(dialog.IsVisible)dialog.Close();}
        }));
        Click(opener);if(problem!=null)throw problem;
    }
    static async Task ReadOutput(WebView2 web) {
        await web.ExecuteScriptAsync("document.querySelector('.xterm-helper-textarea').focus()");
        await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.insertText","{\"text\":\"globaldesk-input\"}");
        var timer=Stopwatch.StartNew();
        string result="";
        do {
            result=await web.ExecuteScriptAsync("document.querySelector('.xterm-rows')?.textContent");
            if(result.Contains("fixture: globaldesk-input"))break;
            await Task.Delay(100);
        }while(timer.Elapsed.TotalSeconds<8);
        Check(result.Contains("fixture: globaldesk-input"),"typed input echoed by SSH peer and rendered by xterm");
    }
    [STAThread] public static int Main() {
        var app=new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
        app.Startup+=async (sender,args)=>{
            await Task.Yield();
            app.Shutdown(await RunChecks());
        };
        return app.Run();
    }
    static async Task<int> RunChecks(){
        try{
            string dir=Environment.GetEnvironmentVariable("GD_FIXTURE_DIR"),data=Path.Combine(dir,"profile");
            var device=new Device{Name="测试 Linux 服务器",Host="127.0.0.1",Protocol="SSH",User="demo",
                Port=int.Parse(Environment.GetEnvironmentVariable("GD_FIXTURE_PORT")),IdentityFile=Path.Combine(dir,"demo-key")};
            var imported=SshSession.Parse("ssh -p 2222 -i \"C:\\keys\\my server.key\" ubuntu@192.0.2.10");
            Check(imported.Port==2222 && imported.User=="ubuntu" && imported.Host=="192.0.2.10" && imported.IdentityFile==@"C:\keys\my server.key","SSH imports quoted Windows identity path");
            bool malformed=false;try{SshSession.Parse("ssh -i \"C:\\keys\\unterminated ubuntu@192.0.2.10");}catch(FormatException){malformed=true;}
            Check(malformed,"SSH import rejects unclosed quotes");
            var store=new Profiles(data,info=>{throw new Exception("unexpected external launch");});store.Save(device);
            string base64=Environment.GetEnvironmentVariable("GD_FIXTURE_FINGERPRINT");int verified=0;
            var secret=Environment.GetEnvironmentVariable("GD_FIXTURE_SECRET");var passwordDevice=device.Copy();passwordDevice.IdentityFile=null;
            WorkspaceLogin.Remember(data,passwordDevice,"demo",secret);
            Check(WorkspaceLogin.Recall(data,passwordDevice,"demo")==secret,"user-scoped SSH credential round trip");
            using(var auth=new WorkspaceLogin(data,passwordDevice,"demo",secret,q=>{verified++;return q.Contains(base64);}))
            using(var sftp=auth.OpenFiles()){
                Check(verified==1 && sftp.Exists("/welcome.txt"),"password login verifies pinned host and lists a real SFTP service");
                string src=Path.Combine(dir,"sample.bin"),dst=Path.Combine(dir,"download.bin");byte[] bytes=new byte[162333];
                using(var rng=RandomNumberGenerator.Create())rng.GetBytes(bytes);File.WriteAllBytes(src,bytes);
                WorkspaceTransfers.Upload(sftp,"/",src,CancellationToken.None);
                WorkspaceTransfers.Download(sftp,"/sample.bin",dst,CancellationToken.None);
                Check(bytes.SequenceEqual(File.ReadAllBytes(dst)),"SFTP upload and download match byte for byte");
                bool blocked=false;try{WorkspaceTransfers.Upload(sftp,"/",src,CancellationToken.None);}catch(IOException){blocked=true;}
                Check(blocked,"existing remote file protected on repeat upload");
            }
            var desk=new Desk(store,false);
            desk.Window.WindowStartupLocation=WindowStartupLocation.Manual;desk.Window.Left=0;desk.Window.Top=0;
            desk.Window.Width=Math.Min(1260,SystemParameters.WorkArea.Width);desk.Window.Height=Math.Min(780,SystemParameters.WorkArea.Height);
            desk.Window.Show();var window=desk.Window;
            Click(Find<Button>(window,"StartSession"));
            var body=(Grid)window.FindName("SessionBody");
            var state=Find<TextBlock>(body,"WorkspaceState");
            try {
                await Until(()=>state.Text.StartsWith("已连接") || state.Text.Contains("失败") || state.Text.StartsWith("无法加载"),"SSH initialization returned",40);
            } catch {
                Console.WriteLine("Workspace status: "+state.Text);
                var view=FindVisual<WebView2>(body);
                if(view!=null && view.CoreWebView2!=null)
                    Console.WriteLine(await view.ExecuteScriptAsync("JSON.stringify([location.href,document.readyState,typeof Terminal,typeof FitAddon,!!document.querySelector('.xterm-rows')])"));
                throw;
            }
            Check(state.Text.StartsWith("已连接"),"embedded private-key login: "+state.Text);
            var listing=Find<ListBox>(body,"RemoteFiles");
            var filesButton=Find<Button>(body,"ToggleRemoteFiles");
            Check(!listing.IsVisible && filesButton.IsEnabled,"SSH opens with file panel hidden");
            var web=FindVisual<WebView2>(body);
            window.UpdateLayout();double fullWidth=web.ActualWidth;
            Click(filesButton);
            await Until(()=>listing.IsVisible && listing.Items.Cast<object>().Any(x=>x.ToString().Contains("welcome.txt")),"optional file panel displays remote directory");
            window.UpdateLayout();Check(web.ActualWidth<fullWidth,"opening file manager reduces terminal width");
            Click(filesButton);window.UpdateLayout();
            Check(!listing.IsVisible && web.ActualWidth>=fullWidth-2,"closing file manager restores full terminal width");
            await ReadOutput(web);
            Click((Button)window.FindName("DeviceHome"));Check(body.Visibility==Visibility.Collapsed,"home leaves session attached");
            Click(Find<Button>(window,"StartSession"));Check(((StackPanel)window.FindName("SessionTabs")).Children.Count==1 && body.IsVisible,
                "reopening selected device restores the single existing tab");
            var second=device.Copy();second.Id=Guid.NewGuid().ToString("N");second.Name="测试备用服务器";
            second.IdentityFile=null;second.Port=device.Port==22?2222:22;
            store.Save(second);desk.Render();
            Click((Button)window.FindName("DeviceHome"));
            var cards=(System.Windows.Controls.Primitives.UniformGrid)window.FindName("Cards");
            var card=(Border)cards.Children[1];
            card.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,PresentationSource.FromVisual(card),0,System.Windows.Input.Key.Space){RoutedEvent=UIElement.KeyDownEvent});
            var inspector=(StackPanel)window.FindName("Inspector");
            Edit(Find<Button>(inspector,"ChangeLoginPassword"),dialog=>{
                var port=Find<TextBox>(dialog,"DevicePort");
                Check(port.Text==second.Port.ToString(),"existing SSH editor exposes old custom port");
                port.Text=device.Port.ToString();
                Find<PasswordBox>(dialog,"LoginPassword").Password=secret;
                Click(Find<Button>(dialog,"SaveDevice"));
            });
            var saved=new Profiles(data,info=>{}).Items.Single(d=>d.Id==second.Id);
            Check(saved.Port==device.Port && saved.IdentityFile==null,"edited SSH port survives profile reload");
            Check(WorkspaceLogin.Recall(data,saved,saved.User)==secret,"password saved through actual device editor");
            Click(Find<Button>(window,"StartSession"));
            await Until(()=>((StackPanel)window.FindName("SessionTabs")).Children.Count==2,"two independent device tabs");
            var secondState=Find<TextBlock>(((Grid)body.Children[1]),"WorkspaceState");
            var secondPage=(Grid)body.Children[1];
            Check(Find<PasswordBox>(secondPage,"WorkspacePassword").Visibility==Visibility.Visible &&
                !Find<PasswordBox>(secondPage,"WorkspacePassword").IsVisible,"saved-password login does not display a password prompt during initialization");
            await Until(()=>secondState.Text.StartsWith("已连接"),"second tab automatically authenticates with editor-saved password and edited port");
            Check(!Find<PasswordBox>(secondPage,"WorkspacePassword").IsVisible,"successful saved-password login hides password prompt");
            var secondFiles=Find<ListBox>(((Grid)body.Children[1]),"RemoteFiles");
            Check(!secondFiles.IsVisible,"second SSH session starts with file panel hidden");
            Click(Find<Button>(secondPage,"ToggleRemoteFiles"));
            await Until(()=>secondFiles.IsVisible && secondFiles.Items.Count>0,"second optional SFTP pane ready");
            Click(Find<Button>(secondPage,"ToggleRemoteFiles"));
            window.Activate();window.UpdateLayout();
            await Task.Delay(400);
            var origin=window.PointToScreen(new Point(0,0));
            int screenW=(int)Math.Min(window.ActualWidth,SystemParameters.WorkArea.Width),screenH=(int)Math.Min(window.ActualHeight,SystemParameters.WorkArea.Height);
            using(var snap=new System.Drawing.Bitmap(screenW,screenH))
            using(var g=System.Drawing.Graphics.FromImage(snap)){
                g.CopyFromScreen(Math.Max(0,(int)origin.X),Math.Max(0,(int)origin.Y),0,0,snap.Size);
                snap.Save("GlobalDesk-workspace.png",System.Drawing.Imaging.ImageFormat.Png);
            }
            // Exercise the actual WPF RDP session initialization, including a zero-size
            // host, without dialing an external server or accessing real credentials.
            var rdpWindow=new Window{Width=900,Height=650,ShowInTaskbar=false};
            var rdpGrid=new Grid();rdpWindow.Content=rdpGrid;rdpWindow.Show();
            int nativeRequests=0;
            using(var embedded=new DesktopSession(new Device{Host="192.0.2.10",Port=3389,User="fixture",PromptOnConnect=true},
                ()=>{},control=>{
                    dynamic c=control;
                    Check((int)c.DesktopWidth>=640 && (int)c.DesktopHeight>=480,"embedded RDP initializes a valid viewport before native connection");
                    nativeRequests++;
                })){
                rdpGrid.Children.Add(embedded.View);
                embedded.View.Visibility=Visibility.Collapsed;
                embedded.Begin();
                await Until(()=>nativeRequests==1,"zero-size hidden RDP host does not block native connection initialization",10);
                Check(embedded.ConnectionRequested && embedded.RequestedDisplaySize.Width>=640,"RDP requests connection even when layout has not measured");
                embedded.View.Visibility=Visibility.Visible;rdpWindow.UpdateLayout();
                await Task.Delay(450);
                Check(nativeRequests==1,"restoring RDP viewport does not duplicate the native connection");
                await Until(()=>embedded.NativeSurfaceVisible && embedded.NativeSurfaceSize.Width>=500 && embedded.NativeSurfaceSize.Height>=300,
                    "native RDP surface is visible and fills a nonzero viewport after tab is shown",10);
                var sizeBefore=embedded.NativeSurfaceSize;
                rdpWindow.Width=1100;rdpWindow.Height=750;rdpWindow.UpdateLayout();
                await Until(()=>embedded.NativeSurfaceSize.Width>sizeBefore.Width+50 && embedded.NativeSurfaceSize.Height>sizeBefore.Height+50,
                    "native RDP surface grows with its window",10);
                Check(nativeRequests==1,"resizing native RDP surface never reconnects or forces a protocol display update");
            }
            rdpWindow.Close();
            // A local OCX activation checks the installed native component without using real Windows login data.
            using(var form=new System.Windows.Forms.Form())
            using(var ax=new RdpHost()){
                ((System.ComponentModel.ISupportInitialize)ax).BeginInit();form.Controls.Add(ax);((System.ComponentModel.ISupportInitialize)ax).EndInit();
                form.Show();ax.CreateControl();dynamic client=ax.ControlObject;
                DesktopSession.Configure(ax.ControlObject,new Device{Host="192.0.2.10",Port=3391,User=@"EXAMPLE\demo",PromptOnConnect=true},1024,768);
                Check((string)client.Server=="192.0.2.10" && client.UserName=="demo" && client.Domain=="EXAMPLE" && (int)client.AdvancedSettings8.RDPPort==3391,"native RDP control accepts the selected address and custom port");
                Check((int)client.DesktopWidth==1024 && (int)client.DesktopHeight==768 && (bool)client.AdvancedSettings8.SmartSizing,"RDP uses the requested viewport and enables smart sizing");
                var fallback=DesktopSession.NormalizeDisplaySize(0,0);
                Check(fallback.Width==1280 && fallback.Height==720,"unmeasured RDP viewport never falls back to 640x480");
                var highDpi=DesktopSession.NormalizeDisplaySize(1280,720,1.5,1.5);
                Check(highDpi.Width==1920 && highDpi.Height==1080,"RDP viewport accounts for 150 percent DPI");
                DesktopSession.Configure(ax.ControlObject,new Device{Host="192.0.2.10",Port=3391,User="demo",PromptOnConnect=true},1920,1080);
                Check((int)client.DesktopWidth==1920 && (int)client.DesktopHeight==1080,"native RDP control accepts a full HD desktop");
                var rdpDevice=new Device{Host="globaldesk-test-"+Guid.NewGuid().ToString("N")+".invalid",User=@"TEST\demo",Port=3389};
                const string fake="Test-fixture-only!23";
                try{
                    using(var pass=new System.Security.SecureString()){
                        foreach(char c in fake)pass.AppendChar(c);
                        WindowsLogin.Store(rdpDevice.Host,rdpDevice.User,pass);
                    }
                    Check(WindowsLogin.Recall(rdpDevice)==fake,"RDP retrieves matching saved test credential");
                    var other=rdpDevice.Copy();other.User=@"TEST\other";
                    Check(WindowsLogin.Recall(other)==null,"RDP never recalls a different account's credential");
                    other=rdpDevice.Copy();other.PromptOnConnect=true;
                    Check(WindowsLogin.Recall(other)==null,"RDP honors explicit credential prompt");
                    Check(DesktopSession.Configure(ax.ControlObject,rdpDevice,1024,768),"RDP passes saved test credential to native control before Connect");
                    Check(DesktopSession.Configure(ax.ControlObject,other,1024,768)==false,"RDP prompts when the device requires fresh credentials");
                }finally{DeleteTestCredential("TERMSRV/"+rdpDevice.Host,1,0);}
                form.Close();
            }
            window.Close();
            string pin=Directory.GetFiles(Path.Combine(data,"ssh-hosts")).Single();File.WriteAllText(pin,"different");
            bool rejected=false;using(var auth=new WorkspaceLogin(data,passwordDevice,"demo",secret,q=>true)){
                try{using(var peer=auth.OpenShell()){} }catch(Exception){rejected=true;}
            }
            Check(rejected,"changed server fingerprint blocks login");return 0;
        }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
    static T FindVisual<T>(DependencyObject root) where T:DependencyObject {
        if(root is T)return (T)root;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++){var result=FindVisual<T>(VisualTreeHelper.GetChild(root,i));if(result!=null)return result;}
        return null;
    }
}
