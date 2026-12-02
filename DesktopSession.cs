using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Forms.Integration;
using System.Windows.Threading;
using Forms=System.Windows.Forms;
using MSTSCLib;

namespace GlobalDesk {
    internal sealed class RdpHost : Forms.AxHost {
        internal RdpHost() : base("8B918B82-7985-4C24-89DF-C33AD2BBFBCD") {}
        internal object ControlObject { get {return GetOcx();} }
    }
    internal sealed class DesktopSession : ISessionView {
        readonly Device device;
        readonly Action opened;
        readonly DockPanel frame=new DockPanel();
        readonly TextBlock status=new TextBlock {Text="正在初始化 Windows 远程桌面…",Margin=new Thickness(10,4,10,4)};
        readonly WindowsFormsHost holder=new WindowsFormsHost();
        readonly DispatcherTimer watch=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(600)};
        RdpHost host;
        bool disposed,requested,reported;
        public DesktopSession(Device d,Action opened){device=d.Copy();this.opened=opened;DockPanel.SetDock(status,Dock.Top);frame.Children.Add(status);frame.Children.Add(holder);}
        public FrameworkElement View {get{return frame;}}
        public void Begin() {
            frame.Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(()=>{
                if(disposed)return;
                try {
                    host=new RdpHost();
                    ((ISupportInitialize)host).BeginInit();holder.Child=host;((ISupportInitialize)host).EndInit();
                    host.CreateControl();
                    dynamic client=host.ControlObject;
                    Configure(host.ControlObject,device,holder.ActualWidth,holder.ActualHeight);
                    requested=true;client.Connect();
                    status.Text="正在连接，等待 Windows 验证…";
                    watch.Tick+=Poll;watch.Start();
                }catch(Exception ex){status.Text="无法启动远程桌面。"+ex.GetBaseException().Message+"  可使用上方的系统客户端。";}
            }));
        }
        internal static void Configure(object control,Device device,double width,double height) {
            dynamic client=control;
            client.Server=device.Host;
            string user=device.User??"";
            int slash=user.IndexOf('\\');
            if(slash>0){client.Domain=user.Substring(0,slash);user=user.Substring(slash+1);}
            client.UserName=user;
            client.DesktopWidth=(int)Math.Max(640,Math.Min(4096,width));
            client.DesktopHeight=(int)Math.Max(480,Math.Min(2160,height));
            dynamic settings=client.AdvancedSettings8;
            settings.RDPPort=device.Port;settings.SmartSizing=true;settings.AuthenticationLevel=2;
            var secure=(IMsRdpClientNonScriptable3)control;
            secure.EnableCredSspSupport=true;
            secure.PromptForCredentials=device.PromptOnConnect;
            ((IMsRdpClientNonScriptable4)control).PromptForCredsOnClient=true;
        }
        void Poll(object sender,EventArgs e) {
            if(disposed||host==null)return;
            try {
                dynamic c=host.ControlObject;int state=(int)c.Connected;
                if(state==1 && !reported){reported=true;status.Text="远程桌面已连接";opened();}
                else if(state==0 && requested){status.Text="远程桌面已断开，可重新连接。";watch.Stop();}
            }catch(Exception ex){status.Text=ex.GetBaseException().Message;watch.Stop();}
        }
        public void Dispose() {
            disposed=true;watch.Stop();watch.Tick-=Poll;
            if(host!=null){try {dynamic c=host.ControlObject;if(c!=null && (int)c.Connected!=0)c.Disconnect();}catch(System.Runtime.InteropServices.COMException){}catch(Forms.AxHost.InvalidActiveXStateException){}}
            holder.Dispose();
        }
    }
}
