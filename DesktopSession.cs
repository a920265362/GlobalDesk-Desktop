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
        readonly Grid frame=new Grid();
        readonly TextBlock status=new TextBlock {Text="正在初始化 Windows 远程桌面…",Margin=new Thickness(10,4,10,4),TextWrapping=TextWrapping.Wrap};
        readonly WindowsFormsHost holder=new WindowsFormsHost();
        readonly DispatcherTimer watch=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(600)};
        RdpHost host;
        int appliedWidth,appliedHeight;
        internal bool ConnectionRequested {get{return requested;}}
        internal Size RequestedDisplaySize {get{return new Size(appliedWidth,appliedHeight);}}
        internal bool NativeSurfaceVisible {get{return host!=null && holder.IsVisible && host.Visible && host.IsHandleCreated;}}
        internal Size NativeSurfaceSize {get{return host==null?new Size(0,0):new Size(host.ClientSize.Width,host.ClientSize.Height);}}
        readonly Action<object> connectNative;
        bool disposed,requested,reported,connectingSeen;
        DateTime requestedAt;
        public DesktopSession(Device d,Action opened):this(d,opened,control=>{dynamic client=control;client.Connect();}){}
        internal DesktopSession(Device d,Action opened,Action<object> connectNative){
            device=d.Copy();this.opened=opened;this.connectNative=connectNative;
            frame.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            frame.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});
            Grid.SetRow(status,0);Grid.SetRow(holder,1);
            holder.HorizontalAlignment=HorizontalAlignment.Stretch;holder.VerticalAlignment=VerticalAlignment.Stretch;
            frame.Children.Add(status);frame.Children.Add(holder);
        }
        public FrameworkElement View {get{return frame;}}
        public void Begin() {
            frame.Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(StartWhenSized));
        }
        void StartWhenSized(){
                if(disposed||requested||host!=null)return;
                try {
                    host=new RdpHost();
                    ((ISupportInitialize)host).BeginInit();holder.Child=host;((ISupportInitialize)host).EndInit();
                    // WindowsFormsHost owns the direct child's bounds. Do not apply WinForms
                    // docking to that child; it can conflict with the WPF interop adapter.
                    host.CreateControl();
                    frame.InvalidateMeasure();frame.UpdateLayout();
                    var size=DisplaySize();
                    bool supplied=Configure(host.ControlObject,device,size.Width,size.Height);
                    appliedWidth=(int)size.Width;appliedHeight=(int)size.Height;
                    requested=true;requestedAt=DateTime.UtcNow;connectNative(host.ControlObject);
                    status.Text=supplied?"正在连接，已提交保存的凭据…":"正在连接，等待 Windows 验证…";
                    watch.Tick+=Poll;watch.Start();
                }catch(Exception ex){status.Text="无法启动远程桌面。"+ex.GetBaseException().Message+"  可使用上方的系统客户端。";}
        }
        internal static Size NormalizeDisplaySize(double width,double height,double dpiX=1,double dpiY=1){
            if(Double.IsNaN(width)||Double.IsInfinity(width)||width<100)width=1280;
            if(Double.IsNaN(height)||Double.IsInfinity(height)||height<100)height=720;
            return new Size(Math.Max(640,Math.Min(4096,Math.Round(width*dpiX))),
                Math.Max(480,Math.Min(2160,Math.Round(height*dpiY))));
        }
        Size DisplaySize(){
            var source=PresentationSource.FromVisual(holder);
            var transform=source==null||source.CompositionTarget==null?System.Windows.Media.Matrix.Identity:source.CompositionTarget.TransformToDevice;
            // Empty native hosts can measure zero until their child is created. Use the
            // containing viewport, then the window, then a sensible default instead of blocking Connect.
            double width=holder.ActualWidth,height=holder.ActualHeight;
            if(width<100 || height<100){
                width=frame.ActualWidth;height=frame.ActualHeight-status.ActualHeight;
            }
            if(width<100 || height<100){
                var window=Window.GetWindow(frame);
                if(window!=null){width=window.ActualWidth-24;height=window.ActualHeight-150;}
            }
            return NormalizeDisplaySize(width,height,transform.M11,transform.M22);
        }
        internal static bool Configure(object control,Device device,double width,double height) {
            dynamic client=control;
            client.Server=device.Host;
            string user=device.User??"";
            int slash=user.IndexOf('\\');
            if(slash>0){client.Domain=user.Substring(0,slash);user=user.Substring(slash+1);}
            if(slash<=0)client.Domain="";
            client.UserName=user;
            var size=NormalizeDisplaySize(width,height);
            client.DesktopWidth=(int)size.Width;
            client.DesktopHeight=(int)size.Height;
            dynamic settings=client.AdvancedSettings8;
            settings.RDPPort=device.Port;settings.SmartSizing=true;settings.AuthenticationLevel=2;
            var secure=(IMsRdpClientNonScriptable3)control;
            secure.EnableCredSspSupport=true;
            var passwordControl=(IMsTscNonScriptable)control;
            passwordControl.ResetPassword();
            string saved=WindowsLogin.Recall(device);
            bool supplied=!String.IsNullOrEmpty(saved);
            if(supplied) {
                // Use the supported, non-scriptable ActiveX interface before Connect.
                // The COM API requires a string; do not persist or log it.
                try{passwordControl.ClearTextPassword=saved;}
                finally{saved=null;}
            }
            secure.PromptForCredentials=!supplied;
            ((IMsRdpClientNonScriptable4)control).PromptForCredsOnClient=true;
            return supplied;
        }
        void Poll(object sender,EventArgs e) {
            if(disposed||host==null)return;
            try {
                dynamic c=host.ControlObject;int state=(int)c.Connected;
                if(state==1 && !reported){reported=true;status.Text="远程桌面已连接";opened();}
                else if(state==2){connectingSeen=true;status.Text="正在连接，等待 Windows 验证…";}
                else if(state==0 && requested){
                    // The native control can briefly report 0 while the connection starts.
                    if(!reported&&!connectingSeen&&(DateTime.UtcNow-requestedAt).TotalSeconds<15)return;
                    string detail="";
                    try {int reason=(int)c.ExtendedDisconnectReason;if(reason!=0)detail="（扩展断开代码 "+reason+"）";}catch(Exception){}
                    status.Text=(reported?"远程桌面已断开":"远程桌面连接未成功")+detail+"。请核对地址、端口和登录凭据，或使用系统客户端查看详细错误。";
                    watch.Stop();
                }
            }catch(Exception ex){status.Text=ex.GetBaseException().Message;watch.Stop();}
        }
        public void Dispose() {
            disposed=true;watch.Stop();watch.Tick-=Poll;
            if(host!=null){try {dynamic c=host.ControlObject;if(c!=null && (int)c.Connected!=0)c.Disconnect();}catch(System.Runtime.InteropServices.COMException){}catch(Forms.AxHost.InvalidActiveXStateException){}}
            holder.Dispose();
        }
    }
}
