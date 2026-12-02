using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using GlobalDesk;

public static class Acceptance {
    static void Check(bool ok,string reason) {if(!ok)throw new Exception(reason);Console.WriteLine("PASS "+reason);}
    static void Flush() {Dispatcher.CurrentDispatcher.Invoke(new Action(delegate{}),DispatcherPriority.ApplicationIdle);}
    static T Control<T>(Desk desk,string name) where T:FrameworkElement {return (T)desk.Window.FindName(name);}
    static void Click(Button b){b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}
    static T Named<T>(DependencyObject parent,string name) where T:FrameworkElement {
        return (T)LogicalTreeHelper.FindLogicalNode(parent,name);
    }
    static void Editor(Button opener,Action<Window> inspect) {
        Exception problem=null;
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate {
            var dialog=Application.Current.Windows.OfType<Window>().Single(w=>w.Owner!=null);
            try { inspect(dialog); } catch(Exception ex) { problem=ex; }
            finally { if(dialog.IsVisible)dialog.Close(); }
        }));
        Click(opener);
        if(problem!=null)throw problem;
    }
    static void CaptureEditor(Window window) {
        var content=(FrameworkElement)window.Content;
        content.UpdateLayout();
        int width=(int)Math.Ceiling(content.ActualWidth),height=(int)Math.Ceiling(content.ActualHeight);
        var visual=new DrawingVisual();
        using(var ctx=visual.RenderOpen()){
            var bounds=new Rect(0,0,width,height);ctx.DrawRectangle(window.Background,null,bounds);
            ctx.DrawRectangle(new VisualBrush(content){Stretch=Stretch.Fill},null,bounds);
        }
        var image=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);image.Render(visual);
        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(image));
        using(var file=File.Create("GlobalDesk-login.png"))encoder.Save(file);
    }
    // Check only the generated test target's account metadata. No secret is read.
    static bool SavedUser(string host,string user){
        var info=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"cmdkey.exe"),"/list:TERMSRV/"+host){
            UseShellExecute=false,RedirectStandardOutput=true,CreateNoWindow=true
        };
        using(var p=Process.Start(info)){var result=p.StandardOutput.ReadToEnd();p.WaitForExit();return result.IndexOf(user,StringComparison.Ordinal)>=0;}
    }
    [DllImport("advapi32.dll",EntryPoint="CredDeleteW",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern bool DeleteTestLogin(string target,uint type,uint flags);
    [StructLayout(LayoutKind.Sequential)]
    struct TestCredential {
        public uint Flags, Type;
        public IntPtr Target, Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME Written;
        public uint Size;
        public IntPtr Blob;
        public uint Persist, Count;
        public IntPtr Attributes, Alias, User;
    }
    [DllImport("advapi32.dll",EntryPoint="CredReadW",CharSet=CharSet.Unicode,ExactSpelling=true,SetLastError=true)]
    static extern bool ReadTestTarget(string name,uint type,uint flags,out IntPtr value);
    [DllImport("advapi32.dll",ExactSpelling=true)]
    static extern void CredFree(IntPtr value);

    // Only the two reserved test-network targets can be checked by this fixture.
    static bool TestLogin(int index,string user,string password) {
        string host = index == 0 ? "192.0.2.201" : "198.51.100.202";
        IntPtr ptr;
        if (!ReadTestTarget("TERMSRV/" + host,1,0,out ptr)) {
            int error = Marshal.GetLastWin32Error();
            if (error != 1168) throw new System.ComponentModel.Win32Exception(error);
            return false;
        }
        try {
            if (user == null) return true;
            var value = (TestCredential)Marshal.PtrToStructure(ptr,typeof(TestCredential));
            if (Marshal.PtrToStringUni(value.User) != user || value.Size != password.Length * 2) return false;
            for (int i = 0; i < password.Length; i++)
                if ((ushort)Marshal.ReadInt16(value.Blob,i*2) != password[i]) return false;
            return true;
        } finally { CredFree(ptr); }
    }
    static void SelectCard(UniformGrid cards, int index) {
        var card=(Border)cards.Children[index];
        card.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
            PresentationSource.FromVisual(card),0,System.Windows.Input.Key.Space){RoutedEvent=UIElement.KeyDownEvent});
    }
    static void CheckSwitching(Desk desk,Profiles profiles,List<ProcessStartInfo> sent) {
        var hosts = new[]{"192.0.2.201","198.51.100.202"};
        var users = new[]{"switch-a-"+Guid.NewGuid().ToString("N"),"switch-b-"+Guid.NewGuid().ToString("N")};
        var passwords = new[]{Guid.NewGuid().ToString("N"),Guid.NewGuid().ToString("N")};
        var cards = Control<UniformGrid>(desk,"Cards");
        var inspector = Control<StackPanel>(desk,"Inspector");
        int owned = 0;
        Check(!TestLogin(0,null,null) && !TestLogin(1,null,null),"reserved test targets initially unused");
        try {
            for (int i=0; i<2; i++) {
                Editor(Control<Button>(desk,"Add"),form=>{
                    Named<TextBox>(form,"DeviceName").Text="RDP "+i;
                    Named<TextBox>(form,"DeviceHost").Text=hosts[i];
                    Named<TextBox>(form,"LoginUser").Text=users[i];
                    Named<PasswordBox>(form,"LoginPassword").Password=passwords[i];
                    Click(Named<Button>(form,"SaveDevice"));
                });
                owned++;
            }
            foreach (int i in new[]{0,1,0}) {
                SelectCard(cards,profiles.Items.FindIndex(x=>x.Host==hosts[i]));
                int before = sent.Count;
                Click(Named<Button>(inspector,"StartSession"));
                var invocation = sent.Last();
                var fields = File.ReadAllLines(invocation.Arguments.Trim('"'),Encoding.Unicode);
                Check(sent.Count==before+1 && fields.Contains("full address:s:"+hosts[i]+":3389")
                    && fields.Contains("username:s:"+users[i]) && !fields.Contains("prompt for credentials:i:1")
                    && TestLogin(i,users[i],passwords[i]),"selected device "+i+" supplies its own address, account and vault password");
            }
            string oldPath=sent.Last().Arguments.Trim('"');
            string oldBody=File.ReadAllText(oldPath);
            var beforeEdit=profiles.Items.Single(d=>d.Host==hosts[0]);
            Editor(Named<Button>(inspector,"ChangeLoginUser"),form=>{
                Named<TextBox>(form,"LoginUser").Text=users[0]+"-edited";
                Click(Named<Button>(form,"SaveDevice"));
            });
            profiles.Connect(beforeEdit);
            string changedPath=sent.Last().Arguments.Trim('"');
            var fieldsAfterEdit=File.ReadAllLines(changedPath);
            Check(changedPath!=oldPath && File.ReadAllText(oldPath)==oldBody
                && fieldsAfterEdit.Contains("username:s:"+users[0]+"-edited") && fieldsAfterEdit.Contains("prompt for credentials:i:1"),
                "editing the selected account keeps pending session intact and requests its new password");
        } finally {
            for (int i=0; i<owned; i++) DeleteTestLogin("TERMSRV/"+hosts[i],1,0);
        }
    }
    static void CheckConnectionCards(Desk desk,Profiles profiles,List<ProcessStartInfo> launched) {
        var expander=Control<Expander>(desk,"LocalCard");
        int before=profiles.Items.Count, launches=launched.Count;
        string hostname="import-"+Guid.NewGuid().ToString("N")+".invalid";
        try {
            expander.IsExpanded=true;
            Click(Control<Button>(desk,"QuickCopy"));
            string local=Clipboard.GetText();
            Check(local.StartsWith("GlobalDesk 连接卡 v1") && local.Contains("电脑："+Environment.MachineName)
                && local.Contains("账号："+Environment.UserDomainName+"\\"+Environment.UserName)
                && local.Split('\n').Length==5,"first-run quick copy includes local connection fields only");
            Editor(Control<Button>(desk,"Settings"),f=>{
                Check(((TextBlock)f.FindName("RdpState")).Text.Length>0,"host can see local Remote Desktop setting");
                Check(((Button)f.FindName("ReceiveAssist")).IsVisible,"target-side helper exposes attended assistance");
                ((RadioButton)f.FindName("Away")).IsChecked=true;
                var addresses=(ComboBox)f.FindName("Addresses");
                addresses.SelectedIndex=addresses.Items.Count-1;
                ((TextBox)f.FindName("ManualAddress")).Text=hostname;
                ((TextBox)f.FindName("Port")).Text="4349";((TextBox)f.FindName("Account")).Text="TEST\\reader";
                Click((Button)f.FindName("CopyCard"));
            });
            string card=Clipboard.GetText();
            Check(card.Contains("地址："+hostname) && card.Contains("端口：4349"),"manual outside-network endpoint copied with its port");
            Editor(Control<Button>(desk,"Add"),f=>{
                var paste=Named<Button>(f,"PasteCard");
                var name=Named<TextBox>(f,"DeviceName");
                name.Text="Desk";
                Clipboard.SetText("invalid connection card");
                Click(paste);
                Check(name.Text=="Desk" && Named<TextBlock>(f,"ImportFeedback").IsVisible,"invalid pasted data preserves manual fields");
                Clipboard.SetText(card);
                Named<PasswordBox>(f,"LoginPassword").Password=Guid.NewGuid().ToString("N");
                Click(paste);
                Check(name.Text==Environment.MachineName && Named<TextBox>(f,"DeviceHost").Text==hostname
                    && Named<TextBox>(f,"LoginUser").Text=="TEST\\reader" && Named<TextBox>(f,"DevicePort").Text=="4349"
                    && Named<PasswordBox>(f,"LoginPassword").Password.Length==0,"import fills all fields and clears any unrelated password");
                Check(profiles.Items.Count==before && launched.Count==launches,"pasting never saves or opens a connection automatically");
                Click(Named<Button>(f,"SaveDevice"));
            });
            var inspector=Control<StackPanel>(desk,"Inspector");
            Click(Named<Button>(inspector,"StartSession"));
            var fields=File.ReadAllLines(launched.Last().Arguments.Trim('"'));
            Check(profiles.Items.Count==before+1 && fields.Contains("full address:s:"+hostname+":4349")
                && fields.Contains("username:s:TEST\\reader"),"saved imported card launches the chosen endpoint and account");
            var later=new Desk(profiles,false,false);
            Check(!Control<Expander>(later,"LocalCard").IsExpanded,"subsequent startup can keep local data collapsed");
            later.Window.Close();
        } finally {Clipboard.Clear();}
    }
    static void CheckSsh(Desk desk, Profiles profiles, List<ProcessStartInfo> sent, string root) {
        int oldCount=profiles.Items.Count;
        try {
            Editor(Control<Button>(desk,"Add"),w=>{
                var kind=Named<ComboBox>(w,"DeviceKind");
                kind.SelectedIndex=1;
                var paste=Named<Button>(w,"PasteCard");
                Check(Named<TextBox>(w,"DevicePort").Text=="22" && !Named<PasswordBox>(w,"LoginPassword").IsVisible,
                    "SSH mode uses port 22 and native client authentication");
                Clipboard.SetText("ssh -p 32657 runner@127.0.0.1");Click(paste);
                Check(Named<TextBox>(w,"DeviceHost").Text=="127.0.0.1" && Named<TextBox>(w,"DevicePort").Text=="32657"
                    && Named<TextBox>(w,"LoginUser").Text=="runner","SSH paste extracts the address, nonstandard port and login");
                Clipboard.SetText("ssh example.org unexpected-extra");Click(paste);
                Check(Named<TextBox>(w,"DeviceHost").Text=="127.0.0.1" && profiles.Items.Count==oldCount,"invalid input leaves the pending server unchanged");
                Click(Named<Button>(w,"SaveDevice"));
            });
            var inspector=Control<StackPanel>(desk,"Inspector");
            Click(Named<Button>(inspector,"StartSession"));
            var info=sent.Last();
            Check(info.FileName.EndsWith(@"\OpenSSH\ssh.exe",StringComparison.OrdinalIgnoreCase) && !info.UseShellExecute
                && !info.CreateNoWindow && info.Arguments=="-p 32657 -l runner -- 127.0.0.1","selected card hands an interactive session to Windows OpenSSH");
            File.WriteAllText("ssh-test-args.txt",info.Arguments);
            var again=new Profiles(root,sent.Add);
            var server=again.Items.Single(x=>x.Host=="127.0.0.1" && x.Protocol=="SSH");
            var tempKey=Path.Combine(root,"test identity file");File.WriteAllText(tempKey,"test path only");
            server=server.Copy();server.IdentityFile=tempKey;
            again.Save(server);again=new Profiles(root,sent.Add);
            again.Connect(again.Items.Single(d=>d.Id==server.Id));var keyInfo=sent.Last();
            Check(keyInfo.Arguments.Contains("-i \""+tempKey+"\""),"local key path with spaces survives restart");
            var config=new ProcessStartInfo(keyInfo.FileName,"-G "+keyInfo.Arguments){
                UseShellExecute=false,RedirectStandardOutput=true,CreateNoWindow=true};
            using(var probe=Process.Start(config)){
                var lines=probe.StandardOutput.ReadToEnd().Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries);
                probe.WaitForExit();
                Check(probe.ExitCode==0 && lines.Contains("hostname 127.0.0.1") && lines.Contains("port 32657") && lines.Contains("user runner")
                    && lines.Any(l=>l.Replace('\\','/').EndsWith(tempKey.Replace('\\','/'),StringComparison.OrdinalIgnoreCase)),
                    "native Windows ssh resolves the saved host, login, port and chosen identity");
            }
            int before=sent.Count;File.Delete(tempKey);bool missing=false;
            try {again.Connect(server);} catch(FileNotFoundException){missing=true;}
            Check(missing && sent.Count==before,"missing selected key stops before launching");
            Editor(Control<Button>(desk,"Add"),w=>{
                Clipboard.SetText("ssh -l alex -p2223 [2001:db8::1]");Click(Named<Button>(w,"PasteCard"));
                Check(Named<ComboBox>(w,"DeviceKind").SelectedIndex==1 && Named<TextBox>(w,"DeviceHost").Text=="2001:db8::1"
                    && Named<TextBox>(w,"LoginUser").Text=="alex","SSH command switches the initial Windows form to IPv6 server mode");
            });
            // Regression: an existing device created with RDP and port 22 must be editable to SSH.
            Editor(Control<Button>(desk,"Add"),w=>{
                Named<TextBox>(w,"DeviceName").Text="Protocol conversion fixture";
                Named<TextBox>(w,"DeviceHost").Text="192.0.2.45";
                Named<TextBox>(w,"DevicePort").Text="22";
                Named<TextBox>(w,"LoginUser").Text="fixture";
                Click(Named<Button>(w,"SaveDevice"));
            });
            var old=profiles.Items.Single(x=>x.Name=="Protocol conversion fixture");
            Check(old.Protocol=="RDP" && old.Port==22,"legacy misconfigured device reproduced");
            inspector=Control<StackPanel>(desk,"Inspector");
            Editor(Named<Button>(inspector,"ChangeProtocol"),w=>{
                var mode=Named<ComboBox>(w,"DeviceKind");
                Check(mode!=null && mode.IsVisible && mode.SelectedIndex==0,"existing device exposes its protocol selector");
                mode.SelectedIndex=1;
                Check(Named<TextBox>(w,"DevicePort").Text=="22","switching existing RDP profile to SSH defaults to port 22");
                Click(Named<Button>(w,"SaveDevice"));
            });
            var converted=new Profiles(root,sent.Add).Items.Single(x=>x.Id==old.Id);
            Check(converted.Protocol=="SSH" && converted.Port==22 && converted.Host==old.Host && converted.User==old.User,"editing persists SSH protocol without replacing the device");
            Click(Named<Button>(Control<StackPanel>(desk,"Inspector"),"StartSession"));
            Check(sent.Last().FileName.EndsWith(@"\OpenSSH\ssh.exe",StringComparison.OrdinalIgnoreCase),"converted profile opens SSH, not RDP");
            Editor(Named<Button>(Control<StackPanel>(desk,"Inspector"),"ChangeProtocol"),w=>{
                Named<ComboBox>(w,"DeviceKind").SelectedIndex=0;
                Check(Named<TextBox>(w,"DevicePort").Text=="3389","switching back to RDP defaults to port 3389");
                Click(Named<Button>(w,"SaveDevice"));
            });
            Check(profiles.Items.Single(x=>x.Id==old.Id).Protocol=="RDP","existing SSH profile can switch back to RDP");
        } finally {Clipboard.Clear();}
    }
    [STAThread] public static int Main(){
        var root=Path.Combine(Path.GetTempPath(),"GlobalDesk-Acceptance-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try {
            // This is the element layout saved by the WinForms 1.2 XmlSerializer.
            File.WriteAllText(Path.Combine(root,"devices.xml"),"<ArrayOfDevice><Device><Id>48dd59e13e2747d1b3d79db41ee8dc00</Id><Name>工作电脑</Name><Region>中国</Region><Host>192.0.2.10</Host><Port>3389</Port><User>demo</User><Protocol>RDP</Protocol><Favorite>true</Favorite><Last></Last></Device></ArrayOfDevice>");
            var sent=new List<ProcessStartInfo>();
            var data=new Profiles(root,sent.Add);
            Check(data.Items.Count==1 && data.Items[0].Favorite && data.Items[0].User=="demo","load existing 1.2 profile");
            data.Save(new Device{Name="新加坡服务器",Host="192.0.2.20",Port=22,Protocol="SSH",Region="新加坡",Favorite=true});
            data.Save(new Device{Name="美国云服务器",Host="203.0.113.10",Port=22,Protocol="SSH",Region="美国"});
            data.Save(new Device{Name="香港工作站",Host="198.51.100.20",Region="香港"});
            var reloaded=new Profiles(root,sent.Add);
            var app=new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
            var desk=new Desk(reloaded,true);
            desk.Window.Width=1450;desk.Window.Height=875;desk.Window.Show();Flush();desk.Window.UpdateLayout();
            Check(Control<Expander>(desk,"LocalCard").IsExpanded,"local connection data visible on first launch");
            Control<Expander>(desk,"LocalCard").IsExpanded=false;
            var cards=Control<UniformGrid>(desk,"Cards");Check(cards.Children.Count==4,"four saved devices rendered");
            Check(desk.Window.Icon!=null,"embedded desktop and window icon");
            // Render the application's visual tree at the preview size independently
            // of the smaller display attached to a hosted runner.
            var element=(FrameworkElement)desk.Window.Content;
            desk.Window.Content=null;
            var frame=new Border{Child=element,Width=1450,Height=900,Background=desk.Window.Background,
                UseLayoutRounding=true,SnapsToDevicePixels=true};
            frame.Resources.MergedDictionaries.Add(desk.Window.Resources);
            TextElement.SetFontFamily(frame,desk.Window.FontFamily);
            TextElement.SetFontSize(frame,desk.Window.FontSize);
            TextElement.SetForeground(frame,desk.Window.Foreground);
            frame.Measure(new Size(1450,900));frame.Arrange(new Rect(0,0,1450,900));frame.UpdateLayout();
            var image=new RenderTargetBitmap(1450,900,96,96,PixelFormats.Pbgra32);image.Render(frame);
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(image));
            using(var s=File.Create("GlobalDesk-home.png"))encoder.Save(s);
            frame.Child=null;desk.Window.Close();
            // Validate the external launch entry point separately from the embedded workspace.
            desk=new Desk(reloaded,false,false);desk.Window.Show();Flush();
            cards=Control<UniformGrid>(desk,"Cards");
            Check(desk.Window.FindName("Search")==null,"search box removed");
            var groups=Control<StackPanel>(desk,"Groups");
            var renameSource=reloaded.Items.Single(d=>d.Region=="美国");
            var beforeGroup=renameSource.Copy();beforeGroup.Region="未分组";reloaded.Save(beforeGroup);
            desk.Render();
            var ungrouped=groups.Children.OfType<Button>().Single(b=>((TextBlock)((DockPanel)b.Content).Children[2]).Text=="未分组");
            Click(ungrouped);
            Exception groupError=null;
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>{
                var dialog=Application.Current.Windows.OfType<Window>().Single(w=>w.Owner!=null);
                try{Named<TextBox>(dialog,"GroupName").Text="美国";Click(Named<Button>(dialog,"SaveGroup"));}
                catch(Exception ex){groupError=ex;}finally{if(dialog.IsVisible)dialog.Close();}
            }));
            ((MenuItem)ungrouped.ContextMenu.Items[0]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            if(groupError!=null)throw groupError;
            var groupReload=new Profiles(root,sent.Add).Items.Single(d=>d.Id==beforeGroup.Id);
            Check(groupReload.Region=="美国" && groupReload.Host==beforeGroup.Host && groupReload.Port==beforeGroup.Port && groupReload.User==beforeGroup.User && groupReload.Protocol==beforeGroup.Protocol,
                "renaming ungrouped devices persists and preserves connection settings");
            Check(Control<TextBlock>(desk,"Heading").Text=="美国","renamed group remains selected");
            Click(groups.Children.OfType<Button>().First(b=>((TextBlock)((DockPanel)b.Content).Children[2]).Text=="美国"));
            Check(cards.Children.Count==1,"region filter without search");
            var inspector=Control<StackPanel>(desk,"Inspector");
            var oldSsh=Named<Button>(inspector,"StartSession");
            Check(oldSsh.IsEnabled && oldSsh.Content.ToString().Contains("SSH"),"legacy SSH profile offers the native terminal");
            Click(oldSsh);
            Check(sent.Count==1 && sent[0].Arguments=="-p 22 -- 203.0.113.10","legacy blank-user profile uses OpenSSH default account");
            sent.Clear();
            Click((Button)Control<StackPanel>(desk,"Nav").Children[0]); Click(Control<Button>(desk,"List")); Check(cards.Columns==1,"list switch");
            Click(Control<Button>(desk,"Tiles")); Check(cards.Columns==2,"grid switch");
            var first=(Border)cards.Children[0];first.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,PresentationSource.FromVisual(first),0,System.Windows.Input.Key.Space){RoutedEvent=UIElement.KeyDownEvent});
            Click(inspector.Children.OfType<Button>().First(b=>b.Name=="StartSession"));
            Check(sent.Count==1,"one click produces one launch request");
            var args=sent.Single();var rdp=args.Arguments.Trim('"');var body=File.ReadAllText(rdp,Encoding.Unicode);
            Check(args.FileName==Path.Combine(Environment.SystemDirectory,"mstsc.exe") && !args.UseShellExecute,"explicit system mstsc executable");
            Check(body.Contains("full address:s:192.0.2.10:3389\r\n") && body.Contains("username:s:demo\r\n"),"saved destination and account match");
            Check(!body.Contains("password") && !File.ReadAllText(Path.Combine(root,"devices.xml")).ToLowerInvariant().Contains("password"),"no password field in either file");
            var restarted=new Profiles(root,sent.Add);restarted.Connect(restarted.Items[0]);
            Check(sent.Count==2 && sent[1].Arguments==args.Arguments && !String.IsNullOrEmpty(restarted.Items[0].Last),"same profile on repeat launch after reload");
            string marker=Guid.NewGuid().ToString("N");
            string host="gd-"+marker+".invalid",account="sample-"+marker.Substring(0,8),changed=account+"-two";
            string firstPass=Guid.NewGuid().ToString("N"),newPass=Guid.NewGuid().ToString("N");
            try {
                Editor(Named<Button>(inspector,"ChangeLoginPassword"),f=>CaptureEditor(f));
                Editor(Control<Button>(desk,"Add"),f=>{
                    Named<TextBox>(f,"DeviceName").Text="测试工作电脑";
                    Named<TextBox>(f,"DeviceHost").Text=host;
                    Named<TextBox>(f,"LoginUser").Text=account;
                    Named<PasswordBox>(f,"LoginPassword").Password=firstPass;
                    Click(Named<Button>(f,"SaveDevice"));
                });
                Check(SavedUser(host,account),"new device saves scoped Windows credential with supplied account");
                Editor(Named<Button>(inspector,"ChangeLoginPassword"),f=>{
                    var input=Named<PasswordBox>(f,"LoginPassword");
                    Check(input.IsVisible && input.SecurePassword.Length==0,"password pencil opens empty masked editor");
                    Named<TextBox>(f,"LoginUser").Text=changed;input.Password=newPass;
                    Click(Named<Button>(f,"SaveDevice"));
                });
                Check(SavedUser(host,changed),"editing replaces target credential and login account");
                Editor(Named<Button>(inspector,"ChangeLoginUser"),f=>{
                    Check(Named<TextBox>(f,"LoginUser").Text==changed,"account pencil opens saved account");
                    Named<TextBox>(f,"DeviceName").Text="修改后的电脑";Click(Named<Button>(f,"SaveDevice"));
                });
                var again=new Profiles(root,sent.Add);var edited=again.Items.Single(x=>x.Host==host);
                Check(edited.User==changed && SavedUser(host,changed),"blank password edit preserves saved credential and account across reload");
                again.Connect(edited);
                string profileXml=File.ReadAllText(Path.Combine(root,"devices.xml"));
                string rdpText=File.ReadAllText(sent.Last().Arguments.Trim('"'),Encoding.Unicode);
                Check(new[]{firstPass,newPass}.All(p=>!profileXml.Contains(p)&&!rdpText.Contains(p)&&!sent.Last().Arguments.Contains(p)),"generated test passwords absent from XML, RDP and launch arguments");
            } finally {DeleteTestLogin("TERMSRV/"+host,1,0);}
            CheckSwitching(desk,reloaded,sent);
            CheckConnectionCards(desk,reloaded,sent);
            int oldLaunches=sent.Count;
            Editor(Control<Button>(desk,"HelpPC"),w=>{
                Check(w.Title=="发起无密码协助" && Named<TextBlock>(w,"AssistInstructions").Text.Contains("6 位")
                    && Named<Button>(w,"OpenQuickAssist").IsVisible,"attended assistance is accessible without a device or credentials");
            });
            Editor(Control<Button>(desk,"Add"),w=>{
                Named<TextBox>(w,"DeviceName").Text="无密码测试电脑";
                var password=Named<PasswordBox>(w,"LoginPassword");password.Password=Guid.NewGuid().ToString("N");
                Named<CheckBox>(w,"NoPasswordMode").IsChecked=true;
                Check(password.Password.Length==0 && !password.IsVisible && !Named<TextBox>(w,"DeviceHost").IsVisible,
                    "attended mode clears password and needs only a device name");
                Click(Named<Button>(w,"SaveDevice"));
            });
            var assistDevice=new Profiles(root,sent.Add).Items.Single(x=>x.Name=="无密码测试电脑");
            Check(assistDevice.Protocol=="QuickAssist" && assistDevice.Host=="" && assistDevice.User=="","attended choice survives restart without account or IP");
            Editor(Named<Button>(inspector,"StartSession"),w=>{
                Check(w.Title=="发起无密码协助" && Named<TextBlock>(w,"AssistInstructions").Text.Contains("允许"),
                    "saved passwordless device leads to consent-based assistance");
            });
            Check(sent.Count==oldLaunches,"attended mode never invokes the RDP credential launcher");
            CheckSsh(desk,reloaded,sent,root);
            desk.Window.Close();app.Shutdown();return 0;
        } catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
}
