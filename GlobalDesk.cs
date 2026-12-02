using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace GlobalDesk {
    public static class Program {
        [STAThread]
        public static void Main() {
            bool first;
            using (var mutex = new Mutex(true, @"Local\GlobalDesk.Client", out first)) {
                if (!first) { MessageBox.Show("GlobalDesk 已经打开，请从任务栏切换。"); return; }
                try {
                    var app = new Application();
                    string data = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GlobalDesk");
                    string seen = System.IO.Path.Combine(data, "local-info-seen");
                    bool firstView = !File.Exists(seen);
                    var ui = new Desk(new Profiles(data, p => Process.Start(p)), firstView);
                    if (firstView) ui.Window.ContentRendered += delegate {
                        try { Directory.CreateDirectory(data); File.WriteAllText(seen, "1"); }
                        catch (IOException) { }
                        catch (UnauthorizedAccessException) { }
                    };
                    app.Run(ui.Window);
                } catch (Exception ex) { MessageBox.Show(ex.Message, "GlobalDesk"); }
            }
        }
    }
    public sealed class Desk {
        static readonly Brush Bg=B("#0D1118"), Tile=B("#121821"), Input=B("#181E28"), Line=B("#313A48"), Text=B("#EDF2F8"), Muted=B("#A4AFBE"), Blue=B("#287FF5"), Gold=B("#F4BF55");
        static readonly Thickness Zero=new Thickness(0);
        readonly Profiles profiles;
        readonly SessionWorkspace work;
        string chosen, section="全部设备";
        bool list;
        public Window Window { get; private set; }
        static Brush B(string hex) { var brush=(SolidColorBrush)new BrushConverter().ConvertFromString(hex); brush.Freeze(); return brush; }
        T Find<T>(string name) where T:FrameworkElement { return (T)Window.FindName(name); }
        static TextBlock T(string s, double size, Brush color, bool bold=false) {
            return new TextBlock { Text=s, FontSize=size, Foreground=color, FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,
                VerticalAlignment=VerticalAlignment.Center, TextTrimming=TextTrimming.CharacterEllipsis };
        }
        static TextBlock Glyph(string symbol,double size,Brush color) {
            var t=T(symbol,size,color); t.FontFamily=new FontFamily("Segoe MDL2 Assets"); return t;
        }
        static FrameworkElement Badge(string protocol, double width) {
            string drawing=protocol=="SSH"
                ?"M3,3 L25,3 25,11 3,11 Z M3,15 L25,15 25,23 3,23 Z M7,7 L8,7 M7,19 L8,19 M18,7 L21,7 M18,19 L21,19"
                :protocol=="VNC"?"M5,4 L23,4 23,18 5,18 Z M2,21 L26,21":"M2,3 L26,3 26,19 2,19 Z M14,19 L14,24 M8,24 L20,24";
            var outline=new System.Windows.Shapes.Path{Data=Geometry.Parse(drawing),Stroke=B("#75B7F7"),StrokeThickness=2.3,
                StrokeLineJoin=PenLineJoin.Round,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round};
            return new Border { Width=width,Height=width,CornerRadius=new CornerRadius(9),Background=B("#222D3C"),
                Child=new Viewbox { Margin=new Thickness(width*0.19),Child=outline } };
        }
        static Button Btn(object content,Action action,string hint=null) {
            var b=new Button {Content=content,ToolTip=hint}; b.Click+=delegate {action();}; return b;
        }
        void Guard(Action a) { try {a();} catch(Exception ex){MessageBox.Show(Window,ex.Message,"GlobalDesk",MessageBoxButton.OK,MessageBoxImage.Information);} }
        void Bind(string id,Action a) {Find<Button>(id).Click+=delegate {Guard(a);};}
        public Desk(Profiles profiles, bool showLocalInfo=true, bool embeddedSessions=true) {
            this.profiles=profiles;
            var asm=typeof(Desk).Assembly;
            using(var s=asm.GetManifestResourceStream("Desk.xaml")) Window=(Window)XamlReader.Load(s);
            using(var s=asm.GetManifestResourceStream("GlobalDesk.ico")) {
                var frames=new IconBitmapDecoder(s,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad).Frames;
                Window.Icon=frames.OrderByDescending(i=>i.PixelWidth).First();
                Action<double> applyScale=scale=>{
                    foreach(string name in new[]{"TitleIcon","BrandIcon"}) {
                        var icon=Find<Image>(name);
                        int pixels=(int)Math.Ceiling(icon.Width*scale);
                        icon.Source=frames.Where(i=>i.PixelWidth>=pixels).OrderBy(i=>i.PixelWidth).FirstOrDefault()??Window.Icon;
                        RenderOptions.SetBitmapScalingMode(icon,BitmapScalingMode.HighQuality);
                    }
                };
                applyScale(1);
                Window.SourceInitialized+=delegate {applyScale(VisualTreeHelper.GetDpi(Window).DpiScaleX);};
                Window.DpiChanged+=delegate(object sender,DpiChangedEventArgs e){applyScale(e.NewDpi.DpiScaleX);};
            }
            if(embeddedSessions) work=new SessionWorkspace(Window,profiles,()=>Render());
            Bind("Minimize",()=>Window.WindowState=WindowState.Minimized);
            Bind("Maximize",()=>Window.WindowState=Window.WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized);
            Bind("CloseWindow",()=>Window.Close()); Bind("Settings",LocalInfo); Bind("Add",()=>Edit(null)); Bind("EmptyAction",()=>Edit(null));
            var localCard=Find<Expander>("LocalCard");
            localCard.Expanded+=delegate {RefreshLocal();};
            localCard.IsExpanded=showLocalInfo;
            if (!showLocalInfo) RefreshLocal();
            Bind("HelpPC",()=>QuickAssist.Open(Window,true));
            Bind("QuickCopy",()=>{
                HostInfo info=RefreshLocal();
                Clipboard.SetText(info.LocalCard().ToString());
                Find<TextBlock>("LocalSummary").Text+="\n已复制，可在另一台电脑上粘贴。";
            });
            Bind("Tiles",()=>{list=false;Render();}); Bind("List",()=>{list=true;Render();});
            Render();
        }
        List<Device> Visible() {
            IEnumerable<Device> q=profiles.Items;
            if(section=="收藏设备") q=q.Where(d=>d.Favorite);
            else if(section=="最近连接") q=q.Where(d=>!String.IsNullOrEmpty(d.Last)).OrderByDescending(d=>d.Last);
            else if(section!="全部设备") q=q.Where(d=>section==(d.Region??""));
            return q.ToList();
        }
        void NavItem(StackPanel parent,string label,string glyph,int count,bool isGroup=false) {
            var row=new DockPanel();
            var counter=new Border {Background=B("#202936"),CornerRadius=new CornerRadius(5),Padding=new Thickness(8,2,8,2),Child=T(count.ToString(),12,Muted)};
            DockPanel.SetDock(counter,Dock.Right); row.Children.Add(counter);
            var icon=Glyph(glyph,17,Text);icon.Margin=new Thickness(0,0,12,0);row.Children.Add(icon);row.Children.Add(T(label,15,Text,label==section));
            var b=Btn(row,()=>{section=label;Render();});b.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            b.Background=label==section?B("#19314C"):Brushes.Transparent;b.BorderThickness=Zero;b.Height=41;b.Margin=new Thickness(0,1,0,1);
            if(isGroup){
                b.ToolTip="右键或按 F2 重命名分组";
                var menu=new ContextMenu();
                var rename=new MenuItem{Header="重命名分组",Name="RenameGroup"};
                rename.Click+=delegate{Guard(()=>RenameGroup(label));};
                menu.Items.Add(rename);b.ContextMenu=menu;
                b.KeyDown+=delegate(object sender,KeyEventArgs e){if(e.Key==Key.F2){e.Handled=true;Guard(()=>RenameGroup(label));}};
            }
            parent.Children.Add(b);
        }
        public void Render() {
            var nav=Find<StackPanel>("Nav");nav.Children.Clear();
            NavItem(nav,"全部设备","\uE7F8",profiles.Items.Count);NavItem(nav,"收藏设备","\uE734",profiles.Items.Count(x=>x.Favorite));NavItem(nav,"最近连接","\uE823",profiles.Items.Count(x=>!String.IsNullOrEmpty(x.Last)));
            var groups=Find<StackPanel>("Groups");groups.Children.Clear();
            foreach(var g in profiles.Items.GroupBy(d=>d.Region??"").OrderBy(g=>g.Key)) NavItem(groups,g.Key,"\uE8B7",g.Count(),true);
            Find<TextBlock>("Heading").Text=section=="全部设备"?"我的设备":section;
            var rows=Visible();
            var selected=rows.FirstOrDefault(d=>d.Id==chosen)??rows.FirstOrDefault();
            chosen=selected==null?null:selected.Id;
            var cards=Find<UniformGrid>("Cards");cards.Children.Clear();cards.Columns=list?1:2;
            foreach(var d in rows) cards.Children.Add(Card(d));
            Find<Button>("Tiles").BorderBrush=list?Line:Blue;Find<Button>("List").BorderBrush=list?Blue:Line;
            Find<StackPanel>("Empty").Visibility=rows.Count==0?Visibility.Visible:Visibility.Collapsed;
            Find<TextBlock>("EmptyText").Text=profiles.Items.Count==0?"还没有保存的设备":"没有匹配的设备";
            Find<Button>("EmptyAction").Visibility=profiles.Items.Count==0?Visibility.Visible:Visibility.Collapsed;
            Details(selected);
        }
        void RenameGroup(string oldName) {
            var dialog=Dialog("重命名分组",380);
            var form=new StackPanel{Margin=new Thickness(22)};
            dialog.Content=form;
            var name=Field(form,"分组名称",oldName);name.Name="GroupName";name.MaxLength=50;
            var hint=T("保存后将同步修改该分组内所有设备的分组名称，连接信息保持不变。",12,Muted);
            hint.TextWrapping=TextWrapping.Wrap;hint.Margin=new Thickness(0,8,0,14);form.Children.Add(hint);
            var save=Btn("保存分组",()=>{
                try{
                    string updated=name.Text.Trim();
                    profiles.RenameGroup(oldName,updated);
                    if(section==oldName)section=updated;
                    dialog.DialogResult=true;
                }catch(Exception ex){MessageBox.Show(dialog,ex.Message,"无法重命名");}
            });
            save.Name="SaveGroup";save.IsDefault=true;save.Height=38;save.Background=Blue;form.Children.Add(save);
            dialog.ContentRendered+=delegate{name.Focus();name.SelectAll();};
            if(dialog.ShowDialog()==true)Render();
        }
        void Favorite(Device d) {Guard(()=>{var copy=d.Copy();copy.Favorite=!d.Favorite;profiles.Save(copy);Render();});}
        void Connect(Device d) {
            Guard(()=>{
                if(d.Protocol==QuickAssist.Protocol) {
                    if(!QuickAssist.Open(Window,true)) return;
                    var copy=d.Copy();copy.Last=DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");profiles.Save(copy);
                } else if(work!=null) work.Open(d);
                else profiles.Connect(d);
                Render();
            });
        }
        Border Card(Device d) {
            bool active=d.Id==chosen;
            var border=new Border { Background=Tile,BorderBrush=active?Blue:Line,BorderThickness=new Thickness(active?2:1),
                CornerRadius=new CornerRadius(10),Padding=new Thickness(active?15:16),Margin=new Thickness(0,0,12,14),Focusable=true,Cursor=Cursors.Hand};
            var body=new StackPanel();
            var top=new DockPanel();
            var fav=Btn(Glyph(d.Favorite?"\uE735":"\uE734",16,d.Favorite?Gold:Muted),()=>Favorite(d),"切换收藏");
            fav.Padding=new Thickness(4);fav.Background=Brushes.Transparent;fav.BorderThickness=Zero;DockPanel.SetDock(fav,Dock.Right);top.Children.Add(fav);
            var badge=Badge(d.Protocol,list?35:62);badge.Margin=new Thickness(0,0,14,0);top.Children.Add(badge);
            var ns=new StackPanel {VerticalAlignment=VerticalAlignment.Center};ns.Children.Add(T(d.Name,19,Text,true));
            var status=T(String.IsNullOrEmpty(d.Last)?"●  未检测":"●  已发起过连接",13,Muted);status.Margin=new Thickness(0,5,0,0);ns.Children.Add(status);top.Children.Add(ns);body.Children.Add(top);
            if(!list) {
                var tag=new Border{Child=T(d.Protocol==QuickAssist.Protocol?"快速助手":d.Protocol,14,B("#77B8F6")),Background=B("#192739"),CornerRadius=new CornerRadius(5),Padding=new Thickness(9,2,9,2),HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,19,0,15)};
                body.Children.Add(tag);body.Children.Add(new Border{Height=1,Background=Line});
            }
            var foot=new DockPanel{Margin=new Thickness(0,list?6:9,0,0)};
            var region=T(d.Region,14,Muted);region.Margin=new Thickness(8,0,4,0);DockPanel.SetDock(region,Dock.Right);foot.Children.Add(region);
            var ip=T(d.Protocol==QuickAssist.Protocol?"协助码连接":d.Host,15,Text);ip.FontFamily=new FontFamily("Segoe UI");foot.Children.Add(ip);body.Children.Add(foot);
            border.Child=body;
            border.MouseLeftButtonDown+=delegate(object o,MouseButtonEventArgs e){
                if(e.ClickCount==2) {Connect(d);e.Handled=true;return;}
                chosen=d.Id;
                foreach(Border b in Find<UniformGrid>("Cards").Children){bool on=b==border;b.BorderBrush=on?Blue:Line;b.BorderThickness=new Thickness(on?2:1);b.Padding=new Thickness(on?15:16);}
                Details(d);
            };
            border.KeyDown+=delegate(object o,KeyEventArgs e){if(e.Key==Key.Enter){Connect(d);e.Handled=true;}else if(e.Key==Key.Space){chosen=d.Id;Render();e.Handled=true;}};
            return border;
        }
        void DetailRow(StackPanel parent,string label,string glyph,string value,Action extra=null,string actionGlyph=null) {
            var grid=new Grid {Margin=new Thickness(0,0,0,16)};
            grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(88)});grid.ColumnDefinitions.Add(new ColumnDefinition());
            var key=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
            key.Children.Add(Glyph(glyph,15,Muted));var name=T(label,13,Muted);name.Margin=new Thickness(11,0,0,0);key.Children.Add(name);grid.Children.Add(key);
            var field=new Border{Background=Input,BorderBrush=Line,BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(6),Padding=new Thickness(10,0,6,0),Height=43};
            var content=new DockPanel();
            if(extra!=null){var btn=Btn(Glyph(actionGlyph,14,Muted),()=>Guard(extra),label=="地址"?"复制地址":"编辑"+label);btn.Name=label=="密码"?"ChangeLoginPassword":label=="账号"?"ChangeLoginUser":label=="协议"?"ChangeProtocol":"CopyAddress";btn.Padding=new Thickness(6);btn.Background=Brushes.Transparent;btn.BorderThickness=Zero;DockPanel.SetDock(btn,Dock.Right);content.Children.Add(btn);}
            var text=T(value,13,Text);text.ToolTip=value;content.Children.Add(text);field.Child=content;Grid.SetColumn(field,1);grid.Children.Add(field);parent.Children.Add(grid);
        }
        void Details(Device d) {
            var view=Find<StackPanel>("Inspector");view.Children.Clear();
            if(d==null){view.Children.Add(T("设备详情",20,Text,true));var tip=T("选中设备后可在这里连接。",13,Muted);tip.Margin=new Thickness(0,12,0,0);view.Children.Add(tip);return;}
            var header=new DockPanel{Margin=new Thickness(0,10,0,23)};
            var star=Btn(Glyph(d.Favorite?"\uE735":"\uE734",16,d.Favorite?Gold:Muted),()=>Favorite(d),"切换收藏");star.Height=34;star.Width=34;star.Padding=Zero;star.VerticalAlignment=VerticalAlignment.Center;DockPanel.SetDock(star,Dock.Right);header.Children.Add(star);
            var badge=Badge(d.Protocol,68);badge.Margin=new Thickness(0,0,14,0);header.Children.Add(badge);
            var words=new StackPanel{VerticalAlignment=VerticalAlignment.Center};words.Children.Add(T(d.Name,19,Text,true));
            words.Children.Add(T(String.IsNullOrEmpty(d.Last)?"未检测":"最近发起 "+d.Last,11,Muted));header.Children.Add(words);view.Children.Add(header);
            view.Children.Add(new Border{Height=1,Background=Line,Margin=new Thickness(0,0,0,22)});
            if(d.Protocol==QuickAssist.Protocol) {
                var guide=T("双方打开快速助手，对方输入 6 位协助码并允许后即可共享屏幕。",14,Muted);
                guide.TextWrapping=TextWrapping.Wrap;guide.Margin=new Thickness(0,2,0,15);view.Children.Add(guide);
                var help=Btn("发起无密码协助",()=>Connect(d));help.Name="StartSession";help.Background=Blue;help.Height=42;view.Children.Add(help);
                var change=Btn("编辑设备",()=>Edit(d));change.Height=40;change.Margin=new Thickness(0,9,0,0);view.Children.Add(change);
                return;
            }
            DetailRow(view,"地址","\uE7F8",d.Host,()=>Clipboard.SetText(d.Host),"\uE8C8");DetailRow(view,"端口","\uE774",d.Port.ToString());
            bool rdp=String.Equals(d.Protocol,"RDP",StringComparison.OrdinalIgnoreCase);
            DetailRow(view,"账号","\uE77B",String.IsNullOrWhiteSpace(d.User)?"连接时填写":d.User,()=>Edit(d,"user"),"\uE70F");
            bool server=SshSession.IsServer(d);
            if(server) {
                DetailRow(view,"登录方式","\uE72E",String.IsNullOrEmpty(d.IdentityFile)?"账号密码":System.IO.Path.GetFileName(d.IdentityFile));
                if(work!=null) DetailRow(view,"密码","\uE72E","设置或更改",()=>Edit(d,"password"),"\uE70F");
            }
            else DetailRow(view,"密码","\uE72E",rdp?"设置或更改":"—",rdp?(Action)(()=>Edit(d,"password")):null,"\uE70F");
            DetailRow(view,"协议","\uE839",d.Protocol,(rdp || server)?(Action)(()=>Edit(d,"protocol")):null,"\uE70F");
            if(rdp && d.Port==22){
                var warning=T("当前使用 RDP 协议和 22 端口。如果这是 Linux 服务器，请点击协议旁的编辑按钮切换到 SSH。",12,Muted);
                warning.TextWrapping=TextWrapping.Wrap;warning.Margin=new Thickness(0,0,0,8);view.Children.Add(warning);
            }
            var connect=Btn(server?"打开 SSH 终端":"▷   连接设备",()=>Connect(d));connect.Name="StartSession";connect.Background=Blue;connect.BorderThickness=Zero;connect.Height=42;connect.Margin=new Thickness(0,9,0,10);connect.IsEnabled=rdp || server;view.Children.Add(connect);
            if(work!=null && (rdp || server)) {
                var external=Btn("用系统客户端打开",()=>Guard(()=>{profiles.Connect(d);Render();}));
                external.Margin=new Thickness(0,0,0,8);view.Children.Add(external);
            }
            var edit=Btn("编辑设备",()=>Edit(d));edit.Height=40;view.Children.Add(edit);
        }
        Window Dialog(string title,double width) {
            var win=new Window {Title=title,Owner=Window,Width=width,SizeToContent=SizeToContent.Height,MaxHeight=Math.Max(430,SystemParameters.WorkArea.Height-50),
                WindowStartupLocation=WindowStartupLocation.CenterOwner,ResizeMode=ResizeMode.NoResize,Foreground=Text,Background=Bg,Resources=new ResourceDictionary(),Icon=Window.Icon,FontFamily=Window.FontFamily,FontSize=14};
            win.Resources.MergedDictionaries.Add(Window.Resources);return win;
        }
        static TextBox Field(StackPanel parent,string label,string value) {
            var lbl=T(label,13,Muted);lbl.Margin=new Thickness(0,8,0,5);parent.Children.Add(lbl);
            var tb=new TextBox{Text=value??"",Height=36};parent.Children.Add(tb);return tb;
        }
        static string AddressGuide() {
            return "在要连接的电脑上，从 GlobalDesk 左下角展开「本机连接信息」，或双击免安装的 GlobalDesk 取连接信息工具。同一网络可直接复制；异地先接入同一专用网络，再选择组网地址。回到这里点「粘贴连接信息」。";
        }
        void Edit(Device old,string focus="name") {
            var d=old==null?new Device():old.Copy();
            if(old==null && section!="全部设备" && section!="收藏设备" && section!="最近连接")d.Region=section;
            var f=Dialog(old==null?"新建设备":"编辑设备",465);
            var form=new StackPanel{Margin=new Thickness(24,16,24,22)};f.Content=new ScrollViewer{Content=form,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
            bool wasServer=SshSession.IsServer(d);
            var kind=new ComboBox {Name="DeviceKind",Height=34,Margin=new Thickness(0,0,0,7),VerticalContentAlignment=VerticalAlignment.Center};
            kind.Items.Add("Windows 电脑 · 远程桌面");kind.Items.Add("Linux 服务器 · SSH");
            kind.SelectedIndex=wasServer?1:0;
            if(old==null || wasServer || String.Equals(d.Protocol,"RDP",StringComparison.OrdinalIgnoreCase) || d.Protocol==QuickAssist.Protocol){
                var kindLabel=T("设备类型 / 连接协议",13,Muted);kindLabel.Margin=new Thickness(0,0,0,5);
                form.Children.Add(kindLabel);form.Children.Add(kind);
            }
            var name=Field(form,"设备名称（例如：家里的电脑）",d.Name);var host=Field(form,"连接地址（IP 或电脑名称）",d.Host);
            var guide=Btn("如何获取地址？",()=>MessageBox.Show(f,AddressGuide(),"获取连接地址"));guide.HorizontalAlignment=HorizontalAlignment.Left;guide.Foreground=B("#82BEFF");guide.Background=Brushes.Transparent;guide.BorderThickness=Zero;guide.Padding=new Thickness(0,8,0,8);form.Children.Add(guide);
            name.Name="DeviceName";host.Name="DeviceHost";
            var user=Field(form,"登录账号（可选）",d.User);user.Name="LoginUser";
            var password=new PasswordBox{Name="LoginPassword",Height=36,Padding=new Thickness(9,5,9,5),Background=Input,Foreground=Text,BorderBrush=Line,CaretBrush=Brushes.White,MaxLength=1280};
            bool rdp=String.Equals(d.Protocol,"RDP",StringComparison.OrdinalIgnoreCase);
            bool wasAssist=d.Protocol==QuickAssist.Protocol;
            var assist=new CheckBox {Name="NoPasswordMode",Content="这台电脑没有登录密码，使用快速助手",Foreground=Text,
                Margin=new Thickness(0,5,0,7),VerticalContentAlignment=VerticalAlignment.Center};
            if(rdp || wasAssist || wasServer){
                form.Children.Add(assist);
                var label=T(old==null?"登录密码（可选）":"新密码（留空保留已有凭据）",13,Muted);label.Margin=new Thickness(0,8,0,5);form.Children.Add(label);form.Children.Add(password);
                var hint=T("更换地址、端口或账号时，请同时填写对应密码。留空则在下次连接时由 Windows 询问。",12,Muted);
                hint.TextWrapping=TextWrapping.Wrap;hint.Margin=new Thickness(0,6,0,8);form.Children.Add(hint);
            }
            var advanced=new StackPanel();var port=Field(advanced,"端口",d.Port.ToString());var region=Field(advanced,"分组（可选）",d.Region=="未分组"?"":d.Region);
            form.Children.Add(new Expander{Header="高级设置",Foreground=Text,Content=advanced,Margin=new Thickness(0,4,0,9)});
            port.Name="DevicePort";
            string identity=d.IdentityFile??"";
            var keyBlock=new StackPanel {Margin=new Thickness(0,4,0,5)};
            var keyLabel=T("",12,Muted);keyLabel.TextWrapping=TextWrapping.Wrap;
            var keyActions=new StackPanel{Orientation=Orientation.Horizontal};
            Action refreshKey=()=>{keyLabel.Text=identity.Length==0?"可选：使用私钥文件登录。":System.IO.Path.GetFileName(identity);keyLabel.ToolTip=identity;};
            var choose=Btn("选择密钥文件",()=>{
                var picker=new Microsoft.Win32.OpenFileDialog {Title="选择本机 SSH 私钥文件",CheckFileExists=true,Filter="所有文件|*.*"};
                if(picker.ShowDialog(f)==true){identity=picker.FileName;refreshKey();}
            });
            var clear=Btn("清除",()=>{identity="";refreshKey();});
            clear.Margin=new Thickness(6,0,0,0);keyActions.Children.Add(choose);keyActions.Children.Add(clear);
            keyBlock.Children.Add(keyLabel);keyBlock.Children.Add(keyActions);refreshKey();
            bool serverMode=wasServer;
            if(rdp || wasAssist || wasServer) {
                var hostLabel=form.Children[form.Children.IndexOf(host)-1];
                var userLabel=(TextBlock)form.Children[form.Children.IndexOf(user)-1];
                var passLabel=form.Children[form.Children.IndexOf(password)-1];
                var hint=(TextBlock)form.Children[form.Children.IndexOf(password)+1];
                var portLabel=advanced.Children[advanced.Children.IndexOf(port)-1];
                var advancedSection=(Expander)form.Children[form.Children.Count-1];
                form.Children.Insert(form.Children.IndexOf(advancedSection),keyBlock);
                string originalHint=hint.Text;
                string windowsPort=wasServer?"3389":port.Text, serverPort=wasServer?port.Text:"22";
                Action applyMode=()=>{
                    bool ssh=kind.SelectedIndex==1;
                    if(ssh!=serverMode) password.Clear();
                    if(ssh!=serverMode) {
                        if(ssh){windowsPort=port.Text;port.Text=serverPort;}
                        else{serverPort=port.Text;port.Text=windowsPort;identity="";refreshKey();}
                        serverMode=ssh;
                    }
                    bool assisted=!ssh && assist.IsChecked==true;
                    foreach(UIElement field in new UIElement[]{hostLabel,host,userLabel,user,portLabel,port})
                        field.Visibility=assisted?Visibility.Collapsed:Visibility.Visible;
                    foreach(UIElement field in new UIElement[]{password,passLabel})
                        field.Visibility=assisted || (ssh && work==null)?Visibility.Collapsed:Visibility.Visible;
                    guide.Visibility=ssh || assisted?Visibility.Collapsed:Visibility.Visible;
                    assist.Visibility=ssh?Visibility.Collapsed:Visibility.Visible;
                    keyBlock.Visibility=ssh?Visibility.Visible:Visibility.Collapsed;
                    if(assisted || (ssh && work==null)) password.Clear();
                    ((TextBlock)passLabel).Text=ssh?"密码或私钥口令（留空可在连接时输入）":old==null?"登录密码（可选）":"新密码（留空保留已有凭据）";
                    userLabel.Text=ssh?"SSH 账号（建议填写服务器登录名）":"登录账号（可选）";
                    advancedSection.IsExpanded=ssh;
                    hint.Text=ssh?"在这里填入的密码仅保存在当前 Windows 账号。编辑已有设备时，留空可保留同一登录信息。":
                        assisted?"只需保存设备名称。连接时你提供一次性协助码，由对方在电脑前确认。":originalHint;
                };
                assist.Checked+=delegate {applyMode();};assist.Unchecked+=delegate {applyMode();};
                kind.SelectionChanged+=delegate {applyMode();};
                assist.IsChecked=wasAssist;applyMode();
            }
            if (old==null) {
                var feedback=T("",12,Muted);feedback.Name="ImportFeedback";feedback.TextWrapping=TextWrapping.Wrap;
                feedback.Margin=new Thickness(0,3,0,6);feedback.Visibility=Visibility.Collapsed;
                var paste=Btn("粘贴连接信息",()=>{
                    try {
                        string pasted=Clipboard.GetText().Trim();
                        if(System.Text.RegularExpressions.Regex.IsMatch(pasted,@"^ssh(?:\s|$)",System.Text.RegularExpressions.RegexOptions.IgnoreCase)) {
                            var server=SshSession.Parse(pasted);
                            kind.SelectedIndex=1;assist.IsChecked=false;
                            if(String.IsNullOrWhiteSpace(name.Text) || name.Text==host.Text) name.Text=server.Name;
                            if(host.Text!=server.Host || user.Text!=server.User || port.Text!=server.Port.ToString()) {identity="";refreshKey();}
                            host.Text=server.Host;user.Text=server.User;port.Text=server.Port.ToString();password.Clear();
                            if(!String.IsNullOrEmpty(server.IdentityFile)){identity=server.IdentityFile;refreshKey();}
                            feedback.Text=String.IsNullOrEmpty(server.IdentityFile)?"已填入 SSH 地址、端口和账号，核对后保存。":"已填入 SSH 地址、端口、账号和私钥路径，核对后保存。";
                            feedback.Visibility=Visibility.Visible;return;
                        }
                        if(serverMode && !pasted.StartsWith("GlobalDesk"))
                            throw new FormatException("请粘贴一条 SSH 登录命令，例如 ssh -p 2222 user@example.com。");
                        var card=ConnectionCard.Parse(pasted);
                        kind.SelectedIndex=0;
                        assist.IsChecked=false;
                        name.Text=card.Name;host.Text=card.Host;port.Text=card.Port.ToString();user.Text=card.User;
                        password.Clear();password.Focus();
                        feedback.Text="已填入地址、端口和账号。输入登录密码后保存即可。";
                    } catch (Exception ex) {feedback.Text=ex is System.Runtime.InteropServices.ExternalException ? "剪贴板暂时被占用，请重试。" : ex.Message;}
                    feedback.Visibility=Visibility.Visible;
                });
                paste.Name="PasteCard";paste.HorizontalAlignment=HorizontalAlignment.Left;paste.Margin=new Thickness(0,0,0,4);
                kind.SelectionChanged+=delegate {paste.Content=kind.SelectedIndex==1?"粘贴 SSH 命令":"粘贴连接信息";};
                form.Children.Insert(2,paste);form.Children.Insert(3,feedback);
            }
            var actions=new DockPanel();
            if(old!=null){var remove=Btn("删除设备",()=>Guard(()=>{if(MessageBox.Show(f,"删除这条设备记录？Windows 单独保存的登录凭据将保留。","GlobalDesk",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;profiles.Remove(old);f.DialogResult=true;}));remove.Margin=new Thickness(0,0,8,0);DockPanel.SetDock(remove,Dock.Left);actions.Children.Add(remove);}
            var save=Btn("保存设备",()=>{try{int p;if(!serverMode && assist.IsChecked==true) p=3389;
                else if(!Int32.TryParse(port.Text,out p))throw new ArgumentException("请填写数字端口。");
                if(rdp || wasAssist || wasServer) d.Protocol=serverMode?"SSH":assist.IsChecked==true?QuickAssist.Protocol:"RDP";
                d.IdentityFile=serverMode && identity.Length>0?identity:null;
                d.Port=p;d.Name=name.Text.Trim();d.Host=host.Text.Trim();d.User=user.Text.Trim();d.Region=String.IsNullOrWhiteSpace(region.Text)?"未分组":region.Text.Trim();
                if(serverMode) {
                    profiles.Save(d);
                    if(work!=null && password.Password.Length>0)
                        WorkspaceLogin.Remember(profiles.DataDirectory,d,String.IsNullOrEmpty(d.User)?Environment.UserName:d.User,password.Password);
                }
                else using(var secret=password.SecurePassword)profiles.SaveLogin(d,secret);
                chosen=d.Id;section="全部设备";f.DialogResult=true;
            } catch(Exception ex){MessageBox.Show(f,ex.Message,"无法保存");}});
            save.Name="SaveDevice";save.Background=Blue;save.Height=40;save.IsDefault=true;actions.Children.Add(save);form.Children.Add(actions);
            f.ContentRendered+=delegate {if(focus=="protocol")kind.Focus();else if(focus=="password"&&(rdp || wasServer))password.Focus();else if(focus=="user")user.Focus();else name.Focus();};
            try { f.ShowDialog(); } finally { password.Clear();Render(); }
        }
        HostInfo RefreshLocal() {
            var info=HostInfo.Read();
            Find<TextBlock>("LocalSummary").Text=info.LocalAddress.Host+"  ·  端口 "+info.Port+"\n"+info.User+"\n"+info.Status;
            return info;
        }
        void LocalInfo() {
            new ConnectionInfoWindow(Window,RefreshLocal()).Window.ShowDialog();
            RefreshLocal();
        }
    }
}
