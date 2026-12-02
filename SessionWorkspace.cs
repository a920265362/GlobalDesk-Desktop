using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace GlobalDesk {
    internal interface ISessionView : IDisposable {
        FrameworkElement View {get;}
        void Begin();
    }
    internal sealed class SessionWorkspace {
        sealed class Tab {
            public Device Device;
            public Grid Page;
            public Button Select;
            public FrameworkElement Header;
            public ISessionView Session;
        }
        readonly Window window;
        readonly Profiles profiles;
        readonly Action refresh;
        readonly Grid body,home;
        readonly StackPanel tabs;
        readonly Border bar;
        readonly Button homeButton;
        readonly List<Tab> open=new List<Tab>();
        static readonly Brush Selected=new SolidColorBrush(Color.FromRgb(32,73,122));
        internal SessionWorkspace(Window w,Profiles p,Action refresh) {
            window=w; profiles=p; this.refresh=refresh;
            body=(Grid)w.FindName("SessionBody");home=(Grid)w.FindName("DeviceHomeBody");
            tabs=(StackPanel)w.FindName("SessionTabs");bar=(Border)w.FindName("SessionBar");
            homeButton=(Button)w.FindName("DeviceHome");homeButton.Click+=delegate {Show(null);refresh();};
            w.Closed+=delegate {foreach(var t in open.ToArray()) Remove(t);};
        }
        internal void Open(Device device) {
            var existing=open.FirstOrDefault(t=>t.Device.Id==device.Id);
            if(existing!=null){
                Show(existing);
                if(!SameEndpoint(existing.Device,device)){
                    existing.Device=device.Copy();Start(existing);
                }
                return;
            }
            var tab=new Tab {Device=device.Copy(),Page=new Grid()};
            var header=new StackPanel {Orientation=Orientation.Horizontal,Margin=new Thickness(0,0,6,0)};
            tab.Select=new Button {Content=device.Name,ToolTip=device.Protocol+" · "+device.Host,MaxWidth=190};
            tab.Select.Click+=delegate {Show(tab);};
            var close=new Button {Content="×",ToolTip="关闭此会话",Padding=new Thickness(7,3,7,3)};
            close.Click+=delegate {Remove(tab);};
            header.Children.Add(tab.Select);header.Children.Add(close);tab.Header=header;
            open.Add(tab);tabs.Children.Add(header);body.Children.Add(tab.Page);
            Show(tab);Start(tab);
        }
        static bool SameEndpoint(Device a,Device b){
            return String.Equals(a.Protocol,b.Protocol,StringComparison.OrdinalIgnoreCase) &&
                String.Equals(a.Host,b.Host,StringComparison.OrdinalIgnoreCase) && a.Port==b.Port &&
                String.Equals(a.User,b.User,StringComparison.Ordinal) && String.Equals(a.IdentityFile,b.IdentityFile,StringComparison.Ordinal);
        }
        void Start(Tab tab) {
            if(tab.Session!=null){tab.Session.Dispose();tab.Session=null;}
            tab.Page.Children.Clear();
            tab.Select.Content=tab.Device.Name;tab.Select.ToolTip=tab.Device.Protocol+" · "+tab.Device.Host;
            var frame=new DockPanel();
            var actions=new StackPanel {Orientation=Orientation.Horizontal,Margin=new Thickness(10,5,8,5)};
            var retry=new Button {Content="重新连接"};retry.Click+=delegate{
                if(MessageBox.Show(window,"断开当前会话并重新连接？","GlobalDesk",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
                var current=profiles.Items.FirstOrDefault(d=>d.Id==tab.Device.Id);
                if(current!=null)tab.Device=current.Copy();
                Start(tab);
            };
            var outside=new Button {Content="系统客户端",Margin=new Thickness(6,0,0,0)};
            outside.Click+=delegate {try {profiles.Connect(tab.Device);}catch(Exception ex){MessageBox.Show(window,ex.Message,"GlobalDesk");}};
            actions.Children.Add(retry);actions.Children.Add(outside);
            var target=new TextBlock {Text=tab.Device.Name+"   ·   "+tab.Device.Protocol+"   ·   "+tab.Device.Host+":"+tab.Device.Port,Margin=new Thickness(15,0,0,0),VerticalAlignment=VerticalAlignment.Center};
            actions.Children.Add(target);DockPanel.SetDock(actions,Dock.Top);frame.Children.Add(actions);tab.Page.Children.Add(frame);
            try {
                tab.Session=SshSession.IsServer(tab.Device)
                    ?(ISessionView)new SshWorkbench(window,tab.Device,profiles.DataDirectory,()=>profiles.MarkOpened(tab.Device))
                    :new DesktopSession(tab.Device,()=>profiles.MarkOpened(tab.Device));
                frame.Children.Add(tab.Session.View);tab.Session.Begin();
            }catch(Exception ex){frame.Children.Add(new TextBlock {Text="无法打开内嵌会话。"+ex.GetBaseException().Message,Margin=new Thickness(20),TextWrapping=TextWrapping.Wrap});}
        }
        void Show(Tab tab) {
            bar.Visibility=open.Count>0?Visibility.Visible:Visibility.Collapsed;
            home.Visibility=tab==null?Visibility.Visible:Visibility.Collapsed;
            body.Visibility=tab==null?Visibility.Collapsed:Visibility.Visible;
            homeButton.Background=tab==null?Selected:Brushes.Transparent;
            foreach(var t in open) {
                t.Page.Visibility=t==tab?Visibility.Visible:Visibility.Collapsed;
                t.Select.Background=t==tab?Selected:Brushes.Transparent;
            }
            if(tab!=null) tab.Select.BringIntoView();
        }
        void Remove(Tab tab) {
            bool selected=body.IsVisible && tab.Page.Visibility==Visibility.Visible;
            if(tab.Session!=null)tab.Session.Dispose();
            tab.Session=null;tabs.Children.Remove(tab.Header);body.Children.Remove(tab.Page);open.Remove(tab);
            if(selected || open.Count==0) Show(open.LastOrDefault());
        }
    }
}
