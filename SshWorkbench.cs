using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Microsoft.Win32;
using Renci.SshNet;

namespace GlobalDesk {
    internal sealed class SshWorkbench : ISessionView {
        readonly Window owner;
        readonly Device device;
        readonly string root;
        readonly Action opened;
        readonly Grid view=new Grid();
        readonly DockPanel terminalArea=new DockPanel();
        readonly StackPanel login=new StackPanel {Margin=new Thickness(12,5,8,8),Orientation=Orientation.Horizontal};
        readonly TextBox user=new TextBox {Name="WorkspaceAccount",Width=120,Margin=new Thickness(4,0,8,0)};
        readonly PasswordBox password=new PasswordBox {Name="WorkspacePassword",Width=135,Margin=new Thickness(4,0,8,0)};
        readonly CheckBox remember=new CheckBox {Content="记住",Foreground=Brushes.White,VerticalAlignment=VerticalAlignment.Center};
        readonly TextBlock state=new TextBlock {Name="WorkspaceState",Margin=new Thickness(12,4,8,4),TextWrapping=TextWrapping.Wrap};
        readonly WebView2 web=new WebView2();
        readonly DockPanel files=new DockPanel {Margin=new Thickness(8,4,8,8)};
        readonly TextBlock path=new TextBlock {Text="远程文件",TextTrimming=TextTrimming.CharacterEllipsis,Margin=new Thickness(1,4,1,6)};
        readonly TextBlock transfer=new TextBlock {TextWrapping=TextWrapping.Wrap,Margin=new Thickness(1,6,1,0)};
        readonly ListBox entries=new ListBox {Name="RemoteFiles",Background=new SolidColorBrush(Color.FromRgb(20,27,38)),Foreground=Brushes.White,BorderThickness=new Thickness(0)};
        readonly StackPanel fileActions=new StackPanel{Orientation=Orientation.Horizontal};
        readonly CancellationTokenSource lifetime=new CancellationTokenSource();
        readonly SemaphoreSlim fileLock=new SemaphoreSlim(1);
        readonly BlockingCollection<string> input=new BlockingCollection<string>(512);
        readonly Button connect;
        WorkspaceLogin auth;
        SshClient ssh;
        ShellStream shell;
        SftpClient sftp;
        Task reader,writer;
        string directory, recalled;
        bool ready, disposed, connecting, busy, started;
        int cols=80,rows=24;
        const string Page="https://globaldesk.invalid/index.html";
        sealed class Row {
            public string Name,FullName;
            public bool Directory,Regular;
            public override string ToString(){return (Directory?"▸  ":"    ")+Name;}
        }
        static Button Button(string text,Action action){var b=new Button{Content=text,Margin=new Thickness(1),Padding=new Thickness(7,4,7,4)};b.Click+=delegate{action();};return b;}
        static TextBlock Label(string s){return new TextBlock{Text=s,VerticalAlignment=VerticalAlignment.Center};}
        public SshWorkbench(Window owner,Device device,string root,Action opened) {
            this.owner=owner;this.device=device.Copy();this.root=root;this.opened=opened;
            view.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(3,GridUnitType.Star)});
            view.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(5)});
            view.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star),MinWidth=235});
            view.Children.Add(terminalArea);
            var split=new GridSplitter {Width=5,HorizontalAlignment=HorizontalAlignment.Stretch,Background=new SolidColorBrush(Color.FromRgb(45,54,68))};
            Grid.SetColumn(split,1);view.Children.Add(split);Grid.SetColumn(files,2);view.Children.Add(files);
            user.Text=String.IsNullOrWhiteSpace(device.User)?Environment.UserName:device.User;
            login.Children.Add(Label("账号"));login.Children.Add(user);
            login.Children.Add(Label(String.IsNullOrEmpty(device.IdentityFile)?"密码":"私钥口令"));login.Children.Add(password);
            login.Children.Add(remember);connect=Button("登录",()=>Connect(false));connect.Name="WorkspaceLogin";login.Children.Add(connect);
            password.KeyDown+=delegate(object s,KeyEventArgs e){if(e.Key==Key.Enter){e.Handled=true;Connect(false);}};
            DockPanel.SetDock(login,Dock.Top);terminalArea.Children.Add(login);DockPanel.SetDock(state,Dock.Top);terminalArea.Children.Add(state);
            terminalArea.Children.Add(web);
            DockPanel.SetDock(path,Dock.Top);files.Children.Add(path);DockPanel.SetDock(fileActions,Dock.Top);files.Children.Add(fileActions);
            fileActions.Children.Add(Button("上级",()=>LoadDir(directory+"/..")));
            fileActions.Children.Add(Button("刷新",()=>LoadDir(directory)));
            fileActions.Children.Add(Button("上传",Upload));fileActions.Children.Add(Button("下载",Download));
            fileActions.IsEnabled=false;DockPanel.SetDock(transfer,Dock.Bottom);files.Children.Add(transfer);files.Children.Add(entries);
            entries.MouseDoubleClick+=delegate{var item=entries.SelectedItem as Row;if(item==null)return;if(item.Directory)LoadDir(item.FullName);else if(item.Regular)Download();};
            user.TextChanged+=delegate{recalled=null;remember.IsChecked=false;};
            state.Text="正在加载本地终端…";connect.IsEnabled=false;
        }
        public FrameworkElement View {get{return view;}}
        public async void Begin() {
            try {
                var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(root,"webview"));
                if(disposed)return;
                await web.EnsureCoreWebView2Async(env);if(disposed)return;
                var core=web.CoreWebView2;
                core.Settings.AreDevToolsEnabled=false;core.Settings.AreHostObjectsAllowed=false;core.Settings.IsStatusBarEnabled=false;
                core.Settings.AreDefaultContextMenusEnabled=false;
                core.SetVirtualHostNameToFolderMapping("globaldesk.invalid",Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"terminal"),CoreWebView2HostResourceAccessKind.Deny);
                core.NavigationStarting+=(s,e)=>{if(!String.Equals(e.Uri,Page,StringComparison.Ordinal))e.Cancel=true;};
                core.NavigationCompleted+=(s,e)=>{if(!disposed&&!e.IsSuccess)state.Text="无法加载本地终端页面。"+e.WebErrorStatus;};
                core.NewWindowRequested+=(s,e)=>e.Handled=true;
                core.PermissionRequested+=(s,e)=>e.State=CoreWebView2PermissionState.Deny;
                core.DownloadStarting+=(s,e)=>e.Cancel=true;
                core.WebMessageReceived+=Receive;
                web.Source=new Uri(Page);
            } catch(Exception ex){if(!disposed)state.Text="无法加载终端，请检查 Microsoft Edge WebView2 运行时，或使用系统客户端。 "+ex.GetBaseException().Message;}
        }
        void Receive(object sender,CoreWebView2WebMessageReceivedEventArgs e) {
            if(disposed || e.Source!=Page)return;
            var msg=e.TryGetWebMessageAsString();
            if(msg=="BOOT_FAILED" && !ready){state.Text="无法加载本地终端组件，请重新安装 GlobalDesk 或使用系统客户端。";return;}
            if(msg=="READY" && !ready){
                ready=true;connect.IsEnabled=true;
                try {recalled=WorkspaceLogin.Recall(root,device,user.Text);}catch(IOException){recalled=null;}
                remember.IsChecked=recalled!=null;
                state.Text="输入此服务器的登录信息，或使用上方系统客户端。";
                if(recalled!=null||!String.IsNullOrEmpty(device.IdentityFile))Connect(true);
            }else if(msg.StartsWith("I") && shell!=null) {
                if(!input.TryAdd(msg.Substring(1)))state.Text="终端输入过快，请稍后再试。";
            }else if(msg.StartsWith("R")){
                int w,h;var sizes=msg.Substring(1).Split(',');
                if(sizes.Length!=2||!Int32.TryParse(sizes[0],out w)||!Int32.TryParse(sizes[1],out h))return;
                cols=Math.Max(2,Math.Min(800,w));rows=Math.Max(2,Math.Min(400,h));
                if(shell!=null)try{shell.ChangeWindowSize((uint)cols,(uint)rows,0,0);}catch(Exception ex){state.Text=ex.Message;}
            }
        }
        async void Connect(bool automatic) {
            if(!ready||connecting||started||disposed)return;
            string account=user.Text.Trim();if(account.Length==0){state.Text="请输入登录账号。";return;}
            string secret=automatic?recalled:password.Password;bool save=remember.IsChecked==true;
            connecting=true;login.IsEnabled=false;state.Text="正在验证服务器并登录…";
            var credentials=new WorkspaceLogin(root,device,account,secret,question=>owner.Dispatcher.Invoke(()=>!disposed &&
                MessageBox.Show(owner,"首次连接，请与服务器控制台核对主机指纹。\n\n"+question+"\n\n指纹一致并信任这台服务器？","确认 SSH 主机",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes));
            SshClient client=null;ShellStream stream=null;int width=cols,height=rows;
            try {
                client=await Task.Run(()=>credentials.OpenShell());if(disposed)return;
                stream=await Task.Run(()=>client.CreateShellStream("xterm-256color",(uint)width,(uint)height,0,0,65536));if(disposed)return;
                auth=credentials;ssh=client;shell=stream;started=true;
                login.Visibility=Visibility.Collapsed;state.Text="已连接 · "+account+"@"+device.Host;
                try{WorkspaceLogin.Remember(root,device,account,save?secret:null);opened();}catch(Exception err){state.Text+="  ·  "+err.Message;}
                password.Clear();recalled=null;
                var active=shell;
                reader=Task.Run(()=>ReadTerminal(active));
                writer=Task.Run(()=>WriteTerminal(active));
                LoadDir(null);web.Focus();
            }catch(Exception ex){
                if(!disposed){state.Text="登录失败。"+ex.GetBaseException().Message;recalled=null;password.Clear();password.Focus();}
            }finally{
                if(!started){if(stream!=null)stream.Dispose();if(client!=null)client.Dispose();credentials.Dispose();}
                connecting=false;if(!disposed)login.IsEnabled=true;
            }
        }
        void ReadTerminal(ShellStream active) {
            var bytes=new byte[16384];try {
                int size;
                while(!lifetime.IsCancellationRequested && (size=active.Read(bytes,0,bytes.Length))>0) {
                    string encoded=Convert.ToBase64String(bytes,0,size);
                    owner.Dispatcher.Invoke(()=>{if(!disposed)web.CoreWebView2.PostWebMessageAsString(encoded);});
                }
            }catch(Exception){if(disposed)return;}
            if(!disposed)owner.Dispatcher.BeginInvoke(new Action(()=>{if(!disposed)state.Text="终端会话已结束，可点「重新连接」。";}));
        }
        void WriteTerminal(ShellStream active) {
            try {foreach(string text in input.GetConsumingEnumerable(lifetime.Token)){
                var bytes=Encoding.UTF8.GetBytes(text);active.Write(bytes,0,bytes.Length);active.Flush();
            }}catch(Exception ex){if(!disposed)owner.Dispatcher.BeginInvoke(new Action(()=>{if(!disposed)state.Text=ex.Message;}));}
        }
        async void WithFiles(string progress,Func<SftpClient,Action> operation) {
            if(disposed||auth==null||busy)return;
            busy=true;fileActions.IsEnabled=false;transfer.Text=progress;
            await fileLock.WaitAsync();
            try {
                var result=await Task.Run(()=>{
                    lifetime.Token.ThrowIfCancellationRequested();
                    if(sftp==null||!sftp.IsConnected){if(sftp!=null)sftp.Dispose();sftp=auth.OpenFiles();}
                    return operation(sftp);
                });
                if(!disposed){transfer.Text="";if(result!=null)result();}
            }catch(Exception ex){if(!disposed)transfer.Text="文件操作未完成。"+ex.GetBaseException().Message;}
            finally{fileLock.Release();busy=false;if(!disposed)fileActions.IsEnabled=true;}
        }
        Action Listing(SftpClient c,string dir) {
            c.ChangeDirectory(String.IsNullOrEmpty(dir)?".":dir);
            string full=c.WorkingDirectory;
            var list=c.ListDirectory(full).Where(x=>x.Name!="."&&x.Name!="..")
                .Select(x=>new Row{Name=x.Name,FullName=x.FullName,Directory=x.IsDirectory,Regular=x.IsRegularFile})
                .OrderByDescending(x=>x.Directory).ThenBy(x=>x.Name,StringComparer.OrdinalIgnoreCase).ToList();
            return ()=>{directory=full;path.Text=full;path.ToolTip=full;entries.ItemsSource=list;};
        }
        void LoadDir(string dir){WithFiles("正在读取目录…",c=>Listing(c,dir));}
        void Upload(){
            if(directory==null||busy)return;
            var picker=new OpenFileDialog{Title="选择要上传的文件",CheckFileExists=true};
            if(picker.ShowDialog(owner)!=true)return;
            string dest=directory,src=picker.FileName;
            WithFiles("正在上传…",c=>{WorkspaceTransfers.Upload(c,dest,src,lifetime.Token);var list=Listing(c,dest);return ()=>{list();transfer.Text="已上传 "+Path.GetFileName(src);};});
        }
        void Download(){
            var item=entries.SelectedItem as Row;if(busy||item==null||!item.Regular){transfer.Text="请先选中一个文件。";return;}
            string suggested=String.Concat(item.Name.Select(x=>Path.GetInvalidFileNameChars().Contains(x)?'_':x));
            var picker=new SaveFileDialog{Title="保存远程文件",FileName=suggested,OverwritePrompt=true};
            if(picker.ShowDialog(owner)!=true)return;string dest=picker.FileName;
            WithFiles("正在下载…",c=>{WorkspaceTransfers.Download(c,item.FullName,dest,lifetime.Token);return ()=>{transfer.Text="已下载 "+Path.GetFileName(dest);};});
        }
        public void Dispose() {
            if(disposed)return;disposed=true;lifetime.Cancel();input.CompleteAdding();
            password.Clear();recalled=null;web.Dispose();
            // Stop the shell immediately; wait for any in-progress SFTP operation off the UI thread.
            var oldShell=shell;var oldSsh=ssh;var oldAuth=auth;
            Task.Run(async ()=>{
                if(oldShell!=null)oldShell.Dispose();if(oldSsh!=null)oldSsh.Dispose();
                await fileLock.WaitAsync();try{if(sftp!=null)sftp.Dispose();if(oldAuth!=null)oldAuth.Dispose();}finally{fileLock.Release();}
            });
        }
    }
}
