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
    static void Click(Button b){b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}
    static T Find<T>(DependencyObject elm,string id) where T:FrameworkElement{return (T)LogicalTreeHelper.FindLogicalNode(elm,id);}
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
            await Until(()=>listing.Items.Cast<object>().Any(x=>x.ToString().Contains("welcome.txt")),"SSH tab displays remote directory");
            var web=FindVisual<WebView2>(body);await ReadOutput(web);
            Click((Button)window.FindName("DeviceHome"));Check(body.Visibility==Visibility.Collapsed,"home leaves session attached");
            Click(Find<Button>(window,"StartSession"));Check(((StackPanel)window.FindName("SessionTabs")).Children.Count==1 && body.IsVisible,
                "reopening selected device restores the single existing tab");
            var second=device.Copy();second.Id=Guid.NewGuid().ToString("N");second.Name="测试备用服务器";store.Save(second);desk.Render();
            Click((Button)window.FindName("DeviceHome"));
            var cards=(System.Windows.Controls.Primitives.UniformGrid)window.FindName("Cards");
            var card=(Border)cards.Children[1];
            card.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,PresentationSource.FromVisual(card),0,System.Windows.Input.Key.Enter){RoutedEvent=UIElement.KeyDownEvent});
            await Until(()=>((StackPanel)window.FindName("SessionTabs")).Children.Count==2,"two independent device tabs");
            var secondState=Find<TextBlock>(((Grid)body.Children[1]),"WorkspaceState");
            await Until(()=>secondState.Text.StartsWith("已连接"),"second tab authenticates while first stays open");
            var secondFiles=Find<ListBox>(((Grid)body.Children[1]),"RemoteFiles");
            await Until(()=>secondFiles.Items.Count>0,"second SFTP pane ready");
            window.Activate();window.UpdateLayout();
            await Task.Delay(400);
            var origin=window.PointToScreen(new Point(0,0));
            int screenW=(int)Math.Min(window.ActualWidth,SystemParameters.WorkArea.Width),screenH=(int)Math.Min(window.ActualHeight,SystemParameters.WorkArea.Height);
            using(var snap=new System.Drawing.Bitmap(screenW,screenH))
            using(var g=System.Drawing.Graphics.FromImage(snap)){
                g.CopyFromScreen(Math.Max(0,(int)origin.X),Math.Max(0,(int)origin.Y),0,0,snap.Size);
                snap.Save("GlobalDesk-workspace.png",System.Drawing.Imaging.ImageFormat.Png);
            }
            // A local OCX activation checks the installed native component without using real Windows login data.
            using(var form=new System.Windows.Forms.Form())
            using(var ax=new RdpHost()){
                ((System.ComponentModel.ISupportInitialize)ax).BeginInit();form.Controls.Add(ax);((System.ComponentModel.ISupportInitialize)ax).EndInit();
                form.Show();ax.CreateControl();dynamic client=ax.ControlObject;
                DesktopSession.Configure(ax.ControlObject,new Device{Host="192.0.2.10",Port=3391,User=@"EXAMPLE\demo",PromptOnConnect=true},1024,768);
                Check((string)client.Server=="192.0.2.10" && client.UserName=="demo" && client.Domain=="EXAMPLE" && (int)client.AdvancedSettings8.RDPPort==3391,"native RDP control accepts the selected address and custom port");form.Close();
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
